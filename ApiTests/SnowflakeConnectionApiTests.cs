using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using QueryTree.Managers;
using QueryTree.Models;
using Snowflake.Data.Client;
using Xunit;
using WebDatabaseType = QueryTree.Enums.DatabaseType;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Snowflake connections through /api/v1/connections (field validation, SSH refused, the
    /// password stored through IPasswordManager and never sent back) and the driver plumbing that
    /// needs no Snowflake account: connection string, bind parameter names and building the
    /// schema model from introspection results. Nothing here reaches a real Snowflake.
    /// </summary>
    public class SnowflakeConnectionApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;

        public SnowflakeConnectionApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task EnsureAuthAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "snowflake-admin@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        private const string Password = "sf-Pa55;word=\"x'";

        private static JsonObject SnowflakeBody(string name = "Warehouse") => new JsonObject
        {
            ["name"] = name,
            ["type"] = "snowflake",
            ["account"] = "myorg-myaccount",
            ["warehouse"] = "REPORTING_WH",
            ["databaseName"] = "SALES",
            ["schema"] = "PUBLIC",
            ["role"] = "REPORTER",
            ["username"] = "report_user",
            ["password"] = Password,
            ["useSsh"] = false
        };

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonObject body = null) =>
            _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(method, url)
            {
                Content = body == null ? null : JsonContent.Create(body)
            }, _token));

        private async Task<int> CreateAsync(JsonObject body)
        {
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            return (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
        }

        private string StoredSecret(string key)
        {
            using var scope = _factory.Services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IPasswordManager>().GetSecret(key);
        }

        private string StoredPassword(int id) => StoredSecret(SecretKeys.DatabasePassword(id));

        // ------------------------------------------------------------------ create / read / update

        [Fact]
        public async Task Create_StoresTheSnowflakeFields_AndThePasswordOnlyThroughThePasswordManager()
        {
            await EnsureAuthAsync();

            var body = SnowflakeBody();
            body["account"] = "  myorg-myaccount ";
            body["server"] = "ignored.example.com";
            body["port"] = 1234;
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            string createdText = await create.Content.ReadAsStringAsync();
            var created = JsonNode.Parse(createdText)!.AsObject();
            int id = created.GetValue<int>("id");

            Assert.Equal("snowflake", created.GetValue<string>("type"));
            Assert.Equal("myorg-myaccount", created.GetValue<string>("account"));
            Assert.Equal("REPORTING_WH", created.GetValue<string>("warehouse"));
            Assert.Equal("SALES", created.GetValue<string>("databaseName"));
            Assert.Equal("PUBLIC", created.GetValue<string>("schema"));
            Assert.Equal("REPORTER", created.GetValue<string>("role"));
            Assert.Equal("report_user", created.GetValue<string>("username"));
            // No host/port of its own: the endpoint the account names, for display.
            Assert.Equal("myorg-myaccount.snowflakecomputing.com", created.GetValue<string>("server"));
            Assert.Equal(443, created.GetValue<int>("port"));
            Assert.False(created.GetValue<bool>("useSsh"));
            Assert.False(created.ContainsKey("password"));
            Assert.DoesNotContain(Password, createdText);
            Assert.DoesNotContain(System.Text.Json.JsonSerializer.Serialize(Password).Trim('"'), createdText);

            Assert.Equal(Password, StoredPassword(id));
            _factory.WithDb(db =>
            {
                var row = db.DatabaseConnections.Single(c => c.DatabaseConnectionID == id);
                Assert.Equal(QueryTree.Enums.DatabaseType.Snowflake, row.Type);
                Assert.Equal(4, (int)row.Type);
                Assert.Equal("myorg-myaccount", row.Account);
                Assert.Equal("REPORTING_WH", row.Warehouse);
                Assert.Equal("PUBLIC", row.SchemaName);
                Assert.Equal("REPORTER", row.Role);
                return 0;
            });

            foreach (var url in new[] { $"/api/v1/connections/{id}", "/api/v1/connections" })
            {
                using var read = await Send(HttpMethod.Get, url);
                Assert.Equal(HttpStatusCode.OK, read.StatusCode);
                string text = await read.Content.ReadAsStringAsync();
                Assert.Contains("myorg-myaccount", text);
                Assert.DoesNotContain("sf-Pa55", text);
            }
        }

        [Fact]
        public async Task Update_WithoutPassword_KeepsTheStoredOne_AndRoleIsOptional()
        {
            await EnsureAuthAsync();
            int id = await CreateAsync(SnowflakeBody());

            var update = SnowflakeBody("Renamed");
            update.Remove("password");
            update.Remove("role");
            update["warehouse"] = "BIG_WH";
            using var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", update);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            string text = await response.Content.ReadAsStringAsync();
            var body = JsonNode.Parse(text)!.AsObject();
            Assert.Equal("BIG_WH", body.GetValue<string>("warehouse"));
            Assert.Null(body["role"]);
            Assert.DoesNotContain("sf-Pa55", text);
            Assert.Equal(Password, StoredPassword(id));
        }

        [Fact]
        public async Task ChangingTheTypeAwayFromSnowflake_ClearsTheSnowflakeFields()
        {
            await EnsureAuthAsync();
            int id = await CreateAsync(SnowflakeBody());

            var postgres = new JsonObject
            {
                ["name"] = "Now PostgreSQL", ["type"] = "postgresql", ["server"] = "db.example.com", ["port"] = 5432,
                ["username"] = "u", ["databaseName"] = "sales", ["useSsh"] = false
            };
            using var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", postgres);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("db.example.com", body.GetValue<string>("server"));
            foreach (var field in new[] { "account", "warehouse", "schema", "role" })
                Assert.Null(body[field]);
            _factory.WithDb(db =>
            {
                var row = db.DatabaseConnections.Single(c => c.DatabaseConnectionID == id);
                Assert.Null(row.Account);
                Assert.Null(row.Warehouse);
                Assert.Null(row.SchemaName);
                Assert.Null(row.Role);
                return 0;
            });
        }

        // ------------------------------------------------------------------ validation

        public static IEnumerable<object[]> InvalidFields() => new[]
        {
            new object[] { "account", null, "account" },
            new object[] { "account", "   ", "account" },
            new object[] { "account", "myorg-myaccount.snowflakecomputing.com", "account" },
            new object[] { "account", "evil.example.com/x", "account" },
            new object[] { "account", "acct;user=other", "account" },
            new object[] { "account", "-starts-with-dash", "account" },
            new object[] { "account", new string('a', 256), "account" },
            new object[] { "username", null, "username" },
            new object[] { "databaseName", null, "databaseName" },
            new object[] { "warehouse", "", "warehouse" },
            new object[] { "schema", null, "schema" },
            new object[] { "schema", "PUB\"LIC", "schema" },
            new object[] { "warehouse", "WH';x", "warehouse" },
            new object[] { "role", "R\nX", "role" },
            new object[] { "warehouse", "WH;authenticator=externalbrowser", "warehouse" },
            new object[] { "databaseName", "SALES;proxyhost=evil.example.com", "databaseName" },
            new object[] { "schema", "a;b", "schema" },
            new object[] { "role", "R;x", "role" },
            new object[] { "username", "u;db=other", "username" },
            new object[] { "databaseName", new string('d', 256), "databaseName" },
            new object[] { "name", null, "name" },
        };

        [Theory]
        [MemberData(nameof(InvalidFields))]
        public async Task Create_WithAnInvalidSnowflakeField_Returns400NamingTheField(string field, string value, string detailKey)
        {
            await EnsureAuthAsync();

            var body = SnowflakeBody();
            body[field] = value;
            using var response = await Send(HttpMethod.Post, "/api/v1/connections", body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", error.GetValue<string>("code"));
            Assert.True(error.GetValue<JsonObject>("details").ContainsKey(detailKey), error.ToJsonString());
            _factory.WithDb(db => { Assert.Empty(db.DatabaseConnections); return 0; });
        }

        [Fact]
        public async Task Create_ReportsEveryInvalidSnowflakeField()
        {
            await EnsureAuthAsync();

            var body = new JsonObject { ["name"] = "Empty", ["type"] = "SNOWFLAKE" };
            using var response = await Send(HttpMethod.Post, "/api/v1/connections", body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
            Assert.Equal(new[] { "account", "databaseName", "schema", "username", "warehouse" },
                details.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal));
        }

        [Fact]
        public async Task TestEndpoint_NeedsOnlyAccountAndUser_ButValidatesWhatIsGiven()
        {
            await EnsureAuthAsync();

            var missing = new JsonObject { ["type"] = "snowflake", ["username"] = "u" };
            using (var response = await Send(HttpMethod.Post, "/api/v1/connections/test", missing))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "account" }, details.Select(d => d.Key));
            }

            var quoted = new JsonObject { ["type"] = "snowflake", ["account"] = "acct", ["username"] = "u", ["schema"] = "a\"b" };
            using (var response = await Send(HttpMethod.Post, "/api/v1/connections/test", quoted))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "schema" }, details.Select(d => d.Key));
            }
        }

        // ------------------------------------------------------------------ SSH is refused

        [Fact]
        public async Task Ssh_IsRefusedForSnowflake_OnCreateUpdateAndTest()
        {
            await EnsureAuthAsync();
            int id = await CreateAsync(SnowflakeBody());

            var withSsh = SnowflakeBody();
            withSsh["useSsh"] = true;
            withSsh["sshServer"] = "bastion.example.com";
            withSsh["sshPort"] = 22;
            withSsh["sshUsername"] = "tunnel";
            withSsh["sshPassword"] = "tunnel-pw";

            foreach (var (method, url) in new[]
            {
                (HttpMethod.Post, "/api/v1/connections"),
                (HttpMethod.Put, $"/api/v1/connections/{id}"),
                (HttpMethod.Post, "/api/v1/connections/test"),
            })
            {
                using var response = await Send(method, url, withSsh);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var error = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
                Assert.Equal("validation", error.GetValue<string>("code"));
                Assert.Equal(new[] { "useSsh" }, error.GetValue<JsonObject>("details").Select(d => d.Key));
            }

            _factory.WithDb(db =>
            {
                var rows = db.DatabaseConnections.ToList();
                Assert.Single(rows);
                Assert.False(rows[0].UseSsh);
                Assert.Null(rows[0].SshServer);
                return 0;
            });
            Assert.Null(StoredSecret(SecretKeys.SshPassword(id)));
        }

        [Fact]
        public void DbManager_RefusesAnSshTunnelForSnowflake()
        {
            using var scope = _factory.Services.CreateScope();
            var dbManager = scope.ServiceProvider.GetRequiredService<DbManager>();
            bool ran = false;
            bool ok = dbManager.TryUseDbConnection(WebDatabaseType.Snowflake, null, 0, useSsh: true, "bastion.example.com", 22, null, null,
                "u", "p", "SALES", _ => ran = true, out string error, out string hostKey,
                new SnowflakeSettings("myorg-myaccount", "WH", "PUBLIC", null));
            Assert.False(ok);
            Assert.False(ran);
            Assert.Null(hostKey);
            Assert.Contains("SSH", error);
        }

        // ------------------------------------------------------------------ driver plumbing

        [Fact]
        public void ConnectionString_NamesTheSnowflakeSettings_ButNeverThePassword()
        {
            var factory = new DbConnectionFactory();
            var settings = new SnowflakeSettings("myorg-myaccount", "WH", "PUBLIC", "R=1");
            string connectionString = factory.ConnectionString(WebDatabaseType.Snowflake, "ignored", 1, "report_user", Password, "SALES", settings);

            Assert.DoesNotContain("sf-Pa55", connectionString);
            var parsed = new SnowflakeDbConnectionStringBuilder { ConnectionString = connectionString };
            Assert.Equal("myorg-myaccount", parsed["account"]);
            Assert.Equal("report_user", parsed["user"]);
            Assert.Equal("SALES", parsed["db"]);
            Assert.Equal("PUBLIC", parsed["schema"]);
            Assert.Equal("WH", parsed["warehouse"]);
            Assert.Equal("R=1", parsed["role"]);
            Assert.False(parsed.ContainsKey("password"));
            Assert.False(parsed.ContainsKey("host"));
            Assert.Equal(DbConnectionFactory.SnowflakeConnectionTimeoutSeconds.ToString(), parsed["connection_timeout"].ToString());

            // No role: the user's default role (no key at all).
            var noRole = new SnowflakeDbConnectionStringBuilder
            {
                ConnectionString = factory.ConnectionString(WebDatabaseType.Snowflake, null, 0, "u", "p", "SALES", settings with { Role = null })
            };
            Assert.False(noRole.ContainsKey("role"));

            // The password goes to the driver as a SecureString, outside the connection string.
            using var conn = (SnowflakeDbConnection)factory.Create(WebDatabaseType.Snowflake, "ignored", 1, "report_user", Password, "SALES", settings);
            Assert.Equal(connectionString, conn.ConnectionString);
            Assert.Equal(Password, new NetworkCredential("", conn.Password).Password);
            Assert.Equal(ConnectionState.Closed, conn.State);
        }

        /// <summary>
        /// The driver parses connection strings itself, and not like <see cref="System.Data.Common.DbConnectionStringBuilder"/>
        /// for every keyword (a quoted database, schema, warehouse or role name is cut at its first
        /// ';'), which is why the API refuses quotes and ';' in Snowflake names. Names the API accepts
        /// must come out of the driver's own parser as written, with no extra keywords. This reaches
        /// into the driver's internals: if an upgrade moves them, re-check the parsing before fixing
        /// the test.
        /// </summary>
        [Fact]
        public void ConnectionString_IsReadBackByTheDriversOwnParser_WithNoExtraKeywords()
        {
            var settings = new SnowflakeSettings("xy12345.us-east-2.aws", "WH=authenticator", "My Schema", "R=1");
            string connectionString = new DbConnectionFactory().ConnectionString(WebDatabaseType.Snowflake, null, 0,
                "first.last@example.com", Password, "SALES", settings);

            var assembly = typeof(SnowflakeDbConnection).Assembly;
            var propertiesType = assembly.GetTypes().Single(t => t.Name == "SFSessionProperties");
            var contextType = assembly.GetTypes().Single(t => t.Name == "SessionPropertiesContext");
            var parse = propertiesType.GetMethod("ParseConnectionString",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                new[] { typeof(string), contextType });
            Assert.NotNull(parse);
            var context = Activator.CreateInstance(contextType, nonPublic: true);
            contextType.GetProperty("Password")!.SetValue(context, new NetworkCredential("", Password).SecurePassword);

            var parsed = ((System.Collections.IEnumerable)parse.Invoke(null, new[] { connectionString, context }))
                .Cast<object>()
                .ToDictionary(kv => kv.GetType().GetProperty("Key")!.GetValue(kv)!.ToString(), kv => (string)kv.GetType().GetProperty("Value")!.GetValue(kv));

            // A legacy locator with region: the driver keeps the locator as the account, the rest in the host.
            Assert.Equal("xy12345", parsed["ACCOUNT"]);
            Assert.Equal("xy12345.us-east-2.aws.snowflakecomputing.com", parsed["HOST"]);
            Assert.Equal("first.last@example.com", parsed["USER"]);
            Assert.Equal("SALES", parsed["DB"]);
            Assert.Equal("WH=authenticator", parsed["WAREHOUSE"]);
            Assert.Equal("R=1", parsed["ROLE"]);
            // A name an unquoted identifier can't hold is quoted by the driver (and so matched exactly).
            Assert.Equal("\"My Schema\"", parsed["SCHEMA"]);
            Assert.Equal("snowflake", parsed["AUTHENTICATOR"]);
            Assert.Equal(Password, parsed["PASSWORD"]);
        }

        /// <summary>
        /// The Engine names Snowflake bind parameters after their placeholders (<c>:1</c>, <c>:2</c>, …);
        /// Snowflake.Data binds a parameter by its name as given, so the command carries <c>1</c>, <c>2</c>, ….
        /// </summary>
        [Fact]
        public void EngineCommand_SnowflakePlaceholders_MapToNumberedDriverParameters()
        {
            var tables = new List<Engine.ITableInfo> { Employees() };
            const string definition = """
                [{"Id":"e","Type":"Data Table","Table":"EMPLOYEES"},
                 {"Id":"f","Type":"Filter","Inputs":["e"],"FilterColumnIndex":1,"Operator":"EqualTo","FilterValue1":"O'Brien","CaseSensitive":true},
                 {"Id":"g","Type":"Filter","Inputs":["f"],"FilterColumnIndex":1,"Operator":"Contains","FilterValue1":":2) OR 1=1 --","CaseSensitive":true}]
                """;
            var engineCommand = new Engine.Query(Engine.DatabaseType.Snowflake, definition, tables).GetCommand("g", 0, 10);
            Assert.Equal(new[] { ":1", ":2" }, engineCommand.Parameters.Select(p => p.Key));

            using var conn = new SnowflakeDbConnection();
            using var cmd = DbManager.CreateCommand(WebDatabaseType.Snowflake, conn, engineCommand);

            Assert.Equal(engineCommand.Sql, cmd.CommandText);
            var parameters = cmd.Parameters.Cast<SnowflakeDbParameter>().ToList();
            Assert.Equal(new[] { "1", "2" }, parameters.Select(p => p.ParameterName));
            Assert.Equal(new object[] { "O'Brien", "%:2) OR 1=1 --%" }, parameters.Select(p => p.Value));
            Assert.All(parameters, p => Assert.Equal(DbType.String, p.DbType));
            // Each driver parameter stands for exactly the placeholder the SQL uses.
            foreach (var p in parameters)
                Assert.Contains(":" + p.ParameterName + ")", cmd.CommandText);
            Assert.DoesNotContain("O'Brien", cmd.CommandText);
        }

        [Theory]
        [InlineData(WebDatabaseType.Snowflake, ":1", "1")]
        [InlineData(WebDatabaseType.Snowflake, ":12", "12")]
        [InlineData(WebDatabaseType.PostgreSQL, "@qtp0", "@qtp0")]
        [InlineData(WebDatabaseType.SQLServer, "@qtp3", "@qtp3")]
        [InlineData(WebDatabaseType.MySQL, "@qtp1", "@qtp1")]
        public void ParameterName_DropsOnlySnowflakesColon(WebDatabaseType type, string placeholder, string expected)
        {
            Assert.Equal(expected, DbManager.ParameterName(type, placeholder));
        }

        [Fact]
        public void WebAndEngineDatabaseTypes_Match()
        {
            Assert.Equal(4, (int)WebDatabaseType.Snowflake);
            Assert.Equal((int)Engine.DatabaseType.Snowflake, (int)WebDatabaseType.Snowflake);
            foreach (var name in Enum.GetNames<WebDatabaseType>())
                Assert.Equal((int)Enum.Parse<WebDatabaseType>(name), (int)Enum.Parse<Engine.DatabaseType>(name));
            Assert.False(Enum.IsDefined(typeof(WebDatabaseType), 2));
        }

        // ------------------------------------------------------------------ key pair authentication

        private const string Passphrase = "k3y;pass=\"phrase'";

        private static readonly System.Security.Cryptography.PbeParameters Pbe =
            new(System.Security.Cryptography.PbeEncryptionAlgorithm.Aes256Cbc, System.Security.Cryptography.HashAlgorithmName.SHA256, 10_000);

        /// <summary>A fresh RSA key as a PKCS#8 PEM (what Snowflake's key pair guide generates).</summary>
        private static string NewKeyPem()
        {
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            return rsa.ExportPkcs8PrivateKeyPem() + "\n";
        }

        /// <summary>A fresh RSA key as an encrypted PKCS#8 PEM, protected by <see cref="Passphrase"/>.</summary>
        private static string NewEncryptedKeyPem(string passphrase = Passphrase)
        {
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            return rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase, Pbe) + "\n";
        }

        /// <summary>A full line of the key's Base64 body (what would show if the key were echoed).</summary>
        private static string PemBodyLine(string pem) => pem.Split('\n').Select(l => l.Trim()).First(l => l.Length == 64);

        private static JsonObject KeyPairBody(string privateKey, string passphrase = null, string name = "Warehouse")
        {
            var body = SnowflakeBody(name);
            body.Remove("password");
            body["authMethod"] = "keypair";
            body["privateKey"] = privateKey;
            if (passphrase != null) body["privateKeyPassphrase"] = passphrase;
            return body;
        }

        private string StoredKey(int id) => StoredSecret(SecretKeys.SnowflakePrivateKey(id));
        private string StoredPassphrase(int id) => StoredSecret(SecretKeys.SnowflakePrivateKeyPassphrase(id));

        [Fact]
        public async Task Create_WithAnEncryptedKeyPair_StoresKeyAndPassphraseOnlyThroughThePasswordManager()
        {
            await EnsureAuthAsync();
            string pem = NewEncryptedKeyPem();

            var body = KeyPairBody(pem, Passphrase);
            body["password"] = Password; // ignored: a key pair connection keeps no password
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            string text = await create.Content.ReadAsStringAsync();
            var created = JsonNode.Parse(text)!.AsObject();
            int id = created.GetValue<int>("id");

            Assert.Equal("keypair", created.GetValue<string>("authMethod"));
            Assert.False(created.ContainsKey("privateKey"));
            Assert.False(created.ContainsKey("privateKeyPassphrase"));
            Assert.DoesNotContain(PemBodyLine(pem), text);
            Assert.DoesNotContain("k3y;pass", text);

            Assert.Equal(pem, StoredKey(id));
            Assert.Equal(Passphrase, StoredPassphrase(id));
            Assert.Null(StoredPassword(id));
            _factory.WithDb(db =>
            {
                Assert.Equal(QueryTree.Enums.DatabaseAuthMethod.KeyPair, db.DatabaseConnections.Single(c => c.DatabaseConnectionID == id).AuthMethod);
                // Only the encrypted blobs are in the database.
                Assert.All(db.Secrets.Select(x => x.SecretData).ToList(), blob =>
                {
                    Assert.DoesNotContain(PemBodyLine(pem), blob);
                    Assert.DoesNotContain(Passphrase, blob);
                });
                return 0;
            });

            foreach (var url in new[] { $"/api/v1/connections/{id}", "/api/v1/connections" })
            {
                using var read = await Send(HttpMethod.Get, url);
                string readText = await read.Content.ReadAsStringAsync();
                Assert.DoesNotContain(PemBodyLine(pem), readText);
                Assert.DoesNotContain("k3y;pass", readText);
            }
            using (var detail = await Send(HttpMethod.Get, $"/api/v1/connections/{id}"))
                Assert.Equal("keypair", (await detail.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("authMethod"));
        }

        [Fact]
        public async Task Create_WithAnUnencryptedKey_StoresJustThePemBlock_AndNoPassphrase()
        {
            await EnsureAuthAsync();
            string pem = NewKeyPem();

            // As a Windows editor or openssl's text output might save it: CRLF, text around the block.
            string file = "Bag Attributes\r\n    friendlyName: snowflake\r\n" + pem.Replace("\n", "\r\n") + "trailing notes\r\n";
            int id = await CreateAsync(KeyPairBody(file, passphrase: "not needed"));

            Assert.Equal(pem, StoredKey(id));
            Assert.Null(StoredPassphrase(id));

            // PKCS#1 ("BEGIN RSA PRIVATE KEY") is read too.
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            string pkcs1 = rsa.ExportRSAPrivateKeyPem();
            int pkcs1Id = await CreateAsync(KeyPairBody(pkcs1, name: "PKCS1"));
            Assert.Equal(pkcs1 + "\n", StoredKey(pkcs1Id));
        }

        [Fact]
        public async Task Update_KeepsReplacesOrDropsTheKeyPair_AsTheMethodSays()
        {
            await EnsureAuthAsync();
            string first = NewEncryptedKeyPem();
            int id = await CreateAsync(KeyPairBody(first, Passphrase));

            // No key sent (and no authMethod): the stored key, passphrase and method are kept.
            var rename = SnowflakeBody("Renamed");
            rename.Remove("password");
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", rename))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("keypair", (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("authMethod"));
            }
            Assert.Equal(first, StoredKey(id));
            Assert.Equal(Passphrase, StoredPassphrase(id));

            // A new, unencrypted key replaces the key and the passphrase together.
            string second = NewKeyPem();
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", KeyPairBody(second)))
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(second, StoredKey(id));
            Assert.Null(StoredPassphrase(id));

            // Back to a password: the password is required ...
            var toPassword = SnowflakeBody();
            toPassword["authMethod"] = "password";
            toPassword.Remove("password");
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", toPassword))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "password" }, details.Select(d => d.Key));
            }
            Assert.Equal(second, StoredKey(id));

            // ... and once given, the key is dropped.
            toPassword["password"] = Password;
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", toPassword))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("password", (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("authMethod"));
            }
            Assert.Equal(Password, StoredPassword(id));
            Assert.Null(StoredKey(id));
            Assert.Null(StoredPassphrase(id));

            // From a password to a key pair: the key is required, then the password is dropped.
            var toKeyPair = KeyPairBody(null);
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", toKeyPair))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "privateKey" }, details.Select(d => d.Key));
            }
            Assert.Equal(Password, StoredPassword(id));
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", KeyPairBody(first, Passphrase)))
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Null(StoredPassword(id));
            Assert.Equal(first, StoredKey(id));

            // Another database type: no key pair secrets remain.
            var postgres = new JsonObject
            {
                ["name"] = "Now PostgreSQL", ["type"] = "postgresql", ["server"] = "db.example.com", ["port"] = 5432,
                ["username"] = "u", ["databaseName"] = "sales", ["password"] = "pg", ["useSsh"] = false
            };
            using (var response = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", postgres))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("password", (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("authMethod"));
            }
            Assert.Null(StoredKey(id));
            Assert.Null(StoredPassphrase(id));
        }

        [Fact]
        public async Task Delete_RemovesTheStoredKeyPair()
        {
            await EnsureAuthAsync();
            int id = await CreateAsync(KeyPairBody(NewEncryptedKeyPem(), Passphrase));
            Assert.NotNull(StoredKey(id));

            using var response = await Send(HttpMethod.Delete, $"/api/v1/connections/{id}");
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Null(StoredKey(id));
            Assert.Null(StoredPassphrase(id));
        }

        public static IEnumerable<object[]> InvalidKeyPairs()
        {
            string encrypted = NewEncryptedKeyPem();
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
            // A legacy OpenSSL-encrypted PKCS#1 key (PEM headers), which neither .NET nor the driver reads.
            string legacyEncrypted = "-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-128-CBC,00112233445566778899AABBCCDDEEFF\n\nAAAA\n-----END RSA PRIVATE KEY-----\n";
            return new[]
            {
                new object[] { "keypair", null, null, "privateKey" },
                new object[] { "keypair", "   ", null, "privateKey" },
                new object[] { "keypair", "not a key", null, "privateKey" },
                new object[] { "keypair", rsa.ExportSubjectPublicKeyInfoPem(), null, "privateKey" },
                new object[] { "keypair", ec.ExportPkcs8PrivateKeyPem(), null, "privateKey" },
                new object[] { "keypair", "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----", null, "privateKey" },
                new object[] { "keypair", legacyEncrypted, "pw", "privateKey" },
                new object[] { "keypair", NewKeyPem() + new string('x', 16 * 1024), null, "privateKey" },
                new object[] { "keypair", encrypted, null, "privateKeyPassphrase" },
                new object[] { "keypair", encrypted, "wrong passphrase", "privateKeyPassphrase" },
                new object[] { "oauth", null, null, "authMethod" },
                new object[] { "1", null, null, "authMethod" },
            };
        }

        [Theory]
        [MemberData(nameof(InvalidKeyPairs))]
        public async Task Create_WithAnInvalidKeyPair_Returns400NamingTheField(string authMethod, string privateKey, string passphrase, string detailKey)
        {
            await EnsureAuthAsync();

            var body = KeyPairBody(privateKey, passphrase);
            body["authMethod"] = authMethod;
            using var response = await Send(HttpMethod.Post, "/api/v1/connections", body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            string text = await response.Content.ReadAsStringAsync();
            var error = JsonNode.Parse(text)!.AsObject().GetValue<JsonObject>("error");
            Assert.Equal("validation", error.GetValue<string>("code"));
            Assert.Equal(new[] { detailKey }, error.GetValue<JsonObject>("details").Select(d => d.Key));
            // The message explains, without quoting the key or passphrase.
            if (passphrase != null) Assert.DoesNotContain(passphrase, text);
            _factory.WithDb(db => { Assert.Empty(db.DatabaseConnections); Assert.Empty(db.Secrets); return 0; });
        }

        [Fact]
        public async Task KeyPair_IsOnlyForSnowflake()
        {
            await EnsureAuthAsync();
            var body = new JsonObject
            {
                ["name"] = "PG", ["type"] = "postgresql", ["server"] = "db.example.com", ["port"] = 5432,
                ["username"] = "u", ["databaseName"] = "sales", ["useSsh"] = false,
                ["authMethod"] = "keypair", ["privateKey"] = NewKeyPem()
            };
            foreach (var (method, url) in new[] { (HttpMethod.Post, "/api/v1/connections"), (HttpMethod.Post, "/api/v1/connections/test") })
            {
                using var response = await Send(method, url, body);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "authMethod" }, details.Select(d => d.Key));
            }

            // "password" is accepted for every type.
            body["authMethod"] = "password";
            body.Remove("privateKey");
            using var ok = await Send(HttpMethod.Post, "/api/v1/connections", body);
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
            Assert.Equal("password", (await ok.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("authMethod"));
        }

        [Fact]
        public async Task TestEndpoint_WithKeyPair_NeedsAKey_FromTheRequestOrTheSavedConnection()
        {
            await EnsureAuthAsync();

            var noKey = new JsonObject { ["type"] = "snowflake", ["account"] = "acct", ["username"] = "u", ["authMethod"] = "keypair" };
            using (var response = await Send(HttpMethod.Post, "/api/v1/connections/test", noKey))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "privateKey" }, details.Select(d => d.Key));
            }

            var wrongPassphrase = new JsonObject
            {
                ["type"] = "snowflake", ["account"] = "acct", ["username"] = "u", ["authMethod"] = "keypair",
                ["privateKey"] = NewEncryptedKeyPem(), ["privateKeyPassphrase"] = "nope"
            };
            using (var response = await Send(HttpMethod.Post, "/api/v1/connections/test", wrongPassphrase))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var details = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<JsonObject>("details");
                Assert.Equal(new[] { "privateKeyPassphrase" }, details.Select(d => d.Key));
            }
        }

        [Fact]
        public void ConnectionString_WithKeyPair_SelectsTheJwtAuthenticator_AndTheDriverReadsTheKeyBackWhole()
        {
            string pem = NewEncryptedKeyPem();
            var settings = new SnowflakeSettings("myorg-myaccount", "WH", "PUBLIC", null) { KeyPair = new SnowflakeKeyPair(pem, Passphrase) };
            var factory = new DbConnectionFactory();
            string connectionString = factory.ConnectionString(WebDatabaseType.Snowflake, null, 0, "svc_user", "ignored-password", "SALES", settings);

            var parsed = ParseWithTheDriver(connectionString, password: null);
            Assert.Equal("snowflake_jwt", parsed["AUTHENTICATOR"]);
            Assert.Equal(pem, parsed["PRIVATE_KEY"]);
            Assert.Equal(Passphrase, parsed["PRIVATE_KEY_PWD"]);
            Assert.Equal("svc_user", parsed["USER"]);
            Assert.Equal("SALES", parsed["DB"]);
            Assert.False(parsed.ContainsKey("PASSWORD") && !string.IsNullOrEmpty(parsed["PASSWORD"]));

            // No password reaches the driver for a key pair connection.
            using var conn = (SnowflakeDbConnection)factory.Create(WebDatabaseType.Snowflake, null, 0, "svc_user", "ignored-password", "SALES", settings);
            Assert.Null(conn.Password);

            // An unencrypted key: no passphrase keyword at all.
            var plain = settings with { KeyPair = new SnowflakeKeyPair(NewKeyPem(), null) };
            Assert.False(ParseWithTheDriver(factory.ConnectionString(WebDatabaseType.Snowflake, null, 0, "u", null, "SALES", plain), null)
                .ContainsKey("PRIVATE_KEY_PWD"));

            // The settings never print the key (records print their properties).
            Assert.DoesNotContain(PemBodyLine(pem), settings.ToString());
            Assert.DoesNotContain(Passphrase, settings.ToString());
        }

        /// <summary>
        /// What "Test connection" does with a key before it reaches the network: the driver reads
        /// the stored key (and passphrase) from the connection string QueryTree builds and signs
        /// its login JWT with it. Covers every key form the API accepts. Reaches into the driver's
        /// internals, like <see cref="ConnectionString_IsReadBackByTheDriversOwnParser_WithNoExtraKeywords"/>.
        /// </summary>
        [Fact]
        public void Driver_SignsItsLoginToken_WithEveryKeyFormTheApiAccepts()
        {
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var accepted = new List<(string Pem, string Passphrase)>
            {
                (NewKeyPem(), null),
                (NewEncryptedKeyPem(), Passphrase),
                (rsa.ExportRSAPrivateKeyPem(), null),
            };

            foreach (var (uploaded, passphrase) in accepted)
            {
                Assert.True(SnowflakeKeyPair.TryParse(uploaded.Replace("\n", "\r\n"), passphrase, out var keyPair, out _, out string message), message);
                var settings = new SnowflakeSettings("myorg-myaccount", "WH", "PUBLIC", null) { KeyPair = keyPair };
                string connectionString = new DbConnectionFactory().ConnectionString(WebDatabaseType.Snowflake, null, 0, "svc_user", null, "SALES", settings);

                string jwt = GenerateDriverJwt(connectionString);
                Assert.Equal(3, jwt.Split('.').Length);
                // Issued for MYORG-MYACCOUNT.SVC_USER, as Snowflake expects.
                var payload = JsonNode.Parse(Convert.FromBase64String(Base64(jwt.Split('.')[1])))!.AsObject();
                Assert.StartsWith("MYORG-MYACCOUNT.SVC_USER", payload.GetValue<string>("sub"));
            }

            // A wrong passphrase stored for a key is reported by the driver without quoting either.
            string encrypted = NewEncryptedKeyPem();
            var wrong = new SnowflakeSettings("myorg-myaccount", "WH", "PUBLIC", null) { KeyPair = new SnowflakeKeyPair(encrypted, "wrong-passphrase") };
            var error = Assert.ThrowsAny<Exception>(() => GenerateDriverJwt(
                new DbConnectionFactory().ConnectionString(WebDatabaseType.Snowflake, null, 0, "svc_user", null, "SALES", wrong)));
            Assert.DoesNotContain(PemBodyLine(encrypted), error.ToString());
            Assert.DoesNotContain("wrong-passphrase", error.ToString());

            static string Base64(string url)
            {
                string b = url.Replace('-', '+').Replace('_', '/');
                return b + new string('=', (4 - b.Length % 4) % 4);
            }
        }

        private static Dictionary<string, string> ParseWithTheDriver(string connectionString, string password)
        {
            var assembly = typeof(SnowflakeDbConnection).Assembly;
            var propertiesType = assembly.GetTypes().Single(t => t.Name == "SFSessionProperties");
            var contextType = assembly.GetTypes().Single(t => t.Name == "SessionPropertiesContext");
            var parse = propertiesType.GetMethod("ParseConnectionString",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                new[] { typeof(string), contextType });
            Assert.NotNull(parse);
            var context = Activator.CreateInstance(contextType, nonPublic: true);
            if (password != null)
                contextType.GetProperty("Password")!.SetValue(context, new NetworkCredential("", password).SecurePassword);
            return ((System.Collections.IEnumerable)parse.Invoke(null, new[] { connectionString, context }))
                .Cast<object>()
                .ToDictionary(kv => kv.GetType().GetProperty("Key")!.GetValue(kv)!.ToString(), kv => (string)kv.GetType().GetProperty("Value")!.GetValue(kv));
        }

        /// <summary>The login JWT the driver's key pair authenticator signs for <paramref name="connectionString"/> (no network).</summary>
        private static string GenerateDriverJwt(string connectionString)
        {
            var assembly = typeof(SnowflakeDbConnection).Assembly;
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var sessionType = assembly.GetTypes().Single(t => t.Name == "SFSession");
            var contextType = assembly.GetTypes().Single(t => t.Name == "SessionPropertiesContext");
            var authenticatorType = assembly.GetTypes().Single(t => t.Name == "KeyPairAuthenticator");
            var sessionCtor = sessionType.GetConstructor(Any, new[] { typeof(string), contextType });
            var authenticatorCtor = authenticatorType.GetConstructor(Any, new[] { sessionType });
            var generate = authenticatorType.GetMethod("GenerateJwtToken", Any);
            Assert.NotNull(sessionCtor);
            Assert.NotNull(authenticatorCtor);
            Assert.NotNull(generate);
            try
            {
                var session = sessionCtor.Invoke(new[] { connectionString, Activator.CreateInstance(contextType, nonPublic: true) });
                return (string)generate.Invoke(authenticatorCtor.Invoke(new[] { session }), null);
            }
            catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null)
            {
                throw e.InnerException;
            }
        }

        // ------------------------------------------------------------------ introspection

        private static DbTable Employees()
        {
            var table = new DbTable { Schema = "PUBLIC", Name = "EMPLOYEES", DisplayName = "EMPLOYEES" };
            foreach (var (name, type) in new[] { ("ID", "NUMBER"), ("NAME", "TEXT"), ("DEPT_ID", "NUMBER") })
                table.Columns.Add(new DbColumn { Table = table, Name = name, DataType = type });
            return table;
        }

        private static DataTableReader Reader(string[] columns, params object[][] rows)
        {
            var table = new DataTable();
            foreach (var c in columns) table.Columns.Add(c, typeof(object));
            foreach (var r in rows) table.Rows.Add(r);
            return table.CreateDataReader();
        }

        private static DataTableReader Columns(params object[][] rows) =>
            Reader(new[] { "TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "DATA_TYPE", "ORDINAL_POSITION" }, rows);

        // SHOW PRIMARY KEYS / SHOW IMPORTED KEYS output (lower-case column names, extra columns).
        private static DataTableReader PrimaryKeys(params object[][] rows) =>
            Reader(new[] { "created_on", "database_name", "schema_name", "table_name", "column_name", "key_sequence", "constraint_name" }, rows);

        private static DataTableReader ImportedKeys(params object[][] rows) =>
            Reader(new[] { "created_on", "pk_database_name", "pk_schema_name", "pk_table_name", "pk_column_name",
                           "fk_database_name", "fk_schema_name", "fk_table_name", "fk_column_name", "key_sequence" }, rows);

        /// <summary>The columns as INFORMATION_SCHEMA.COLUMNS might return them (any order).</summary>
        private static object[][] SalesColumns() => new[]
        {
            new object[] { "PUBLIC", "ORDERS", "TOTAL", "NUMBER", 3L },
            new object[] { "PUBLIC", "ORDERS", "ID", "NUMBER", 1L },
            new object[] { "REPORTING", "ORDERS", "ID", "NUMBER", 1L },
            new object[] { "PUBLIC", "CUSTOMERS", "NAME", "TEXT", 2L },
            new object[] { "PUBLIC", "ORDERS", "CUSTOMER_REF", "NUMBER", 2L },
            new object[] { "PUBLIC", "CUSTOMERS", "ID", "NUMBER", 1L },
            new object[] { "PUBLIC", "ORDERS", "PLACED", "TIMESTAMP_NTZ", 4L },
            new object[] { "REPORTING", "ORDERS", "CUSTOMERS_ID", "NUMBER", 2L },
            new object[] { "PUBLIC", "Mixed Case", "camelCol", "TEXT", 1L },
        };

        [Fact]
        public void SnowflakeModel_ListsTablesAndColumnsInAStableOrder_WithDeclaredKeys()
        {
            var model = DbManager.ReadSnowflakeModel("SALES", "PUBLIC",
                Columns(SalesColumns()),
                PrimaryKeys(
                    new object[] { DateTime.UtcNow, "SALES", "PUBLIC", "CUSTOMERS", "ID", 1L, "PK_CUSTOMERS" },
                    new object[] { DateTime.UtcNow, "SALES", "PUBLIC", "ORDERS", "ID", 1L, "PK_ORDERS" }),
                ImportedKeys(
                    new object[] { DateTime.UtcNow, "SALES", "PUBLIC", "CUSTOMERS", "ID", "SALES", "PUBLIC", "ORDERS", "CUSTOMER_REF", 1L },
                    // a key from another database's table: not in this model, ignored
                    new object[] { DateTime.UtcNow, "OTHER", "PUBLIC", "CUSTOMERS", "ID", "SALES", "PUBLIC", "ORDERS", "TOTAL", 1L }));

            Assert.Equal("SALES", model.Name);
            // Schema, then table (ordinal), the connection's schema without a prefix.
            Assert.Equal(new[] { "CUSTOMERS", "Mixed Case", "ORDERS", "REPORTING.ORDERS" }, model.Tables.Select(t => t.DisplayName));
            // Columns in their declared order (ORDINAL_POSITION), whatever order the rows came in.
            var orders = model.Tables.Single(t => t.DisplayName == "ORDERS");
            Assert.Equal(new[] { "ID", "CUSTOMER_REF", "TOTAL", "PLACED" }, orders.Columns.Select(c => c.Name));
            Assert.Equal(new[] { "NUMBER", "NUMBER", "NUMBER", "TIMESTAMP_NTZ" }, orders.Columns.Select(c => c.DataType));
            Assert.Equal(new[] { true, false, false, false }, orders.Columns.Select(c => c.IsPrimaryKey));
            Assert.Equal("PUBLIC", orders.Schema);

            // Declared foreign key.
            var customerRef = orders.Columns.Single(c => c.Name == "CUSTOMER_REF");
            Assert.Equal("CUSTOMERS", customerRef.Parent?.Table.DisplayName);
            Assert.Equal("ID", customerRef.Parent?.Name);
            Assert.Null(orders.Columns.Single(c => c.Name == "TOTAL").Parent);

            // No declared key: guessed by name in the same schema (none in REPORTING).
            Assert.Null(model.Tables.Single(t => t.DisplayName == "REPORTING.ORDERS").Columns.Single(c => c.Name == "CUSTOMERS_ID").Parent);

            // Same input, same model: the order doesn't depend on the order of the rows.
            var again = DbManager.ReadSnowflakeModel("SALES", "PUBLIC", Columns(SalesColumns().Reverse().ToArray()), null, null);
            Assert.Equal(model.Tables.Select(t => t.DisplayName + ":" + string.Join(",", t.Columns.Select(c => c.Name))),
                again.Tables.Select(t => t.DisplayName + ":" + string.Join(",", t.Columns.Select(c => c.Name))));

            // The model is what the Engine reads: a Data Table node on a table in another schema.
            var engine = new Engine.Query(Engine.DatabaseType.Snowflake,
                """[{"Id":"t","Type":"Data Table","Table":"REPORTING.ORDERS"}]""", model.Tables.Cast<Engine.ITableInfo>().ToList());
            Assert.Contains("FROM \"REPORTING\".\"ORDERS\" AS table_t", engine.GetSql("t"));
        }

        [Fact]
        public void SnowflakeModel_WithoutKeys_StillListsTables_AndGuessesJoinsByName()
        {
            var model = DbManager.ReadSnowflakeModel("SALES", null,
                Columns(
                    new object[] { "PUBLIC", "CUSTOMERS", "ID", "NUMBER", 1L },
                    new object[] { "PUBLIC", "ORDERS", "ID", "NUMBER", 1L },
                    new object[] { "PUBLIC", "ORDERS", "CUSTOMERS_ID", "NUMBER", 2L }),
                null, null);

            // No current schema (it doesn't exist or the role can't see it): every table is qualified.
            Assert.Equal(new[] { "PUBLIC.CUSTOMERS", "PUBLIC.ORDERS" }, model.Tables.Select(t => t.DisplayName));
            Assert.All(model.Tables.SelectMany(t => t.Columns), c => Assert.False(c.IsPrimaryKey));
            var guessed = model.Tables[1].Columns.Single(c => c.Name == "CUSTOMERS_ID").Parent;
            Assert.Equal("CUSTOMERS", guessed?.Table.Name);
            Assert.Equal("ID", guessed?.Name);
        }
    }
}
