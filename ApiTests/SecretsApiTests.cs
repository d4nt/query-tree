using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Stored secrets (database passwords, SSH passwords, SSH private keys), the encrypted blobs
    /// that hold them, the key file, and account credentials (password hash, security stamp) never
    /// appear in an API response or in the log, and the key file is created owner-only.
    /// </summary>
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class SecretsApiTests
    {
        /// <summary>JSON property names that would mean a credential is being serialised.</summary>
        private static readonly HashSet<string> ForbiddenProperties = new(StringComparer.OrdinalIgnoreCase)
        {
            "password", "sshPassword", "passwordHash", "securityStamp", "concurrencyStamp",
            "secret", "secretData", "sshKey", "privateKey", "keyData", "privateKeyPassphrase", "passphrase",
        };

        // ------------------------------------------------------------------ every endpoint

        /// <summary>
        /// Every /api/v1 endpoint in the authorisation matrix, called by the personas who can see
        /// the most (a member of the owning organisation and a database admin) against a database
        /// whose password, SSH password and SSH key are stored: no response carries any of them.
        /// New routes are covered as soon as they get their matrix row.
        /// </summary>
        [Fact]
        public async Task NoEndpoint_ReturnsAStoredSecret()
        {
            using var harness = await SecurityHarness.CreateAsync();
            var failures = new List<string>();

            foreach (var row in AuthorisationMatrixApiTests.Matrix)
            {
                foreach (var persona in new[] { Persona.Member, Persona.Admin })
                {
                    var world = await harness.NewWorldAsync();
                    var forbidden = SeedSecrets(harness, world);

                    using var response = await harness.SendAsync(persona, row.Method, row.Path(world), row.Body(world));
                    string where = $"{row.Key} as {persona} ({(int)response.StatusCode})";
                    failures.AddRange(await Leaks(response, forbidden, where));
                }
            }

            Assert.True(failures.Count == 0, "Secrets in API responses:\n" + string.Join("\n", failures));
        }

        /// <summary>
        /// Gives the world's database a stored password and an SSH tunnel with a stored password
        /// and an uploaded key (and, as if it had been a Snowflake key pair connection, a stored
        /// private key and passphrase), and returns every string that must never be sent back.
        /// </summary>
        private static Dictionary<string, string> SeedSecrets(SecurityHarness harness, SecurityWorld world)
        {
            var factory = harness.Factory;
            var member = harness.User(Persona.Member);
            string dbPassword = $"db-pw-{Guid.NewGuid():N}";
            string sshPassword = $"ssh-pw-{Guid.NewGuid():N}";
            string pem = NewPrivateKeyPem();
            string keyBase64 = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(pem));
            string snowflakeKey = NewEncryptedPkcs8Pem(SnowflakePassphrase);

            int keyId = factory.WithDb(db =>
            {
                var key = new SshKeyFile { Filename = "id_rsa", ContentType = "application/octet-stream", CreatedOn = DateTime.UtcNow, CreatedBy = db.ApplicationUsers.Find(member.Id) };
                db.SshKeyFiles.Add(key);
                db.SaveChanges();

                var connection = db.DatabaseConnections.Find(world.ConnectionId);
                connection.UseSsh = true;
                connection.UseSshKey = true;
                connection.SshServer = "bastion.invalid";
                connection.SshPort = 22;
                connection.SshUsername = "tunnel";
                connection.SshKeyFileID = key.Id;
                return key.Id;
            });

            using (var scope = factory.Services.CreateScope())
            {
                var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
                passwords.SetSecret(SecretKeys.DatabasePassword(world.ConnectionId), dbPassword);
                passwords.SetSecret(SecretKeys.SshPassword(world.ConnectionId), sshPassword);
                passwords.SetSecret(SecretKeys.SshKeyFile(keyId), keyBase64);
                passwords.SetSecret(SecretKeys.SnowflakePrivateKey(world.ConnectionId), snowflakeKey);
                passwords.SetSecret(SecretKeys.SnowflakePrivateKeyPassphrase(world.ConnectionId), SnowflakePassphrase);
            }

            var forbidden = new Dictionary<string, string>
            {
                ["database password"] = dbPassword,
                ["SSH password"] = sshPassword,
                ["SSH key (Base64)"] = keyBase64,
                ["SSH key (PEM body)"] = PemBodyLine(pem),
                ["Snowflake private key (PEM body)"] = PemBodyLine(snowflakeKey),
                ["Snowflake key passphrase"] = SnowflakePassphrase,
                ["key file"] = Convert.ToBase64String(System.IO.File.ReadAllBytes(System.IO.Path.Combine(factory.WorkDir, "test.key"))),
            };
            AddStoredCredentials(factory, forbidden, member.Id, harness.User(Persona.Admin).Id);
            return forbidden;
        }

        // ------------------------------------------------------------------ connection flows

        /// <summary>
        /// The flows that take secrets in (key upload, create, update, test) and the reads after
        /// them return none of the values sent, and none of them reach the log, at Debug level.
        /// </summary>
        [Fact]
        public async Task ConnectionFlows_NeverEchoSecrets_InResponsesOrLogs()
        {
            var logs = new CapturingLoggerProvider();
            using var factory = new QueryTreeFactory(b => b.ConfigureLogging(l => l.AddProvider(logs)));
            using var client = factory.CreateDefaultClient();
            var user = await TestingAuth.CreateUserAsync(factory, "secrets@example.com");
            string token = await TestingAuth.LoginAsync(client, factory, user);

            string pem = NewPrivateKeyPem();
            string snowflakeKey = NewEncryptedPkcs8Pem(SnowflakePassphrase);
            string newSnowflakeKey = NewEncryptedPkcs8Pem("second-" + SnowflakePassphrase);
            string testedSnowflakeKey = NewEncryptedPkcs8Pem("tested-" + SnowflakePassphrase);
            var forbidden = new Dictionary<string, string>
            {
                ["Snowflake private key (PEM body)"] = PemBodyLine(snowflakeKey),
                ["new Snowflake private key (PEM body)"] = PemBodyLine(newSnowflakeKey),
                ["tested Snowflake private key (PEM body)"] = PemBodyLine(testedSnowflakeKey),
                ["Snowflake key passphrase"] = SnowflakePassphrase,
                ["new Snowflake key passphrase"] = "second-" + SnowflakePassphrase,
                ["tested Snowflake key passphrase"] = "tested-" + SnowflakePassphrase,
                ["database password"] = $"db-pw-{Guid.NewGuid():N}",
                ["SSH password"] = $"ssh-pw-{Guid.NewGuid():N}",
                ["new database password"] = $"db-pw2-{Guid.NewGuid():N}",
                ["tested database password"] = $"db-pw3-{Guid.NewGuid():N}",
                ["SSH key (Base64)"] = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(pem)),
                ["SSH key (PEM body)"] = PemBodyLine(pem),
                ["test user's password"] = TestingAuth.Password,
            };
            var responses = new List<(string Where, HttpResponseMessage Response)>();

            async Task<HttpResponseMessage> Send(HttpMethod method, string path, HttpContent content = null)
            {
                var request = new HttpRequestMessage(method, path) { Content = content };
                if (method != HttpMethod.Get) request.Headers.Add("X-XSRF-TOKEN", token);
                var response = await client.SendAsync(request);
                responses.Add(($"{method} {path} ({(int)response.StatusCode})", response));
                return response;
            }

            // Upload a real key.
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes(pem));
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "file", "id_rsa");
            var upload = await Send(HttpMethod.Post, "/api/v1/ssh-keys", form);
            Assert.Equal(System.Net.HttpStatusCode.Created, upload.StatusCode);
            int keyId = (await upload.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            object Body(string password, string sshPassword = null, int? sshKeyId = null, int? connectionId = null) => new
            {
                connectionId, name = "Secret DB", type = "mysql", server = "db.invalid", port = 3306, username = "reports",
                databaseName = "sales", password, useSsh = true, sshServer = "bastion.invalid", sshPort = 22,
                sshUsername = "tunnel", sshPassword, sshKeyId,
            };

            // SSH with a password ...
            var create = await Send(HttpMethod.Post, "/api/v1/connections", JsonContent.Create(Body(forbidden["database password"], forbidden["SSH password"])));
            Assert.Equal(System.Net.HttpStatusCode.Created, create.StatusCode);
            int byPassword = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
            // ... and with the uploaded key.
            var createWithKey = await Send(HttpMethod.Post, "/api/v1/connections", JsonContent.Create(Body(forbidden["database password"], sshKeyId: keyId)));
            Assert.Equal(System.Net.HttpStatusCode.Created, createWithKey.StatusCode);
            int byKey = (await createWithKey.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            Assert.Equal(System.Net.HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/v1/connections/{byKey}",
                JsonContent.Create(Body(forbidden["new database password"], sshKeyId: keyId)))).StatusCode);

            // Tests that use the stored secrets (they fail to connect: the error must not quote them),
            // and one with a password typed into the form.
            await Send(HttpMethod.Post, "/api/v1/connections/test", JsonContent.Create(Body(null, connectionId: byPassword)));
            await Send(HttpMethod.Post, "/api/v1/connections/test", JsonContent.Create(Body(null, sshKeyId: keyId, connectionId: byKey)));
            await Send(HttpMethod.Post, "/api/v1/connections/test", JsonContent.Create(Body(forbidden["tested database password"], forbidden["SSH password"])));

            // Snowflake with a key pair: create, replace the key, and test and check the status with
            // the stored key (given a wrong passphrase first, so the driver fails on it before any
            // network) and with one typed in.
            object SnowflakeBody(string privateKey, string passphrase, int? connectionId = null) => new
            {
                connectionId, name = "Secret Snowflake", type = "snowflake", account = "qt-secrets-test", warehouse = "WH",
                databaseName = "SALES", schema = "PUBLIC", username = "svc", useSsh = false,
                authMethod = "keypair", privateKey, privateKeyPassphrase = passphrase,
            };
            var createSnowflake = await Send(HttpMethod.Post, "/api/v1/connections", JsonContent.Create(SnowflakeBody(snowflakeKey, SnowflakePassphrase)));
            Assert.Equal(System.Net.HttpStatusCode.Created, createSnowflake.StatusCode);
            int byKeyPair = (await createSnowflake.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
            Assert.Equal(System.Net.HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/v1/connections/{byKeyPair}",
                JsonContent.Create(SnowflakeBody(newSnowflakeKey, "second-" + SnowflakePassphrase)))).StatusCode);
            // A rejected key (wrong passphrase) is refused without quoting either.
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/api/v1/connections/{byKeyPair}",
                JsonContent.Create(SnowflakeBody(snowflakeKey, "second-" + SnowflakePassphrase)))).StatusCode);
            using (var scope = factory.Services.CreateScope())
            {
                var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
                Assert.Equal(newSnowflakeKey, passwords.GetSecret(SecretKeys.SnowflakePrivateKey(byKeyPair)));
                Assert.Equal("second-" + SnowflakePassphrase, passwords.GetSecret(SecretKeys.SnowflakePrivateKeyPassphrase(byKeyPair)));
                passwords.SetSecret(SecretKeys.SnowflakePrivateKeyPassphrase(byKeyPair), "tested-" + SnowflakePassphrase);
            }
            var storedKeyTest = await Send(HttpMethod.Post, "/api/v1/connections/test", JsonContent.Create(SnowflakeBody(null, null, byKeyPair)));
            var storedKeyResult = await storedKeyTest.Content.ReadFromJsonAsync<JsonObject>();
            Assert.False(storedKeyResult.GetValue<bool>("ok"));
            // The driver got the stored key and passphrase (and couldn't open the key with it).
            Assert.Contains("private key", storedKeyResult.GetValue<string>("error"), StringComparison.OrdinalIgnoreCase);
            // A key typed in that the API refuses (it is checked before any connection is tried; a
            // valid one would reach out to Snowflake, which these tests never do).
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/v1/connections/test",
                JsonContent.Create(SnowflakeBody(testedSnowflakeKey, SnowflakePassphrase)))).StatusCode);
            await Send(HttpMethod.Get, $"/api/v1/connections/{byKeyPair}");
            await Send(HttpMethod.Get, $"/api/v1/connections/{byKeyPair}/status");

            await Send(HttpMethod.Get, "/api/v1/connections");
            await Send(HttpMethod.Get, $"/api/v1/connections/{byPassword}");
            await Send(HttpMethod.Get, $"/api/v1/connections/{byKey}");
            await Send(HttpMethod.Get, "/api/v1/ssh-keys");
            await Send(HttpMethod.Get, "/api/v1/session");
            await Send(HttpMethod.Get, "/api/v1/account");

            // The secrets really were stored (so the checks below are meaningful), encrypted.
            using (var scope = factory.Services.CreateScope())
            {
                var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
                Assert.Equal(forbidden["database password"], passwords.GetSecret(SecretKeys.DatabasePassword(byPassword)));
                Assert.Equal(forbidden["SSH password"], passwords.GetSecret(SecretKeys.SshPassword(byPassword)));
                Assert.Equal(forbidden["new database password"], passwords.GetSecret(SecretKeys.DatabasePassword(byKey)));
                Assert.Equal(forbidden["SSH key (Base64)"], passwords.GetSecret(SecretKeys.SshKeyFile(keyId)));
            }
            var blobs = factory.WithDb(db => db.Secrets.Select(s => s.SecretData).ToList());
            Assert.All(blobs, blob => Assert.DoesNotContain(forbidden.Values, plain => blob.Contains(plain)));

            forbidden["key file"] = Convert.ToBase64String(System.IO.File.ReadAllBytes(System.IO.Path.Combine(factory.WorkDir, "test.key")));
            AddStoredCredentials(factory, forbidden, user.Id);

            var failures = new List<string>();
            foreach (var (where, response) in responses)
            {
                failures.AddRange(await Leaks(response, forbidden, where));
                response.Dispose();
            }
            foreach (var entry in logs.Entries)
            {
                foreach (var (what, value) in forbidden)
                {
                    if (entry.Contains(value, StringComparison.Ordinal))
                        failures.Add($"log entry contains the {what}: {entry[..Math.Min(entry.Length, 300)]}");
                }
            }

            Assert.NotEmpty(logs.Entries); // the capture works (Debug logging is on in the tests)
            Assert.True(failures.Count == 0, "Secrets leaked:\n" + string.Join("\n", failures));
        }

        // ------------------------------------------------------------------ key file

        [Fact]
        public async Task KeyFile_IsCreatedReadableByItsOwnerOnly()
        {
            using var factory = new QueryTreeFactory();
            using var client = factory.CreateDefaultClient();
            var user = await TestingAuth.CreateUserAsync(factory, "keyfile@example.com");
            string token = await TestingAuth.LoginAsync(client, factory, user);

            string keyFile = System.IO.Path.Combine(factory.WorkDir, "test.key");
            Assert.False(System.IO.File.Exists(keyFile));

            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
            {
                Content = JsonContent.Create(new { name = "K", type = "postgresql", server = "db.invalid", port = 5432, username = "u", databaseName = "d", password = "p", useSsh = false })
            };
            request.Headers.Add("X-XSRF-TOKEN", token);
            using var response = await client.SendAsync(request);
            Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);

            Assert.True(System.IO.File.Exists(keyFile));
            Assert.Equal(32, new System.IO.FileInfo(keyFile).Length);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite, System.IO.File.GetUnixFileMode(keyFile));
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Adds the accounts' password hashes and security stamps, and every stored secret blob.</summary>
        private static void AddStoredCredentials(QueryTreeFactory factory, Dictionary<string, string> forbidden, params string[] userIds)
        {
            factory.WithDb(db =>
            {
                foreach (var id in userIds)
                {
                    var account = db.ApplicationUsers.Find(id);
                    forbidden[$"password hash of {account.Email}"] = account.PasswordHash;
                    forbidden[$"security stamp of {account.Email}"] = account.SecurityStamp;
                }
                foreach (var secret in db.Secrets.ToList())
                {
                    forbidden[$"encrypted secret {secret.SecretID}"] = secret.SecretData;
                }
                return 0;
            });
        }

        /// <summary>Problems with one response: a forbidden value in its body or headers, or a credential-shaped JSON property.</summary>
        private static async Task<List<string>> Leaks(HttpResponseMessage response, Dictionary<string, string> forbidden, string where)
        {
            var problems = new List<string>();
            string body = await response.Content.ReadAsStringAsync();
            // Set-Cookie carries the sign-in and anti-forgery cookies by design.
            string headers = string.Join("\n", response.Headers.Where(h => h.Key != "Set-Cookie")
                .Concat(response.Content.Headers).Select(h => h.Key + ": " + string.Join(",", h.Value)));

            foreach (var (what, value) in forbidden)
            {
                if (string.IsNullOrEmpty(value)) continue;
                if (body.Contains(value, StringComparison.Ordinal)) problems.Add($"{where}: the body contains the {what}");
                if (headers.Contains(value, StringComparison.Ordinal)) problems.Add($"{where}: a header contains the {what}");
            }

            // The OpenAPI document names the request properties (password, sshPassword, ...) by design:
            // it is checked for the secret values above, not for property names.
            bool isOpenApiDocument = response.RequestMessage?.RequestUri?.AbsolutePath == QueryTree.Api.ApiOpenApi.DocumentPath;
            if (response.Content.Headers.ContentType?.MediaType == "application/json" && body.Length > 0 && !isOpenApiDocument)
            {
                foreach (var name in PropertyNames(JsonNode.Parse(body)).Where(ForbiddenProperties.Contains).Distinct())
                    problems.Add($"{where}: the body has a \"{name}\" property");
            }
            return problems;
        }

        /// <summary>
        /// Every property name in <paramref name="node"/>, except the keys of an error envelope's
        /// <c>details</c>: those name the request fields at fault (e.g. <c>privateKeyPassphrase</c>),
        /// and their messages are still checked for secret values above.
        /// </summary>
        private static IEnumerable<string> PropertyNames(JsonNode node) => node switch
        {
            JsonObject obj => obj.SelectMany(p => new[] { p.Key }.Concat(
                p.Value == null || (p.Key == "details" && obj.ContainsKey("code") && obj.ContainsKey("message"))
                    ? Enumerable.Empty<string>()
                    : PropertyNames(p.Value))),
            JsonArray arr => arr.Where(e => e != null).SelectMany(PropertyNames),
            _ => Enumerable.Empty<string>(),
        };

        private const string SnowflakePassphrase = "sf-key-passphrase;=\"x'";

        private static string NewEncryptedPkcs8Pem(string passphrase)
        {
            using var rsa = RSA.Create(2048);
            return rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase,
                new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10_000)) + "\n";
        }

        private static string NewPrivateKeyPem()
        {
            using var rsa = RSA.Create(2048);
            return rsa.ExportRSAPrivateKeyPem();
        }

        /// <summary>A full line of the key's Base64 body (a fragment that would show up if the key were echoed as text).</summary>
        private static string PemBodyLine(string pem) => pem.Split('\n').Select(l => l.Trim()).First(l => l.Length == 64);

        /// <summary>Keeps every log message (and exception) written while the app runs.</summary>
        private sealed class CapturingLoggerProvider : ILoggerProvider
        {
            private readonly ConcurrentQueue<string> _entries = new();
            public IReadOnlyCollection<string> Entries => _entries;
            public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);
            public void Dispose() { }

            private sealed class Logger(string category, ConcurrentQueue<string> entries) : ILogger
            {
                public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;
                public bool IsEnabled(LogLevel logLevel) => true;
                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
                    => entries.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
            }
        }
    }
}
