using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QueryTree.Managers;
using Xunit;
using WebDatabaseType = QueryTree.Enums.DatabaseType;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Confirming the SSH host key during "Test connection" (task ssh-host-key-confirm-on-test,
    /// option 3 of decision ssh-host-key-trust): the test reports the key the SSH server
    /// presented, a confirmed fingerprint is saved with the connection and is then the only key
    /// accepted, and a changed key is still reported. No SSH server: <see cref="FakeSshDbManager"/>
    /// stands in for the tunnel and applies <see cref="SshHostKeyTrust.Decide"/> as SSHProxy does.
    /// </summary>
    public class SshHostKeyConfirmApiTests : IDisposable
    {
        private static readonly string KeyA = SshHostKeyTrust.Fingerprint(Encoding.ASCII.GetBytes("host key A"));
        private static readonly string KeyB = SshHostKeyTrust.Fingerprint(Encoding.ASCII.GetBytes("host key B"));

        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private readonly FakeSsh _ssh = new FakeSsh();
        private string _token;

        public SshHostKeyConfirmApiTests()
        {
            _factory = new QueryTreeFactory(b => b.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbManager>();
                services.AddTransient<DbManager>(sp => new FakeSshDbManager(
                    _ssh,
                    sp.GetRequiredService<IPasswordManager>(),
                    sp.GetRequiredService<IMemoryCache>(),
                    sp.GetRequiredService<IConfiguration>(),
                    sp.GetRequiredService<ILoggerFactory>()));
            }));
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task SignInAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "ssh-confirm@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        private static JsonObject SshBody(string sshServer = "bastion.example.com", string fingerprint = null)
        {
            var body = new JsonObject
            {
                ["name"] = "Tunnelled",
                ["type"] = "postgresql",
                ["server"] = "db.internal",
                ["port"] = 5432,
                ["username"] = "reportuser",
                ["databaseName"] = "sales",
                ["password"] = "s3cret",
                ["useSsh"] = true,
                ["sshServer"] = sshServer,
                ["sshPort"] = 22,
                ["sshUsername"] = "tunnel",
                ["sshPassword"] = "tunnel-pw",
            };
            if (fingerprint != null) body["sshHostKeyFingerprint"] = fingerprint;
            return body;
        }

        private async Task<JsonObject> SendAsync(HttpMethod method, string url, JsonNode body, HttpStatusCode expected)
        {
            var request = new HttpRequestMessage(method, url);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await _client.SendAsync(TestingAuth.WithToken(request, _token));
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"{method} {url}: expected {(int)expected}, got {(int)response.StatusCode}: {text}");
            return JsonNode.Parse(text) as JsonObject;
        }

        private Task<JsonObject> TestAsync(JsonObject body, int? connectionId = null)
        {
            if (connectionId != null) body["connectionId"] = connectionId;
            body.Remove("name");
            return SendAsync(HttpMethod.Post, "/api/v1/connections/test", body, HttpStatusCode.OK);
        }

        private string StoredFingerprint(int id) =>
            _factory.WithDb(db => db.DatabaseConnections.Single(c => c.DatabaseConnectionID == id).SshHostKeyFingerprint);

        private void Pin(int id, string fingerprint) =>
            _factory.WithDb(db => db.DatabaseConnections.Single(c => c.DatabaseConnectionID == id).SshHostKeyFingerprint = fingerprint);

        [Fact]
        public async Task Test_OfANewConnection_ReturnsThePresentedKey_AsNew_AndRecordsNothing()
        {
            await SignInAsync();
            _ssh.Presents = KeyA;

            var result = await TestAsync(SshBody());
            Assert.True(result.GetValue<bool>("ok"));
            Assert.Equal(KeyA, result.GetValue<string>("sshHostKeyFingerprint"));
            Assert.Equal("new", result.GetValue<string>("sshHostKeyStatus"));
            Assert.Null(_ssh.LastTrusted); // any key accepted (trust on first use)
            Assert.Equal(0, _factory.WithDb(db => db.DatabaseConnections.Count()));
        }

        [Fact]
        public async Task Test_ReportsTheKey_EvenWhenTheTestFailsAfterTheKeyExchange()
        {
            await SignInAsync();
            _ssh.Presents = KeyA;
            _ssh.FailAfterKeyExchange = "Access denied for user='tunnel'.";

            var result = await TestAsync(SshBody());
            Assert.False(result.GetValue<bool>("ok"));
            Assert.Equal("Access denied for user='tunnel'.", result.GetValue<string>("error"));
            Assert.Equal(KeyA, result.GetValue<string>("sshHostKeyFingerprint"));
            Assert.Equal("new", result.GetValue<string>("sshHostKeyStatus"));
        }

        [Fact]
        public async Task Test_WithoutAKeyExchange_OrWithoutSsh_ReportsNoKey()
        {
            await SignInAsync();

            _ssh.Presents = null; // e.g. the SSH server could not be reached
            var unreachable = await TestAsync(SshBody());
            Assert.Null(unreachable["sshHostKeyFingerprint"]);
            Assert.Null(unreachable["sshHostKeyStatus"]);

            _ssh.Presents = KeyA;
            var direct = SshBody(fingerprint: KeyA);
            direct["useSsh"] = false;
            var result = await TestAsync(direct);
            Assert.Null(result["sshHostKeyFingerprint"]);
            Assert.Null(result["sshHostKeyStatus"]);
            Assert.False(_ssh.UsedSsh);
        }

        [Fact]
        public async Task Test_WithAConfirmedKey_AcceptsOnlyThatKey()
        {
            await SignInAsync();
            _ssh.Presents = KeyA;

            var same = await TestAsync(SshBody(fingerprint: KeyA));
            Assert.Equal(KeyA, _ssh.LastTrusted);
            Assert.True(same.GetValue<bool>("ok"));
            Assert.Equal("trusted", same.GetValue<string>("sshHostKeyStatus"));

            var other = await TestAsync(SshBody(fingerprint: KeyB));
            Assert.False(other.GetValue<bool>("ok"));
            Assert.Contains("host key has changed", other.GetValue<string>("error"));
            Assert.Equal(KeyA, other.GetValue<string>("sshHostKeyFingerprint"));
            Assert.Equal("changed", other.GetValue<string>("sshHostKeyStatus"));
        }

        [Fact]
        public async Task Create_WithAConfirmedKey_SavesIt_AndTestsThenTrustOnlyIt()
        {
            await SignInAsync();
            var created = await SendAsync(HttpMethod.Post, "/api/v1/connections", SshBody(fingerprint: " " + KeyA + " "), HttpStatusCode.Created);
            int id = created.GetValue<int>("id");
            Assert.Equal(KeyA, created.GetValue<string>("sshHostKeyFingerprint"));
            Assert.Equal(KeyA, StoredFingerprint(id));

            // Testing the saved connection (no fingerprint sent) holds it to the saved key.
            _ssh.Presents = KeyA;
            var ok = await TestAsync(SshBody(), id);
            Assert.Equal(KeyA, _ssh.LastTrusted);
            Assert.True(ok.GetValue<bool>("ok"));
            Assert.Equal("trusted", ok.GetValue<string>("sshHostKeyStatus"));

            _ssh.Presents = KeyB;
            var refused = await TestAsync(SshBody(), id);
            Assert.False(refused.GetValue<bool>("ok"));
        }

        [Fact]
        public async Task ChangedKey_OnASavedConnection_IsReportedAsChanged_AndConfirmingTheNewKeyReplacesIt()
        {
            await SignInAsync();
            int id = (await SendAsync(HttpMethod.Post, "/api/v1/connections", SshBody(), HttpStatusCode.Created)).GetValue<int>("id");
            Pin(id, KeyA); // trusted on first use

            _ssh.Presents = KeyB;
            var changed = await TestAsync(SshBody(), id);
            Assert.False(changed.GetValue<bool>("ok"));
            string error = changed.GetValue<string>("error");
            Assert.Contains("host key has changed", error);
            Assert.Contains(KeyA, error);
            Assert.Contains(KeyB, error);
            Assert.Contains("reset the trusted host key", error);
            Assert.Equal(KeyB, changed.GetValue<string>("sshHostKeyFingerprint"));
            Assert.Equal("changed", changed.GetValue<string>("sshHostKeyStatus"));
            Assert.Equal(KeyA, StoredFingerprint(id)); // a test records nothing

            // The user confirms the new key: testing with it passes, saving it replaces the old one.
            var retest = await TestAsync(SshBody(fingerprint: KeyB), id);
            Assert.True(retest.GetValue<bool>("ok"));
            Assert.Equal("trusted", retest.GetValue<string>("sshHostKeyStatus"));

            var updated = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{id}", SshBody(fingerprint: KeyB), HttpStatusCode.OK);
            Assert.Equal(KeyB, updated.GetValue<string>("sshHostKeyFingerprint"));
            Assert.Equal(KeyB, StoredFingerprint(id));

            // The reset endpoint still works as before.
            await SendAsync(HttpMethod.Delete, $"/api/v1/connections/{id}/ssh-host-key", null, HttpStatusCode.OK);
            Assert.Null(StoredFingerprint(id));
        }

        [Fact]
        public async Task Update_WithoutAFingerprint_KeepsTheTrustedKey_AndAConfirmedOneGoesWithANewSshServer()
        {
            await SignInAsync();
            int id = (await SendAsync(HttpMethod.Post, "/api/v1/connections", SshBody(fingerprint: KeyA), HttpStatusCode.Created)).GetValue<int>("id");

            await SendAsync(HttpMethod.Put, $"/api/v1/connections/{id}", SshBody(), HttpStatusCode.OK);
            Assert.Equal(KeyA, StoredFingerprint(id));

            // A new SSH server forgets the old key; one confirmed for the new server is saved.
            await SendAsync(HttpMethod.Put, $"/api/v1/connections/{id}", SshBody("new-bastion.example.com", KeyB), HttpStatusCode.OK);
            Assert.Equal(KeyB, StoredFingerprint(id));

            // Turning SSH off forgets it, whatever fingerprint is sent.
            var direct = SshBody("new-bastion.example.com", KeyB);
            direct["useSsh"] = false;
            var saved = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{id}", direct, HttpStatusCode.OK);
            Assert.Null(saved["sshHostKeyFingerprint"]);
            Assert.Null(StoredFingerprint(id));
        }

        [Theory]
        [InlineData("not a fingerprint")]
        [InlineData("MD5:16:27:ac:a5:76:28:2d:36:63:1b:56:4d:eb:df:a6:48")]
        [InlineData("SHA256:tooShort")]
        [InlineData("SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0=")] // padded
        public async Task AMalformedFingerprint_IsRefused_OnCreateUpdateAndTest(string fingerprint)
        {
            await SignInAsync();
            int id = (await SendAsync(HttpMethod.Post, "/api/v1/connections", SshBody(), HttpStatusCode.Created)).GetValue<int>("id");

            foreach (var (method, url) in new[] { (HttpMethod.Post, "/api/v1/connections"), (HttpMethod.Put, $"/api/v1/connections/{id}"), (HttpMethod.Post, "/api/v1/connections/test") })
            {
                var error = (await SendAsync(method, url, SshBody(fingerprint: fingerprint), HttpStatusCode.BadRequest)).GetValue<JsonObject>("error");
                Assert.Equal("validation", error.GetValue<string>("code"));
                Assert.NotNull(error["details"]?["sshHostKeyFingerprint"]);
            }
            Assert.Null(StoredFingerprint(id));
        }

        [Fact]
        public async Task RealDbManager_ReportsNoKey_WhenTheSshServerCannotBeReached()
        {
            // The real tunnel plumbing (no fake): port 1 on loopback refuses the connection
            // before any key exchange.
            using var scope = _factory.Services.CreateScope();
            var real = new DbManager(
                scope.ServiceProvider.GetRequiredService<IPasswordManager>(),
                scope.ServiceProvider.GetRequiredService<IMemoryCache>(),
                scope.ServiceProvider.GetRequiredService<IConfiguration>(),
                scope.ServiceProvider.GetRequiredService<ILoggerFactory>());
            var outcome = real.TestDbConnection(WebDatabaseType.PostgreSQL, "db.internal", 5432, true, "127.0.0.1", 1,
                new SshProxyCredentials(null, "tunnel", "pw"), null, "u", "p", "sales");
            Assert.False(outcome.Ok);
            Assert.NotNull(outcome.Error);
            Assert.Null(outcome.PresentedHostKeyFingerprint);
        }

        // ------------------------------------------------------------------ the fake tunnel

        public sealed class FakeSsh
        {
            /// <summary>The key the "SSH server" presents (null: the key exchange never happens).</summary>
            public string Presents;
            /// <summary>When set, the tunnel fails after the key exchange with this error.</summary>
            public string FailAfterKeyExchange;
            public string LastTrusted;
            public bool UsedSsh;
        }

        private sealed class FakeSshDbManager : DbManager
        {
            private readonly FakeSsh _ssh;

            public FakeSshDbManager(FakeSsh ssh, IPasswordManager passwordManager, IMemoryCache cache, IConfiguration config, ILoggerFactory loggerFactory)
                : base(passwordManager, cache, config, loggerFactory)
            {
                _ssh = ssh;
            }

            public override ConnectionTestOutcome TestDbConnection(WebDatabaseType type, string server, int port, bool useSsh, string sshServer, int? sshPort,
                SshProxyCredentials credentials, string trustedHostKeyFingerprint, string username, string password, string databaseName, SnowflakeSettings snowflake = null)
            {
                _ssh.UsedSsh = useSsh;
                if (!useSsh) return new ConnectionTestOutcome(true, null, null);
                _ssh.LastTrusted = trustedHostKeyFingerprint;
                if (_ssh.Presents == null) return new ConnectionTestOutcome(false, "Connection timed out.", null);
                var decision = SshHostKeyTrust.Decide(trustedHostKeyFingerprint, _ssh.Presents);
                if (!decision.Trusted) return new ConnectionTestOutcome(false, decision.Error, _ssh.Presents);
                if (_ssh.FailAfterKeyExchange != null) return new ConnectionTestOutcome(false, _ssh.FailAfterKeyExchange, _ssh.Presents);
                return new ConnectionTestOutcome(true, null, _ssh.Presents);
            }
        }
    }
}
