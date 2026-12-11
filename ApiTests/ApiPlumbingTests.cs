using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using QueryTree.Enums;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The shared controller plumbing: the signed-in user check, role-based access through
    /// LoadConnection / LoadQuery, the single connection validator and email rules.
    /// </summary>
    public class ApiPlumbingTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;
        private ApplicationUser _me;

        public ApiPlumbingTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task SignInAsync(string email = "plumbing@example.com")
        {
            _me = await TestingAuth.CreateUserAsync(_factory, email);
            _token = await TestingAuth.LoginAsync(_client, _factory, _me);
        }

        private int AddDatabase(int organisationId, string name = "db") => _factory.WithDb(db =>
        {
            var c = new DatabaseConnection
            {
                OrganisationId = organisationId, Name = name, Type = DatabaseType.PostgreSQL,
                Server = "db.invalid", Port = 5432, Username = "u", DatabaseName = name, CreatedOn = DateTime.UtcNow
            };
            db.DatabaseConnections.Add(c);
            db.SaveChanges();
            return c.DatabaseConnectionID;
        });

        private int AddQuery(int databaseId) => _factory.WithDb(db =>
        {
            var q = new Query { DatabaseConnectionID = databaseId, Name = "q", QueryDefinition = "{\"Nodes\":[],\"SelectedNodeId\":\"a\"}", CreatedOn = DateTime.UtcNow };
            db.Queries.Add(q);
            db.SaveChanges();
            return q.QueryID;
        });

        private void Grant(int databaseId, UserDatabaseTypes type) => _factory.WithDb(db =>
        {
            db.UserDatabaseConnections.Add(new UserDatabaseConnection { ApplicationUserID = _me.Id, DatabaseConnectionID = databaseId, Type = type, CreatedOn = DateTime.UtcNow });
            return 0;
        });

        private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object body = null) =>
            _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(method, path) { Content = body == null ? null : JsonContent.Create(body) }, _token));

        private static object ConnectionBody(string type = "postgresql", bool useSsh = false, int? sshKeyId = null, string sshPassword = null) => new
        {
            name = "db", type, server = "db.invalid", port = 5432, username = "u", databaseName = "db",
            password = "p", useSsh, sshServer = useSsh ? "bastion.invalid" : null, sshPort = useSsh ? 22 : (int?)null,
            sshUsername = useSsh ? "tunnel" : null, sshPassword, sshKeyId
        };

        [Fact]
        public async Task StaleSession_GetsTheStandard401_EvenWhereActionsUsedToSkipTheCheck()
        {
            await SignInAsync();
            int db = AddDatabase(_me.OrganisationId);

            // The cookie is still valid, but its account is gone.
            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                await users.DeleteAsync(await users.FindByIdAsync(_me.Id));
            }

            foreach (var path in new[] { "/api/v1/session", $"/api/v1/connections/{db}", $"/api/v1/connections/{db}/status", $"/api/v1/connections/{db}/tables" })
            {
                using var response = await _client.GetAsync(path);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                var body = await response.Content.ReadFromJsonAsync<JsonObject>();
                Assert.Equal("unauthorized", body.GetValue<JsonObject>("error").GetValue<string>("code"));
            }
        }

        [Fact]
        public async Task ReportViewer_CanReadButNotChangeReportsOrTheConnection()
        {
            await SignInAsync();
            var owner = await TestingAuth.CreateUserAsync(_factory, "owner@example.com");
            int db = AddDatabase(owner.OrganisationId);
            int query = AddQuery(db);
            Grant(db, UserDatabaseTypes.ReportViewer);

            using (var get = await _client.GetAsync($"/api/v1/queries/{query}")) Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            using (var put = await SendAsync(HttpMethod.Put, $"/api/v1/queries/{query}", new { name = "renamed" })) Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
            using (var del = await SendAsync(HttpMethod.Delete, $"/api/v1/queries/{query}")) Assert.Equal(HttpStatusCode.NotFound, del.StatusCode);
            using (var create = await SendAsync(HttpMethod.Post, "/api/v1/queries", new { connectionId = db, name = "new" })) Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
            using (var edit = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{db}", ConnectionBody())) Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
            using (var users = await _client.GetAsync($"/api/v1/connections/{db}/users")) Assert.Equal(HttpStatusCode.NotFound, users.StatusCode);

            var detail = await _client.GetFromJsonAsync<JsonObject>($"/api/v1/connections/{db}");
            var permissions = detail.GetValue<JsonObject>("permissions");
            Assert.False(permissions.GetValue<bool>("canModifyQuery"));
            Assert.False(permissions.GetValue<bool>("canModifyDatabase"));
        }

        [Fact]
        public async Task ReportBuilder_CanChangeReportsButNotTheConnection_AndBestRoleWins()
        {
            await SignInAsync();
            var owner = await TestingAuth.CreateUserAsync(_factory, "owner@example.com");
            int db = AddDatabase(owner.OrganisationId);
            int query = AddQuery(db);
            Grant(db, UserDatabaseTypes.ReportViewer);
            Grant(db, UserDatabaseTypes.ReportBuilder);

            using (var put = await SendAsync(HttpMethod.Put, $"/api/v1/queries/{query}", new { name = "renamed" })) Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            using (var edit = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{db}", ConnectionBody())) Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);

            var list = await _client.GetFromJsonAsync<JsonArray>("/api/v1/connections");
            var permissions = list.Single()!["permissions"]!.AsObject();
            Assert.True(permissions.GetValue<bool>("canModifyQuery"));
            Assert.False(permissions.GetValue<bool>("canManageAccess"));
        }

        [Fact]
        public async Task SshKeyOwnership_IsCheckedOnCreateAndTest_AndSshOnlyAppliesToMySqlAndPostgres()
        {
            await SignInAsync();
            var other = await TestingAuth.CreateUserAsync(_factory, "other@example.com");
            int othersKey = _factory.WithDb(db =>
            {
                var key = new SshKeyFile { Filename = "id_rsa", ContentType = "application/octet-stream", CreatedOn = DateTime.UtcNow, CreatedBy = db.ApplicationUsers.Find(other.Id) };
                db.SshKeyFiles.Add(key);
                db.SaveChanges();
                return key.Id;
            });

            using (var create = await SendAsync(HttpMethod.Post, "/api/v1/connections", ConnectionBody(useSsh: true, sshKeyId: othersKey)))
                Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            using (var test = await SendAsync(HttpMethod.Post, "/api/v1/connections/test", ConnectionBody(useSsh: true, sshKeyId: othersKey)))
                Assert.Equal(HttpStatusCode.BadRequest, test.StatusCode);

            // SQL Server never tunnels, so the SSH settings (and that key) are ignored.
            using var sqlServer = await SendAsync(HttpMethod.Post, "/api/v1/connections", ConnectionBody(type: "sqlserver", useSsh: true, sshKeyId: othersKey));
            Assert.Equal(HttpStatusCode.Created, sqlServer.StatusCode);
            var created = await sqlServer.Content.ReadFromJsonAsync<JsonObject>();
            Assert.False(created.GetValue<bool>("useSsh"));
        }

        [Fact]
        public async Task SshKeyUpload_WithoutAFormBody_IsAValidationError()
        {
            await SignInAsync();
            // Used to be a 500 (Request.Form throws on a JSON body).
            using var response = await SendAsync(HttpMethod.Post, "/api/v1/ssh-keys", new { file = "id_rsa" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", error.GetValue<string>("code"));
        }

        [Fact]
        public async Task UnknownApiPaths_AreAJson404_EvenWhenSignedIn()
        {
            await SignInAsync();
            using var response = await SendAsync(HttpMethod.Get, "/api/v1/queries/5/columns"); // removed in Batch E

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            var error = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("not_found", error.GetValue<string>("code"));
        }

        [Fact]
        public async Task SignedOutBrowsers_AreSentToTheSpaLogin_WithTheReturnUrlItReads()
        {
            // No page needs the cookie handler's redirects any more (the API answers 401), but a
            // challenge must still land on SPA routes: /login (which reads ?returnUrl=) and "/".
            using var scope = _factory.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationService>();

            var challenged = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = scope.ServiceProvider };
            challenged.Request.Scheme = "http";
            challenged.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            challenged.Request.Path = "/reports/5";
            await auth.ChallengeAsync(challenged, IdentityConstants.ApplicationScheme, null);
            Assert.Equal(StatusCodes.Status302Found, challenged.Response.StatusCode);
            Assert.Equal("http://localhost/login?returnUrl=%2Freports%2F5", challenged.Response.Headers.Location.ToString());

            var cookie = scope.ServiceProvider
                .GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
                .Get(IdentityConstants.ApplicationScheme);
            Assert.Equal("/login", cookie.LoginPath);
            Assert.Equal("/", cookie.AccessDeniedPath);
        }

        [Fact]
        public void EveryControllerAction_IsAnApiV1Route()
        {
            // The legacy MVC pages (/legacy/..., /Account/...) are gone; the SPA is the only UI.
            var actions = _factory.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
                .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>() != null)
                .Select(e => "/" + (e.RoutePattern.RawText ?? string.Empty).TrimStart('/'))
                .ToList();

            Assert.NotEmpty(actions);
            Assert.All(actions, route => Assert.StartsWith("/api/v1/", route, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SshKeyCredentials_AreBuilt_WhenTheKeyFileNavigationWasNotLoaded()
        {
            // LoadQuery and the scheduled-email job load a report's connection without its
            // SshKeyFile; the credentials must still find the key from SshKeyFileID.
            using var scope = _factory.Services.CreateScope();
            var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            passwords.SetSecret(SecretKeys.SshKeyFile(42),
                Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(rsa.ExportRSAPrivateKeyPem())));

            var connection = new DatabaseConnection
            {
                DatabaseConnectionID = 7, UseSsh = true, UseSshKey = true, SshUsername = "tunnel",
                SshKeyFileID = 42, SshKeyFile = null,
            };
            var credentials = new SshProxyCredentials(passwords, connection);

            Assert.True(credentials.UseSshKey);
            Assert.NotNull(credentials.PrivateKeyFile);
        }

        /// <summary>
        /// Regression (found by the live SSH matrix): an open tunnel was reused for any request to
        /// the same database host and port, so a wrong SSH password, another user name or another
        /// key passed the connection test while someone's tunnel was up.
        /// </summary>
        [Fact]
        public void SshTunnel_IsOnlyReused_ForTheSameSshHostAndCredentials()
        {
            using var scope = _factory.Services.CreateScope();
            var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
            string Pem()
            {
                using var rsa = System.Security.Cryptography.RSA.Create(2048);
                return Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(rsa.ExportRSAPrivateKeyPem()));
            }
            passwords.SetSecret(SecretKeys.SshKeyFile(501), Pem());
            passwords.SetSecret(SecretKeys.SshKeyFile(502), Pem());
            SshProxyCredentials Pw(string user, string password) => new(passwords, user, password);
            SshProxyCredentials Key(string user, int keyId) => new(passwords, user, new SshKeyFile { Id = keyId });

            var tunnel = new SSHProxy("db", 5432, "bastion", 22, Pw("tunnel", "right"));
            Assert.True(tunnel.Matches("db", 5432, "bastion", 22, Pw("tunnel", "right")));
            Assert.False(tunnel.Matches("db", 5432, "bastion", 22, Pw("tunnel", "wrong")));
            Assert.False(tunnel.Matches("db", 5432, "bastion", 22, Pw("other", "right")));
            Assert.False(tunnel.Matches("db", 5432, "other-bastion", 22, Pw("tunnel", "right")));
            Assert.False(tunnel.Matches("db", 5432, "bastion", 2222, Pw("tunnel", "right")));
            Assert.False(tunnel.Matches("db", 5433, "bastion", 22, Pw("tunnel", "right")));
            Assert.False(tunnel.Matches("db", 5432, "bastion", 22, Key("tunnel", 501)));

            var keyTunnel = new SSHProxy("db", 5432, "bastion", 22, Key("tunnel", 501));
            Assert.True(keyTunnel.Matches("db", 5432, "bastion", 22, Key("tunnel", 501)));
            Assert.False(keyTunnel.Matches("db", 5432, "bastion", 22, Key("tunnel", 502)));
            Assert.False(keyTunnel.Matches("db", 5432, "bastion", 22, Key("other", 501)));

            // a saved connection's stored credentials match the same ones typed into the form
            passwords.SetSecret(SecretKeys.SshPassword(77), "right");
            var saved = new DatabaseConnection { DatabaseConnectionID = 77, UseSsh = true, SshUsername = "tunnel" };
            Assert.True(tunnel.Matches("db", 5432, "bastion", 22, new SshProxyCredentials(passwords, saved)));
        }

        [Fact]
        public async Task TurningSshOff_DeletesTheStoredSshPassword()
        {
            await SignInAsync();
            using var create = await SendAsync(HttpMethod.Post, "/api/v1/connections", ConnectionBody(useSsh: true, sshPassword: "tunnel-secret"));
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            int id = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
            string sshKey = SecretKeys.SshPassword(id);
            Assert.Equal(1, _factory.WithDb(db => db.Secrets.Count(s => s.SecretID == sshKey)));

            using var update = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{id}", ConnectionBody(useSsh: false));
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            Assert.Equal(0, _factory.WithDb(db => db.Secrets.Count(s => s.SecretID == sshKey)));
            Assert.Equal(1, _factory.WithDb(db => db.Secrets.Count(s => s.SecretID == SecretKeys.DatabasePassword(id))));
        }

        [Theory]
        [InlineData("o'brien+reports@example.ie", true)]
        [InlineData("first.last@sub.example.co.uk", true)]
        [InlineData("no-at-sign.example.com", false)]
        [InlineData("two words@example.com", false)]
        public async Task EveryEndpointAgreesOnWhatAnEmailAddressIs(string email, bool valid)
        {
            await SignInAsync();
            int db = AddDatabase(_me.OrganisationId);
            int query = AddQuery(db);
            var expected = valid ? new[] { HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.OK } : Enumerable.Repeat(HttpStatusCode.BadRequest, 3).ToArray();

            using var invite = await SendAsync(HttpMethod.Post, "/api/v1/organisation/invites", new { email, isOrganisationAdmin = true });
            using var grant = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{db}/users", new { email = "x" + email, accessType = "reportViewer" });
            using var schedule = await SendAsync(HttpMethod.Put, $"/api/v1/queries/{query}/schedule", new { frequency = "daily", time = "06:00", recipients = email });

            Assert.Equal(expected, new[] { invite.StatusCode, grant.StatusCode, schedule.StatusCode });
        }
    }
}
