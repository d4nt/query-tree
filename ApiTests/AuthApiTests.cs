using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// JSON sign-in flows used by the SPA (/api/v1/auth/*), the anonymous settings
    /// endpoint, and the signed-in user's account endpoints.
    /// </summary>
    public class AuthApiTests : IDisposable
    {
        private QueryTreeFactory _factory;
        private HttpClient _client;

        public AuthApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        /// <summary>Restarts the app with a mail server that refuses every message.</summary>
        private void UseFailingMail()
        {
            _factory.Dispose();
            _factory = new QueryTreeFactory(b => b.ConfigureTestServices(s => s.AddSingleton<IEmailSender, FailingEmailSender>()));
            _client = _factory.CreateDefaultClient();
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Anonymous anti-forgery token + its cookie, as the SPA gets them before signing in.</summary>
        private async Task<(string Token, string Cookie)> AnonymousTokenAsync()
        {
            using var response = await _client.GetAsync("/api/v1/antiforgery");
            response.EnsureSuccessStatusCode();
            var token = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("token");
            var cookie = response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0];
            return (token, cookie);
        }

        private async Task<HttpResponseMessage> PostAnonymousAsync(string path, object body)
        {
            var (token, cookie) = await AnonymousTokenAsync();
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            request.Headers.Add("X-XSRF-TOKEN", token);
            request.Headers.Add("Cookie", cookie);
            return await _client.SendAsync(request);
        }

        private static string SessionCookie(HttpResponseMessage response) =>
            response.Headers.TryGetValues("Set-Cookie", out var values)
                ? values.FirstOrDefault(c => c.StartsWith(".AspNetCore.Identity.Application=") || c.StartsWith(TestingAuth.ApplicationCookieScheme + "="))?.Split(';')[0]
                : null;

        private static async Task<JsonObject> ErrorOf(HttpResponseMessage response) =>
            (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");

        // ------------------------------------------------------------------ settings

        [Fact]
        public async Task Settings_IsAnonymous_AndExposesOnlyBranding()
        {
            using var response = await _client.GetAsync("/api/v1/settings");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            Assert.NotNull(body["systemName"]);
            Assert.True(body["allowAdvancedQuery"]!.GetValue<bool>(), "the visual builder is on by default");
            Assert.Equal(new[] { "allowAdvancedQuery", "extraCss", "privacyLinkText", "privacyLinkUrl", "systemLogo", "systemName" }, body.Select(kv => kv.Key).OrderBy(k => k));
        }

        // ------------------------------------------------------------------ login / logout

        [Fact]
        public async Task Login_WithWrongPassword_Returns400Validation()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "login-bad@example.com");

            using var response = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = "nope", rememberMe = false });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("validation", (await ErrorOf(response)).GetValue<string>("code"));
            Assert.Null(SessionCookie(response));
        }

        [Fact]
        public async Task Login_WithValidCredentials_SetsSessionCookie_ThatAuthenticatesTheApi()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "login-ok@example.com");

            using var response = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = true });

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var cookie = SessionCookie(response);
            Assert.NotNull(cookie);

            var session = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
            session.Headers.Add("Cookie", cookie);
            using var sessionResponse = await _client.SendAsync(session);
            Assert.Equal(HttpStatusCode.OK, sessionResponse.StatusCode);
            var body = await sessionResponse.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal(user.Email, body.GetValue<JsonObject>("user").GetValue<string>("email"));
        }

        [Fact]
        public async Task Login_SessionCookie_IsHttpOnlyAndSameSiteLax_AndPersistsFor14DaysWithRememberMe()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "login-flags@example.com");

            using var remembered = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = true });
            Assert.Equal(HttpStatusCode.NoContent, remembered.StatusCode);
            string header = remembered.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".AspNetCore.Identity.Application="));
            Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", header, StringComparison.OrdinalIgnoreCase);
            var expires = DateTimeOffset.Parse(header.Split(';').Select(p => p.Trim())
                .Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..]);
            Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromDays(13.9), TimeSpan.FromDays(14.1));

            // Without "remember me" it's a browser-session cookie (no expiry date).
            using var session = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = false });
            string sessionHeader = session.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".AspNetCore.Identity.Application="));
            Assert.DoesNotContain("expires=", sessionHeader, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task Login_LocksTheAccount_AfterTenWrongPasswords()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "login-lockout@example.com");

            for (int i = 0; i < 10; i++)
            {
                using var wrong = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = "wrong-" + i, rememberMe = false });
                Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            }

            // Now even the right password is refused, with the lockout message and no session.
            using var locked = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = false });
            Assert.Equal(HttpStatusCode.BadRequest, locked.StatusCode);
            Assert.Contains("locked", (await ErrorOf(locked)).GetValue<string>("message"));
            Assert.Null(SessionCookie(locked));

            var lockoutEnd = _factory.WithDb(db => db.ApplicationUsers.Find(user.Id).LockoutEnd);
            Assert.NotNull(lockoutEnd);
            Assert.InRange(lockoutEnd.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(31));
        }

        [Fact]
        public async Task Login_ASuccessfulSignIn_ResetsTheFailedAttemptCount()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "login-reset-count@example.com");

            for (int i = 0; i < 9; i++)
                (await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = "wrong", rememberMe = false })).Dispose();
            using (var ok = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = false }))
                Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

            Assert.Equal(0, _factory.WithDb(db => db.ApplicationUsers.Find(user.Id).AccessFailedCount));
        }

        [Fact]
        public async Task AuthEndpoints_WithoutAntiforgeryToken_AreRejected()
        {
            using var response = await _client.PostAsync("/api/v1/auth/login", JsonContent.Create(new { email = "x@example.com", password = "y" }));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // ------------------------------------------------------------------ register

        [Fact]
        public async Task Register_CreatesUserAndOrganisation_AndSignsIn()
        {
            using var response = await PostAnonymousAsync("/api/v1/auth/register", new
            {
                firstName = "New",
                lastName = "Person",
                organisationName = "New Org",
                email = "new.person@example.com",
                password = TestingAuth.Password
            });

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var cookie = SessionCookie(response);
            Assert.NotNull(cookie);

            var session = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
            session.Headers.Add("Cookie", cookie);
            using var sessionResponse = await _client.SendAsync(session);
            var body = await sessionResponse.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("New Org", body.GetValue<JsonObject>("organisation").GetValue<string>("name"));
        }

        [Fact]
        public async Task Register_ClaimsDatabaseInvitationsWhateverTheirCase()
        {
            var inviter = await TestingAuth.CreateUserAsync(_factory, "inviter@example.com");
            int databaseId = _factory.WithDb(db =>
            {
                var c = new Models.DatabaseConnection
                {
                    OrganisationId = inviter.OrganisationId, Name = "db", Type = Enums.DatabaseType.PostgreSQL,
                    Server = "db.example.com", Port = 5432, Username = "u", DatabaseName = "db", CreatedOn = DateTime.UtcNow
                };
                db.DatabaseConnections.Add(c);
                db.SaveChanges();
                // an invitation stored before emails were normalised
                db.UserDatabaseConnections.Add(new Models.UserDatabaseConnection
                {
                    DatabaseConnectionID = c.DatabaseConnectionID, InviteEmail = "Invited.Person@Example.com",
                    Type = Models.UserDatabaseTypes.ReportViewer, CreatedOn = DateTime.UtcNow
                });
                return c.DatabaseConnectionID;
            });

            using var response = await PostAnonymousAsync("/api/v1/auth/register", new
            {
                firstName = "Invited",
                lastName = "Person",
                organisationName = "Their Org",
                email = "invited.person@EXAMPLE.com",
                password = TestingAuth.Password
            });

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var row = _factory.WithDb(db => db.UserDatabaseConnections.Single(uc => uc.DatabaseConnectionID == databaseId));
            Assert.Null(row.InviteEmail);
            Assert.NotNull(row.ApplicationUserID);
        }

        [Fact]
        public async Task Register_WithWeakPassword_ReturnsFieldDetails()
        {
            using var response = await PostAnonymousAsync("/api/v1/auth/register", new
            {
                firstName = "Weak",
                lastName = "Password",
                organisationName = "Org",
                email = "weak@example.com",
                password = "abcdefgh"
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await ErrorOf(response);
            Assert.Equal("validation", error.GetValue<string>("code"));
            Assert.NotNull(error.GetValue<JsonObject>("details")["password"]);
        }

        [Fact]
        public async Task Register_WithMissingFields_ReturnsEachField()
        {
            using var response = await PostAnonymousAsync("/api/v1/auth/register", new { email = "not-an-email" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var details = (await ErrorOf(response)).GetValue<JsonObject>("details");
            foreach (var field in new[] { "firstName", "lastName", "organisationName", "email", "password" })
            {
                Assert.True(details.ContainsKey(field), $"expected a validation message for {field}");
            }
        }

        [Fact]
        public async Task ForgotPassword_NeverRevealsWhetherAnAccountExists()
        {
            using var unknown = await PostAnonymousAsync("/api/v1/auth/forgot-password", new { email = "nobody@example.com" });
            Assert.Equal(HttpStatusCode.NoContent, unknown.StatusCode);
        }

        [Fact]
        public async Task ForgotPassword_WhenMailFails_StillAnswers204ForAKnownAccount()
        {
            // A 500 only for registered addresses would let anyone enumerate accounts while SMTP is down.
            UseFailingMail();
            var user = await TestingAuth.CreateUserAsync(_factory, "known@example.com");

            using var known = await PostAnonymousAsync("/api/v1/auth/forgot-password", new { email = user.Email });
            using var unknown = await PostAnonymousAsync("/api/v1/auth/forgot-password", new { email = "nobody@example.com" });

            Assert.Equal(HttpStatusCode.NoContent, known.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, unknown.StatusCode);
        }

        [Fact]
        public async Task ResetPassword_WithInvalidCode_Returns400()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "reset@example.com");

            using var response = await PostAnonymousAsync("/api/v1/auth/reset-password", new { email = user.Email, code = "bogus", password = "N3w!Password" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("invalid", (await ErrorOf(response)).GetValue<string>("message"), StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ account

        [Fact]
        public async Task Account_ReturnsProfile_AndUpdatesName()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "account@example.com");
            var token = await TestingAuth.LoginAsync(_client, _factory, user);

            using (var get = await _client.GetAsync("/api/v1/account"))
            {
                Assert.Equal(HttpStatusCode.OK, get.StatusCode);
                var body = await get.Content.ReadFromJsonAsync<JsonObject>();
                Assert.Equal("account@example.com", body.GetValue<string>("email"));
                Assert.True(body.GetValue<bool>("emailConfirmed"));
                Assert.NotNull(body["organisation"]);
            }

            using var put = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, "/api/v1/account") { Content = JsonContent.Create(new { firstName = "Ada", lastName = "Lovelace" }) }, token));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal("Ada", (await put.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("firstName"));
        }

        [Fact]
        public async Task ChangePassword_WithWrongCurrentPassword_FlagsThatField()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "pw-wrong@example.com");
            var token = await TestingAuth.LoginAsync(_client, _factory, user);

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/account/password")
                {
                    Content = JsonContent.Create(new { currentPassword = "wrong", newPassword = "An0ther!Password" })
                }, token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.NotNull((await ErrorOf(response)).GetValue<JsonObject>("details")["currentPassword"]);
        }

        [Fact]
        public async Task ChangePassword_Succeeds_AndTheNewPasswordSignsIn()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "pw-ok@example.com");
            var token = await TestingAuth.LoginAsync(_client, _factory, user);

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/account/password")
                {
                    Content = JsonContent.Create(new { currentPassword = TestingAuth.Password, newPassword = "An0ther!Password" })
                }, token));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

            _client.DefaultRequestHeaders.Remove("Cookie");
            using var login = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = "An0ther!Password", rememberMe = false });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        }
    }
}
