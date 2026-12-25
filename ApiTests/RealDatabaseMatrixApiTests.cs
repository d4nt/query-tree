using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The real-database matrix: through the real <c>/api/v1</c> API, test the connection,
    /// introspect the tables (with foreign keys) and run join + filter + summarise reports on
    /// SQL Server, PostgreSQL and MySQL, each loaded with the sample sales schema from
    /// <c>docker/seed/</c>. Expected rows are computed here from the seed's formulas, not
    /// read back from a database.
    ///
    /// Each database is reached directly, and PostgreSQL and MySQL also through the compose
    /// SSH bastion (<c>docker/ssh-bastion/</c>), once with a password (<c>tunnelpw</c>) and once
    /// with a key file uploaded through <c>/api/v1/ssh-keys</c> (<c>tunnelkey</c>).
    ///
    /// Snowflake (target <c>snowflake</c>) has no container: it runs on a real account named by
    /// <c>QUERYTREE_SNOWFLAKE_*</c> environment variables (<see cref="SnowflakeLiveAccount"/>) and
    /// is left out when they aren't set. Every node type is in RealDatabaseMatrixApiTests.Nodes.cs,
    /// what only Snowflake needs in RealDatabaseMatrixApiTests.Snowflake.cs.
    ///
    /// Skipped unless <c>QUERYTREE_LIVE_DB_TESTS</c> is set (<c>1</c> / <c>all</c>, or a comma
    /// list of targets such as <c>mysql,postgresql-ssh</c>; see <see cref="Targets"/>), so a plain
    /// <c>dotnet test</c> stays self-contained. Run them with <c>docker/live-db-tests.sh</c>
    /// (see docs/dev.md).
    /// </summary>
    [Trait("Category", "LiveDatabase")]
    public partial class RealDatabaseMatrixApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private readonly ITestOutputHelper _output;
        private string _token;
        private int? _sshKeyId;

        public RealDatabaseMatrixApiTests(ITestOutputHelper output)
        {
            _output = output;
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        // ------------------------------------------------------------------ targets

        public const string Snowflake = "snowflake";

        /// <summary>How QueryTree reaches the database.</summary>
        public const string Direct = "direct", SshPassword = "ssh-password", SshKey = "ssh-key";

        /// <summary>
        /// Every (database, transport) pair. A target's name is the database for a direct
        /// connection (<c>postgresql</c>) and database-transport otherwise
        /// (<c>postgresql-ssh-key</c>). SQL Server has no SSH option in QueryTree.
        /// </summary>
        private static readonly (string Type, string Transport)[] AllTargets =
        {
            ("sqlserver", Direct), ("postgresql", Direct), ("mysql", Direct),
            ("postgresql", SshPassword), ("mysql", SshPassword),
            ("postgresql", SshKey), ("mysql", SshKey),
            (Snowflake, Direct),
        };

        private static string TargetName((string Type, string Transport) t) => t.Transport == Direct ? t.Type : $"{t.Type}-{t.Transport}";

        /// <summary>
        /// The targets selected by <c>QUERYTREE_LIVE_DB_TESTS</c>, a comma list of: <c>1</c> /
        /// <c>true</c> / <c>all</c> (everything), <c>direct</c> (the three compose databases, no SSH),
        /// <c>ssh</c> (every SSH target), a database (<c>mysql</c>: direct only),
        /// <c>&lt;database&gt;-ssh</c> (both SSH auths) or a single target name
        /// (<c>postgresql-ssh-key</c>). <c>snowflake</c> (also in <c>all</c>, not in
        /// <c>direct</c>) is only a target when its account is configured.
        /// </summary>
        public static IEnumerable<(string Type, string Transport)> Targets() =>
            Targets(Env(LiveDatabaseTheoryAttribute.Variable, "all"), SnowflakeLiveAccount.IsConfigured);

        internal static IEnumerable<(string Type, string Transport)> Targets(string selection, bool snowflakeConfigured)
        {
            var tokens = selection.ToLowerInvariant()
                .Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToHashSet();
            return AllTargets.Where(t => t.Type != Snowflake || snowflakeConfigured).Where(t =>
                tokens.Overlaps(new[] { "1", "true", "all", TargetName(t) })
                || (t.Transport == Direct && t.Type != Snowflake && tokens.Contains("direct"))
                || (t.Transport != Direct && (tokens.Contains("ssh") || tokens.Contains(t.Type + "-ssh"))));
        }

        public static IEnumerable<object[]> Databases() => Targets().Select(t => new object[] { t.Type, t.Transport });

        /// <summary>The selected SSH targets (one null placeholder when none is selected, so the theory still has data).</summary>
        public static IEnumerable<object[]> SshDatabases()
        {
            var ssh = Targets().Where(t => t.Transport != Direct).Select(t => new object[] { t.Type, t.Transport }).ToList();
            return ssh.Count > 0 ? ssh : new List<object[]> { new object[] { null, null } };
        }

        /// <summary>
        /// The docker-compose.yml services; host and ports can be overridden by environment
        /// variables. Over SSH the app connects to the bastion, and the database host is the
        /// compose service name as the bastion sees it (its sshd only forwards to those).
        /// </summary>
        private JsonObject ConnectionBody(string type, string transport = Direct, string password = null,
            string sshUsername = null, string sshPassword = null)
        {
            if (type == Snowflake) return SnowflakeBody(password);

            var (port, user, defaultPassword, service, servicePort) = type switch
            {
                "sqlserver" => (int.Parse(Env("QUERYTREE_LIVE_MSSQL_PORT", "1433"), CultureInfo.InvariantCulture), "sa", "QueryTree!dev", "mssql", 1433),
                "postgresql" => (int.Parse(Env("QUERYTREE_LIVE_POSTGRES_PORT", "5432"), CultureInfo.InvariantCulture), "querytree", "querytree", "postgres", 5432),
                "mysql" => (int.Parse(Env("QUERYTREE_LIVE_MYSQL_PORT", "3306"), CultureInfo.InvariantCulture), "querytree", "querytree", "mysql", 3306),
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            var body = new JsonObject
            {
                ["name"] = $"Live {type} ({transport})",
                ["type"] = type,
                ["server"] = transport == Direct ? Env("QUERYTREE_LIVE_DB_HOST", "localhost") : service,
                ["port"] = transport == Direct ? port : servicePort,
                ["username"] = user,
                ["password"] = password ?? defaultPassword,
                ["databaseName"] = "querytree",
                ["useSsh"] = transport != Direct
            };
            if (transport != Direct)
            {
                body["sshServer"] = Env("QUERYTREE_LIVE_SSH_HOST", "localhost");
                body["sshPort"] = int.Parse(Env("QUERYTREE_LIVE_SSH_PORT", "2222"), CultureInfo.InvariantCulture);
                if (transport == SshPassword)
                {
                    body["sshUsername"] = sshUsername ?? "tunnelpw";
                    body["sshPassword"] = sshPassword ?? "tunnelpw";
                }
                else
                {
                    body["sshUsername"] = sshUsername ?? "tunnelkey";
                    body["sshKeyId"] = _sshKeyId ?? throw new InvalidOperationException("upload the SSH key first (PrepareAsync)");
                }
            }
            return body;
        }

        /// <summary>The bastion's key user's private key (docker/ssh-bastion/gen-keys.sh), or <c>QUERYTREE_LIVE_SSH_KEY</c>.</summary>
        private static string SshKeyPath()
        {
            if (Environment.GetEnvironmentVariable("QUERYTREE_LIVE_SSH_KEY") is { Length: > 0 } path) return path;
            for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "QueryTree.sln")))
                    return System.IO.Path.Combine(dir.FullName, "docker", "ssh-bastion", "keys", "bastion_test_key");
            }
            throw new InvalidOperationException("repository root (QueryTree.sln) not found; set QUERYTREE_LIVE_SSH_KEY");
        }

        private static string Env(string name, string fallback) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

        // ------------------------------------------------------------------ the expected data (docker/seed/*)

        private static readonly string[] CustomerCountries =
        {
            "Netherlands", "USA", "Germany", "USA", "UK", "New Zealand",
            "USA", "Austria", "USA", "Australia", "USA", "France"
        };

        private sealed record SeedOrder(int Id, int CustomerId, DateTime Date, string Status, decimal Amount);

        private static readonly SeedOrder[] Orders = Enumerable.Range(1, 240).Select(g => new SeedOrder(
            g,
            ((g - 1) % 12) + 1,
            new DateTime(2025, 1, 1).AddDays((g * 37) % 334),
            g % 11 == 0 ? "Cancelled" : g % 5 == 0 ? "Pending" : "Shipped",
            40 + (g * 53) % 460 + (g % 7) * 0.25m)).ToArray();

        // ------------------------------------------------------------------ helpers

        private async Task SignInAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, $"live-{Guid.NewGuid():N}@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        /// <summary>Signs in and, for the key transport, uploads the bastion's key as that user (as the SPA does).</summary>
        private async Task PrepareAsync(string transport)
        {
            await SignInAsync();
            if (transport != SshKey) return;

            string path = SshKeyPath();
            Assert.True(System.IO.File.Exists(path), $"SSH key {path} not found: run docker/ssh-bastion/gen-keys.sh (docker/live-db-tests.sh does)");
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(await System.IO.File.ReadAllBytesAsync(path));
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "file", "bastion_test_key");
            using var upload = await _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Post, "/api/v1/ssh-keys") { Content = form }, _token));
            _sshKeyId = (await Ok(upload, HttpStatusCode.Created)).GetValue<int>("id");
        }

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonNode body) =>
            _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) }, _token));

        private static async Task<JsonNode> Ok(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"expected {(int)expected}, got {(int)response.StatusCode}: {text}");
            return JsonNode.Parse(text);
        }

        private async Task<int> CreateConnectionAsync(string type, string transport)
        {
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", ConnectionBody(type, transport));
            return (await Ok(create, HttpStatusCode.Created)).GetValue<int>("id");
        }

        private async Task<JsonArray> TablesAsync(int connectionId)
        {
            using var response = await _client.GetAsync($"/api/v1/connections/{connectionId}/tables");
            return (JsonArray)await Ok(response);
        }

        /// <summary>
        /// The seed's names as the database reports them: Snowflake stores the seed's unquoted
        /// names in upper case, the others as written.
        /// </summary>
        private static string Named(string type, string name) => type == Snowflake ? name.ToUpperInvariant() : name;

        private static string[] Named(string type, params string[] names) => names.Select(n => Named(type, n)).ToArray();

        /// <summary>
        /// Compares result headers: they mix the database's names with the Engine's words
        /// ("Total TOTAL_AMOUNT" on Snowflake), so case is ignored there only.
        /// </summary>
        private static StringComparer HeaderComparer(string type) => type == Snowflake ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private static void AssertHeaders(string type, JsonNode results, params string[] expected) =>
            Assert.Equal(expected, results.GetValue<JsonArray>("columns").Select(c => c.GetValue<string>()).ToArray(), HeaderComparer(type));

        /// <summary>
        /// A table by display name, in any case (so by name alone in the connection's own schema,
        /// SCHEMA.TABLE in others).
        /// </summary>
        private static JsonObject Table(JsonArray tables, string name) =>
            (JsonObject)tables.SingleOrDefault(t => string.Equals(t.GetValue<string>("displayName"), name, StringComparison.OrdinalIgnoreCase))
            ?? throw new Xunit.Sdk.XunitException($"table {name} not introspected; got {tables.ToJsonString()}");

        private static List<string> ColumnNames(JsonArray tables, string table) =>
            Table(tables, table).GetValue<JsonArray>("columns").Select(c => c.GetValue<string>("name")).ToList();

        /// <summary>A Data Table node on a seed table, named as introspected.</summary>
        private static JsonObject DataTable(JsonArray tables, string id, string table) => new JsonObject
        {
            ["Id"] = id, ["Type"] = "Data Table", ["Table"] = Table(tables, table).GetValue<string>("displayName")
        };

        private static int Index(List<string> columns, string name)
        {
            int i = columns.FindIndex(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            Assert.True(i >= 0, $"column {name} not in [{string.Join(", ", columns)}]");
            return i;
        }

        private static JsonArray Nodes(params JsonObject[] nodes) => new JsonArray(nodes.Select(n => (JsonNode)n).ToArray());

        private static decimal Dec(JsonNode value) => value.GetValueKind() switch
        {
            JsonValueKind.Number => value.GetValue<decimal>(),
            JsonValueKind.String => decimal.Parse(value.GetValue<string>(), CultureInfo.InvariantCulture),
            var kind => throw new Xunit.Sdk.XunitException($"not a number: {kind} {value.ToJsonString()}")
        };

        /// <summary>Orders joined to customers on <c>customer_id</c>, then a filter and a summary on the joined columns.</summary>
        private static JsonArray JoinFilterSummarise(JsonArray tables, JsonObject filter, JsonObject summarise)
        {
            var joined = ColumnNames(tables, "orders").Concat(ColumnNames(tables, "customers")).ToList();
            filter["Id"] = "flt"; filter["Type"] = "Filter"; filter["Inputs"] = new JsonArray("jn");
            summarise["Id"] = "sum"; summarise["Type"] = "Summarize"; summarise["Inputs"] = new JsonArray("flt");
            ResolveColumns(filter, joined);
            ResolveColumns(summarise, joined);
            return Nodes(
                DataTable(tables, "ord", "orders"),
                DataTable(tables, "cus", "customers"),
                new JsonObject
                {
                    ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("ord", "cus"), ["JoinType"] = "Inner",
                    ["Table1Column"] = joined[Index(joined, "customer_id")], ["Table2Column"] = joined[Index(joined, "customer_id")]
                },
                filter,
                summarise);
        }

        /// <summary>Replaces column names written as "@name" with their index in <paramref name="columns"/>.</summary>
        private static void ResolveColumns(JsonObject node, List<string> columns)
        {
            foreach (var key in node.Select(p => p.Key).ToList())
            {
                switch (node[key])
                {
                    case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.GetValue<string>().StartsWith('@'):
                        node[key] = Index(columns, v.GetValue<string>()[1..]);
                        break;
                    case JsonArray arr:
                        node[key] = new JsonArray(arr.Select(e =>
                            e is JsonValue ev && ev.GetValueKind() == JsonValueKind.String && ev.GetValue<string>().StartsWith('@')
                                ? (JsonNode)Index(columns, ev.GetValue<string>()[1..])
                                : e?.DeepClone()).ToArray());
                        break;
                }
            }
        }

        private async Task<JsonNode> PreviewAsync(int connectionId, JsonArray nodes, string nodeId, int start = 0, int length = 1000)
        {
            using var response = await Send(HttpMethod.Post, $"/api/v1/connections/{connectionId}/preview",
                new JsonObject { ["nodes"] = nodes.DeepClone(), ["nodeId"] = nodeId, ["start"] = start, ["length"] = length });
            var body = await Ok(response);
            _output.WriteLine(body["sql"]?.GetValue<string>());
            return body;
        }

        // ------------------------------------------------------------------ connection test

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task ConnectionTest_SucceedsWithTheRightPassword_AndReportsAWrongOne(string type, string transport)
        {
            await PrepareAsync(transport);

            async Task AssertTest(JsonObject connection, bool expectOk, string what)
            {
                using var response = await Send(HttpMethod.Post, "/api/v1/connections/test", connection);
                var body = await Ok(response);
                _output.WriteLine($"{what}: {body.ToJsonString()}");
                Assert.True(body.GetValue<bool>("ok") == expectOk, $"{what}: expected ok={expectOk}, got {body.ToJsonString()}");
                if (!expectOk) Assert.False(string.IsNullOrWhiteSpace(body["error"]?.GetValue<string>()), $"{what}: no error message");
            }

            await AssertTest(ConnectionBody(type, transport), true, "right credentials");
            await AssertTest(ConnectionBody(type, transport, password: "not-the-password"), false, "wrong database password");

            // Regression: an open tunnel was reused for any request to the same database host and
            // port, whatever its SSH credentials, so a wrong SSH password (or a key the user may not
            // sign in with) passed the test while the right one's tunnel was still up.
            if (transport == SshPassword)
                await AssertTest(ConnectionBody(type, transport, sshPassword: "not-the-password"), false, "wrong SSH password");
            if (transport == SshKey)
                await AssertTest(ConnectionBody(type, transport, sshUsername: "tunnelpw"), false, "key not authorised for the SSH user");

            int id = await CreateConnectionAsync(type, transport);
            using var status = await _client.GetAsync($"/api/v1/connections/{id}/status");
            Assert.Equal("ok", (await Ok(status)).GetValue<string>("status"));
        }

        // ------------------------------------------------------------------ SSH host key

        /// <summary>
        /// Trust on first use: the first tunnel records the bastion's host key; a connection that
        /// trusts another key (as after the bastion's image is rebuilt with a new one) is refused
        /// with a message naming both; resetting the trusted key lets it connect and re-pin.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(SshDatabases))]
        public async Task SshTunnel_TrustsTheHostKeyOnFirstUse_AndRefusesAChangedOne(string type, string transport)
        {
            if (type == null) return; // no SSH target selected
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);

            async Task<string> Fingerprint()
            {
                using var detail = await _client.GetAsync($"/api/v1/connections/{id}");
                return (await Ok(detail))["sshHostKeyFingerprint"]?.GetValue<string>();
            }
            async Task<string> Status()
            {
                using var status = await _client.GetAsync($"/api/v1/connections/{id}/status");
                return (await Ok(status)).GetValue<string>("status");
            }

            Assert.Null(await Fingerprint());
            Assert.Equal("ok", await Status());
            string pinned = await Fingerprint();
            _output.WriteLine($"pinned {pinned}");
            Assert.StartsWith("SHA256:", pinned);
            Assert.Equal("ok", await Status());
            Assert.Equal(pinned, await Fingerprint());

            // Testing it as a new connection reports the same key for the user to confirm.
            using (var fresh = await Send(HttpMethod.Post, "/api/v1/connections/test", ConnectionBody(type, transport)))
            {
                var result = await Ok(fresh);
                Assert.True(result.GetValue<bool>("ok"));
                Assert.Equal(pinned, result["sshHostKeyFingerprint"]?.GetValue<string>());
                Assert.Equal("new", result["sshHostKeyStatus"]?.GetValue<string>());
            }

            // The server "changes" its key: the connection now trusts a different one.
            const string other = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
            _factory.WithDb(db => db.DatabaseConnections.Single(c => c.DatabaseConnectionID == id).SshHostKeyFingerprint = other);
            Assert.Equal("error", await Status());
            Assert.Equal(other, await Fingerprint());

            var testBody = ConnectionBody(type, transport);
            testBody["connectionId"] = id;
            using (var test = await Send(HttpMethod.Post, "/api/v1/connections/test", testBody))
            {
                var result = await Ok(test);
                _output.WriteLine(result.ToJsonString());
                Assert.False(result.GetValue<bool>("ok"));
                string error = result["error"]!.GetValue<string>();
                Assert.Contains("host key has changed", error);
                Assert.Contains(pinned, error);
                Assert.Contains(other, error);
                // The refused key is reported, so the user can trust it instead.
                Assert.Equal(pinned, result["sshHostKeyFingerprint"]?.GetValue<string>());
                Assert.Equal("changed", result["sshHostKeyStatus"]?.GetValue<string>());
            }

            using (var reset = await Send(HttpMethod.Delete, $"/api/v1/connections/{id}/ssh-host-key", null))
                Assert.Null((await Ok(reset))["sshHostKeyFingerprint"]);
            Assert.Equal("ok", await Status());
            Assert.Equal(pinned, await Fingerprint());
        }

        // ------------------------------------------------------------------ introspection

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Tables_ListTheSampleSchema_WithPrimaryAndForeignKeys(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            _output.WriteLine(tables.ToJsonString());

            // A Snowflake database has other schemas too (the seed's SALES_EXTRA), listed as SCHEMA.TABLE.
            var own = tables.Where(t => type != Snowflake || !t.GetValue<string>("displayName").Contains('.')).ToList();
            var expectedTables = Named(type, "customers", "order_items", "orders", "products");
            Assert.Equal(expectedTables, own.Select(t => t.GetValue<string>("name")).ToArray());
            Assert.Equal(expectedTables, own.Select(t => t.GetValue<string>("displayName")).ToArray());

            var expectedColumns = new Dictionary<string, string[]>
            {
                ["customers"] = new[] { "customer_id", "name", "city", "country", "signed_up_on" },
                ["products"] = new[] { "product_id", "name", "category", "unit_price" },
                ["orders"] = new[] { "order_id", "customer_id", "order_date", "status", "total_amount" },
                ["order_items"] = new[] { "order_item_id", "order_id", "product_id", "quantity" },
            };
            var primaryKeys = new Dictionary<string, string>
            {
                ["customers"] = "customer_id", ["products"] = "product_id", ["orders"] = "order_id", ["order_items"] = "order_item_id"
            };
            var foreignKeys = new Dictionary<(string, string), (string, string)>
            {
                [("orders", "customer_id")] = ("customers", "customer_id"),
                [("order_items", "order_id")] = ("orders", "order_id"),
                [("order_items", "product_id")] = ("products", "product_id"),
            };

            foreach (var (table, columns) in expectedColumns)
            {
                var actual = Table(tables, table).GetValue<JsonArray>("columns").Cast<JsonObject>().ToList();
                Assert.Equal(Named(type, columns).OrderBy(c => c, StringComparer.Ordinal), actual.Select(c => c.GetValue<string>("name")).OrderBy(c => c, StringComparer.Ordinal));
                foreach (var column in actual)
                {
                    string name = column.GetValue<string>("name");
                    Assert.False(string.IsNullOrEmpty(column["dataType"]?.GetValue<string>()), $"{table}.{name} has no data type");
                    Assert.True(column.GetValue<bool>("isPrimaryKey") == (Named(type, primaryKeys[table]) == name), $"{table}.{name} isPrimaryKey");

                    string refTable = column["referencesTable"]?.GetValue<string>();
                    string refColumn = column["referencesColumn"]?.GetValue<string>();
                    if (foreignKeys.TryGetValue((table, name.ToLowerInvariant()), out var parent))
                    {
                        Assert.Equal((Named(type, parent.Item1), Named(type, parent.Item2)), (refTable, refColumn));
                    }
                    else
                    {
                        Assert.True(refTable == null && refColumn == null, $"{table}.{name} unexpectedly references {refTable}.{refColumn}");
                    }
                }
            }

            var amountType = ((JsonObject)Table(tables, "orders").GetValue<JsonArray>("columns")
                .Single(c => c.GetValue<string>("name") == Named(type, "total_amount"))).GetValue<string>("dataType");
            Assert.Contains(amountType, type == Snowflake ? new[] { "NUMBER" } : new[] { "numeric", "decimal" });
        }

        /// <summary>
        /// Every selected target. MySQL has no schemas inside a database, the SSH transports add
        /// nothing to this introspection case, and Snowflake's (read-only) user has a second schema
        /// from the seed instead (RealDatabaseMatrixApiTests.Snowflake.cs), so those rows are no-ops in the schema test; keeping
        /// them means the theory always has data (xUnit fails a theory with none, e.g. when only
        /// mysql is selected).
        /// </summary>
        public static IEnumerable<object[]> SchemaDatabases() => Databases();

        /// <summary>Runs SQL on a live database directly (test setup, not through QueryTree).</summary>
        private void Execute(string type, params string[] statements)
        {
            var body = ConnectionBody(type);
            var dbType = type == "sqlserver" ? QueryTree.Enums.DatabaseType.SQLServer : QueryTree.Enums.DatabaseType.PostgreSQL;
            using var conn = new QueryTree.Managers.DbConnectionFactory().Create(dbType,
                body.GetValue<string>("server"), body.GetValue<int>("port"), body.GetValue<string>("username"),
                body.GetValue<string>("password"), body.GetValue<string>("databaseName"));
            conn.Open();
            foreach (var sql in statements)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Regression: a table in another schema whose primary key constraint has the same name
        /// as one in the default schema (PostgreSQL names both "customers_pkey") made the
        /// introspection query return the key columns twice, and GET /tables failed with 502.
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(SchemaDatabases))]
        public async Task Tables_WithAConstraintNameReusedInAnotherSchema_LoadAndQuery(string type, string transport)
        {
            if (type is "mysql" or Snowflake || transport != Direct) return; // no schemas within a database; see SchemaDatabases
            await SignInAsync();
            const string schema = "qt_matrix";
            string main = type == "sqlserver" ? "dbo" : "public";
            string Drop() => type == "sqlserver"
                ? $"IF OBJECT_ID('{schema}.customers') IS NOT NULL DROP TABLE {schema}.customers; IF SCHEMA_ID('{schema}') IS NOT NULL DROP SCHEMA {schema};"
                : $"DROP SCHEMA IF EXISTS {schema} CASCADE";

            Execute(type, Drop());
            try
            {
                Execute(type,
                    type == "sqlserver" ? $"EXEC('CREATE SCHEMA {schema}')" : $"CREATE SCHEMA {schema}",
                    // SQL Server's seed PK has a generated name: give the other schema's table the
                    // same name, as PostgreSQL does by default.
                    type == "sqlserver"
                        ? $"DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('dbo.customers') AND type = 'PK'); " +
                          $"EXEC('CREATE TABLE {schema}.customers (id INT CONSTRAINT [' + @pk + '] PRIMARY KEY, label NVARCHAR(20), owner_id INT CONSTRAINT fk_qt_owner REFERENCES dbo.customers (customer_id))')"
                        : $"CREATE TABLE {schema}.customers (id INT PRIMARY KEY, label TEXT, owner_id INT CONSTRAINT fk_qt_owner REFERENCES public.customers (customer_id))",
                    $"INSERT INTO {schema}.customers (id, label, owner_id) VALUES (1, 'one', 2), (2, 'two', 3)");

                int id = await CreateConnectionAsync(type, transport);
                var tables = await TablesAsync(id);
                _output.WriteLine(tables.ToJsonString());

                Assert.Equal(new[] { "customers", "order_items", "orders", "products", "qt_matrix.customers" },
                    tables.Select(t => t.GetValue<string>("displayName")).ToArray());

                var mainCustomers = tables.Cast<JsonObject>().Single(t => t.GetValue<string>("displayName") == "customers");
                var mainColumns = mainCustomers.GetValue<JsonArray>("columns").Cast<JsonObject>().ToList();
                Assert.Equal(5, mainColumns.Count);
                Assert.Equal(new[] { "customer_id" }, mainColumns.Where(c => c.GetValue<bool>("isPrimaryKey")).Select(c => c.GetValue<string>("name")));

                var other = tables.Cast<JsonObject>().Single(t => t.GetValue<string>("displayName") == "qt_matrix.customers");
                var otherColumns = other.GetValue<JsonArray>("columns").Cast<JsonObject>().ToList();
                Assert.Equal(new[] { "id", "label", "owner_id" }, otherColumns.Select(c => c.GetValue<string>("name")).OrderBy(n => n, StringComparer.Ordinal));
                Assert.Equal(new[] { "id" }, otherColumns.Where(c => c.GetValue<bool>("isPrimaryKey")).Select(c => c.GetValue<string>("name")));
                var owner = otherColumns.Single(c => c.GetValue<string>("name") == "owner_id");
                Assert.Equal(("customers", "customer_id"), (owner["referencesTable"]?.GetValue<string>(), owner["referencesColumn"]?.GetValue<string>()));

                // the other schema's table can be reported on, joined to the default schema's
                var nodes = Nodes(
                    new JsonObject { ["Id"] = "qt", ["Type"] = "Data Table", ["Table"] = "qt_matrix.customers" },
                    new JsonObject { ["Id"] = "cus", ["Type"] = "Data Table", ["Table"] = "customers" },
                    new JsonObject
                    {
                        ["Id"] = "jn", ["Type"] = "Join", ["Inputs"] = new JsonArray("qt", "cus"),
                        ["JoinType"] = "Inner", ["Table1Column"] = "owner_id", ["Table2Column"] = "customer_id"
                    });
                var results = await PreviewAsync(id, nodes, "jn");
                var joined = otherColumns.Select(c => c.GetValue<string>("name")).Concat(mainColumns.Select(c => c.GetValue<string>("name"))).ToList();
                var pairs = results.GetValue<JsonArray>("rows")
                    .Select(r => (Label: r[Index(joined, "label")].GetValue<string>(), City: r[otherColumns.Count + Index(mainColumns.Select(c => c.GetValue<string>("name")).ToList(), "city")].GetValue<string>()))
                    .OrderBy(p => p.Label, StringComparer.Ordinal)
                    .ToArray();
                Assert.Equal(new[] { ("one", "Seattle"), ("two", "Hamburg") }, pairs);
            }
            finally
            {
                Execute(type, Drop());
            }
        }

        /// <summary>
        /// Declared keys are matched to the right tables: PostgreSQL lets two tables of a schema
        /// use the same constraint name, and gives a key to a partitioned table one more
        /// constraint per partition. (The column names give no hint, so nothing is guessed.)
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(SchemaDatabases))]
        public async Task Tables_ForeignKeys_ResolveToTheDeclaredTable(string type, string transport)
        {
            if (type is "mysql" or Snowflake || transport != Direct) return; // needs a scratch schema; see SchemaDatabases
            await SignInAsync();
            const string schema = "qt_keys";
            bool postgres = type == "postgresql";
            string Drop() => postgres
                ? $"DROP SCHEMA IF EXISTS {schema} CASCADE"
                : string.Concat(new[] { "child_a", "child_b", "pair_child", "parent_a", "parent_b", "pair_parent" }.Select(t => $"DROP TABLE IF EXISTS {schema}.{t}; "))
                  + $"DROP SCHEMA IF EXISTS {schema}";
            string Name(string postgresName, string otherName) => postgres ? postgresName : otherName;

            Execute(type, Drop());
            try
            {
                Execute(type,
                    $"CREATE SCHEMA {schema}",
                    $"CREATE TABLE {schema}.parent_a (id INT PRIMARY KEY)",
                    $"CREATE TABLE {schema}.parent_b (id INT PRIMARY KEY)",
                    $"CREATE TABLE {schema}.child_a (link INT CONSTRAINT {Name("fk_same", "fk_a")} REFERENCES {schema}.parent_a (id))",
                    $"CREATE TABLE {schema}.child_b (link INT CONSTRAINT {Name("fk_same", "fk_b")} REFERENCES {schema}.parent_b (id))",
                    // the child lists the key's columns in another order than the parent
                    $"CREATE TABLE {schema}.pair_parent (k1 INT NOT NULL, k2 INT NOT NULL, PRIMARY KEY (k1, k2))",
                    $"CREATE TABLE {schema}.pair_child (c1 INT, c2 INT, FOREIGN KEY (c2, c1) REFERENCES {schema}.pair_parent (k1, k2))");
                if (postgres)
                {
                    Execute(type,
                        $"CREATE TABLE {schema}.parts (id INT PRIMARY KEY) PARTITION BY RANGE (id)",
                        $"CREATE TABLE {schema}.parts_1 PARTITION OF {schema}.parts FOR VALUES FROM (0) TO (10)",
                        $"CREATE TABLE {schema}.parts_child (link INT REFERENCES {schema}.parts (id))",
                        $"CREATE TABLE {schema}.parts_2 PARTITION OF {schema}.parts FOR VALUES FROM (10) TO (20)");
                }

                var tables = await TablesAsync(await CreateConnectionAsync(type, transport));

                string Reference(string table, string column)
                {
                    var c = tables.Cast<JsonObject>().Single(t => t.GetValue<string>("displayName") == $"{schema}.{table}")
                        .GetValue<JsonArray>("columns").Cast<JsonObject>().Single(x => x.GetValue<string>("name") == column);
                    return $"{c["referencesTable"]}.{c["referencesColumn"]}";
                }
                Assert.Equal($"{schema}.parent_a.id", Reference("child_a", "link"));
                Assert.Equal($"{schema}.parent_b.id", Reference("child_b", "link"));
                Assert.Equal($"{schema}.pair_parent.k1", Reference("pair_child", "c2"));
                Assert.Equal($"{schema}.pair_parent.k2", Reference("pair_child", "c1"));
                if (postgres) Assert.Equal($"{schema}.parts.id", Reference("parts_child", "link"));
            }
            finally
            {
                Execute(type, Drop());
            }
        }

        /// <summary>
        /// A reporting user that may only SELECT still gets the declared keys (PostgreSQL's
        /// INFORMATION_SCHEMA hides them from it).
        /// </summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(SchemaDatabases))]
        public async Task Tables_ForAReadOnlyUser_IncludeForeignKeys(string type, string transport)
        {
            if (type != "postgresql" || transport != Direct) return;
            await SignInAsync();
            const string role = "qt_readonly";
            string drop = $"DO $$ BEGIN IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{role}') THEN DROP OWNED BY {role}; DROP ROLE {role}; END IF; END $$";

            Execute(type, drop);
            try
            {
                Execute(type, $"CREATE ROLE {role} LOGIN PASSWORD '{role}'", $"GRANT SELECT ON orders, customers TO {role}");
                var body = ConnectionBody(type, transport, password: role);
                body["username"] = role;
                using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
                var tables = await TablesAsync((await Ok(create, HttpStatusCode.Created)).GetValue<int>("id"));

                Assert.Equal(new[] { "customers", "orders" }, tables.Select(t => t.GetValue<string>("displayName")));
                var column = Table(tables, "orders").GetValue<JsonArray>("columns").Cast<JsonObject>().Single(c => c.GetValue<string>("name") == "customer_id");
                Assert.Equal("customers", column["referencesTable"]?.GetValue<string>());
            }
            finally
            {
                Execute(type, drop);
            }
        }

        /// <summary>The cached schema isn't served once the connection points at another database.</summary>
        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Tables_AfterTheConnectionMovesToAnotherDatabase_AreReadAgain(string type, string transport)
        {
            if (type == Snowflake || transport != Direct) return;
            await SignInAsync();
            int id = await CreateConnectionAsync(type, transport);
            Assert.Contains(await TablesAsync(id), t => t.GetValue<string>("name") == "orders");

            var body = ConnectionBody(type, transport);
            // a database every server has, without the seed's tables
            body["databaseName"] = type switch { "sqlserver" => "master", "postgresql" => "postgres", _ => "information_schema" };
            using var update = await Send(HttpMethod.Put, $"/api/v1/connections/{id}", body);
            await Ok(update);

            Assert.DoesNotContain(await TablesAsync(id), t => t.GetValue<string>("name") == "orders");
        }

        // ------------------------------------------------------------------ reports

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task SavedReport_JoinFilterSummarise_ReturnsTheExpectedRows(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);

            // Shipped orders per customer country: number of orders and their total value.
            var nodes = JoinFilterSummarise(tables,
                new JsonObject { ["FilterColumnIndex"] = "@status", ["Operator"] = "EqualTo", ["FilterValue1"] = "Shipped" },
                new JsonObject
                {
                    ["GroupByColumnIndexes"] = new JsonArray("@country"), ["GroupByFunctions"] = new JsonArray("1"),
                    ["AggFunctions"] = new JsonArray("1", "2"), ["AggColumnIndexes"] = new JsonArray("@order_id", "@total_amount")
                });

            var definition = new JsonObject { ["Nodes"] = nodes, ["SelectedNodeId"] = "sum" }.ToJsonString();
            using var save = await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = id, ["name"] = "Shipped by country", ["queryDefinition"] = definition });
            int queryId = (await Ok(save, HttpStatusCode.Created)).GetValue<int>("id");

            using var response = await _client.GetAsync($"/api/v1/queries/{queryId}/results?start=0&length=100");
            var results = await Ok(response);
            _output.WriteLine(results.ToJsonString());

            AssertHeaders(type, results, "country", "Count", "Total total_amount");

            var expected = Orders.Where(o => o.Status == "Shipped")
                .GroupBy(o => CustomerCountries[o.CustomerId - 1])
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => (Country: g.Key, Count: g.Count(), Total: g.Sum(o => o.Amount)))
                .ToList();
            var actual = results.GetValue<JsonArray>("rows")
                .Select(r => (Country: r[0].GetValue<string>(), Count: (int)Dec(r[1]), Total: Dec(r[2])))
                .OrderBy(r => r.Country, StringComparer.Ordinal)
                .ToList();

            Assert.Equal(expected.Count, results.GetValue<int>("rowCount"));
            Assert.Equal(expected, actual);
        }

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_NumericFilter_MonthlySummary_WithAverageAndMedian(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);

            // US orders over 250 by month: count, average and median order value.
            var nodes = JoinFilterSummarise(tables,
                new JsonObject { ["FilterColumnIndex"] = "@total_amount", ["Operator"] = "GreaterThan", ["FilterValue1"] = "250" },
                new JsonObject
                {
                    ["GroupByColumnIndexes"] = new JsonArray("@order_date"), ["GroupByFunctions"] = new JsonArray("2"),
                    ["AggFunctions"] = new JsonArray("1", "5", "6"), ["AggColumnIndexes"] = new JsonArray("@order_id", "@total_amount", "@total_amount")
                });
            // a second filter on the joined customer column, between the first filter and the summary
            var joined = ColumnNames(tables, "orders").Concat(ColumnNames(tables, "customers")).ToList();
            nodes.Insert(4, new JsonObject
            {
                ["Id"] = "flt2", ["Type"] = "Filter", ["Inputs"] = new JsonArray("flt"),
                ["FilterColumnIndex"] = Index(joined, "country"), ["Operator"] = "EqualTo", ["FilterValue1"] = "USA"
            });
            ((JsonObject)nodes[5])["Inputs"] = new JsonArray("flt2");

            var results = await PreviewAsync(id, nodes, "sum");
            _output.WriteLine(results.ToJsonString());

            AssertHeaders(type, results, "order_date Month", "Count", "Average total_amount", "Median total_amount");

            static decimal Median(IEnumerable<decimal> values)
            {
                var sorted = values.OrderBy(v => v).ToArray();
                int mid = sorted.Length / 2;
                return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
            }

            var expected = Orders.Where(o => o.Amount > 250 && CustomerCountries[o.CustomerId - 1] == "USA")
                .GroupBy(o => o.Date.Month) // the month number (docs/reports.md); the seed is all 2025
                .OrderBy(g => g.Key)
                .Select(g => (Month: g.Key, Count: g.Count(), Average: g.Average(o => o.Amount), Median: Median(g.Select(o => o.Amount))))
                .ToList();

            var rows = results.GetValue<JsonArray>("rows").Select(r => (JsonArray)r)
                .Select(r => (Month: (int)Dec(r[0]), Count: (int)Dec(r[1]), Average: Dec(r[2]), Median: Dec(r[3])))
                .OrderBy(r => r.Month)
                .ToList();

            Assert.Equal(expected.Select(e => (e.Month, e.Count)), rows.Select(r => (r.Month, r.Count)));
            for (int i = 0; i < expected.Count; i++)
            {
                // averages differ in scale per database (and SQL Server truncates to the column's
                // scale + a few digits), so compare to the cent
                Assert.True(Math.Abs(expected[i].Average - rows[i].Average) < 0.01m, $"month {expected[i].Month} average: expected {expected[i].Average}, got {rows[i].Average}");
                Assert.True(Math.Abs(expected[i].Median - rows[i].Median) < 0.01m, $"month {expected[i].Month} median: expected {expected[i].Median}, got {rows[i].Median}");
            }
        }

        [LiveDatabaseTheory]
        [MemberData(nameof(Databases))]
        public async Task Preview_AverageOfIntegerColumn_KeepsTheFraction(string type, string transport)
        {
            await PrepareAsync(transport);
            int id = await CreateConnectionAsync(type, transport);
            var tables = await TablesAsync(id);
            var items = ColumnNames(tables, "order_items");

            // seed: order_items.quantity = ((order_id + k) % 4) + 1 for k in {0, 1}, orders 1..240:
            // an INT column whose average is 2.5 (SQL Server's AVG of an int would give 2)
            var plain = Nodes(
                DataTable(tables, "oi", "order_items"),
                new JsonObject
                {
                    ["Id"] = "avg", ["Type"] = "Summarize", ["Inputs"] = new JsonArray("oi"),
                    ["GroupByColumnIndexes"] = new JsonArray(), ["GroupByFunctions"] = new JsonArray(),
                    ["AggFunctions"] = new JsonArray("5"), ["AggColumnIndexes"] = new JsonArray(Index(items, "quantity"))
                });
            var results = await PreviewAsync(id, plain, "avg");
            _output.WriteLine(results.ToJsonString());
            var cell = (JsonArray)results.GetValue<JsonArray>("rows")[0];
            Assert.True(Math.Abs(Dec(cell[0]) - 2.5m) < 0.001m, $"average quantity: expected 2.5, got {cell[0]}");

            // Average of a Summarize output (a Count, then a Sum of an int): orders 1..7 give 14 rows
            // over 8 products, so the average count is 1.75
            foreach (var (agg, aggColumn) in new[] { ("1", "order_id"), ("2", "quantity") })
            {
                var chained = Nodes(
                    DataTable(tables, "oi", "order_items"),
                    new JsonObject
                    {
                        ["Id"] = "few", ["Type"] = "Filter", ["Inputs"] = new JsonArray("oi"),
                        ["FilterColumnIndex"] = Index(items, "order_id"), ["Operator"] = "LessThanOrEqualTo", ["FilterValue1"] = "7"
                    },
                    new JsonObject
                    {
                        ["Id"] = "per", ["Type"] = "Summarize", ["Inputs"] = new JsonArray("few"),
                        ["GroupByColumnIndexes"] = new JsonArray(Index(items, "product_id")), ["GroupByFunctions"] = new JsonArray("1"),
                        ["AggFunctions"] = new JsonArray(agg), ["AggColumnIndexes"] = new JsonArray(Index(items, aggColumn))
                    },
                    new JsonObject
                    {
                        ["Id"] = "avg", ["Type"] = "Summarize", ["Inputs"] = new JsonArray("per"),
                        ["GroupByColumnIndexes"] = new JsonArray(), ["GroupByFunctions"] = new JsonArray(),
                        ["AggFunctions"] = new JsonArray("5"), ["AggColumnIndexes"] = new JsonArray(1)
                    });

                var rows = Enumerable.Range(1, 7).SelectMany(o => new[] { 0, 1 }.Select(k => (Product: ((o + k) % 8) + 1, Quantity: ((o + k) % 4) + 1))).ToList();
                var perProduct = rows.GroupBy(r => r.Product).Select(g => agg == "1" ? (decimal)g.Count() : g.Sum(r => r.Quantity)).ToList();
                var expected = perProduct.Average();

                var chainedResults = await PreviewAsync(id, chained, "avg");
                _output.WriteLine(chainedResults.ToJsonString());
                var row = (JsonArray)chainedResults.GetValue<JsonArray>("rows")[0];
                Assert.True(Math.Abs(Dec(row[0]) - expected) < 0.001m, $"average of per-product {(agg == "1" ? "count" : "sum")}: expected {expected}, got {row[0]}");
            }
        }
    }

    /// <summary>
    /// A theory that only runs when <c>QUERYTREE_LIVE_DB_TESTS</c> is set: <c>1</c>, <c>true</c> or
    /// <c>all</c> for every target, or a comma list to run only some
    /// (<see cref="RealDatabaseMatrixApiTests.Targets"/>).
    /// </summary>
    public sealed class LiveDatabaseTheoryAttribute : TheoryAttribute
    {
        public const string Variable = "QUERYTREE_LIVE_DB_TESTS";

        public LiveDatabaseTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            {
                Skip = $"Needs live databases: set {Variable}=1 (see docker/live-db-tests.sh and docs/dev.md).";
            }
            else if (!RealDatabaseMatrixApiTests.Targets().Any())
            {
                // e.g. only snowflake, without its account (LiveSnowflakeFactAttribute says what is missing), or
                // only sqlserver-legacy (LegacySqlServerUpgradeApiTests) is selected
                Skip = $"{Variable} selects no target of the real-database matrix.";
            }
        }
    }
}
