using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// What signing out ends. Ordinary sign-out only deletes this browser's cookie; "sign out
    /// everywhere" updates the security stamp, which ends every session and cancels unused emailed
    /// links (docs/security.md, Signing out). Cookies are checked against the stamp on every request
    /// here, instead of every 5 minutes.
    /// </summary>
    public class SignOutApiTests : IDisposable
    {
        private const string Logout = "/api/v1/auth/logout";
        private const string SignOutEverywhere = "/api/v1/account/sign-out-everywhere";
        private const string SessionCookieName = ".AspNetCore.Identity.Application=";

        private readonly QueryTreeFactory _factory = new(b => b.ConfigureTestServices(services =>
            services.PostConfigure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero)));

        public void Dispose() => _factory.Dispose();

        private async Task<(HttpClient Client, string Token)> SignInAsync(ApplicationUser user)
        {
            var client = _factory.CreateDefaultClient();
            return (client, await TestingAuth.LoginAsync(client, _factory, user));
        }

        /// <summary>The status of GET /session with the cookies <paramref name="client"/> captured at sign-in.</summary>
        private static async Task<HttpStatusCode> SessionStatusAsync(HttpClient client)
        {
            using var response = await client.GetAsync("/api/v1/session");
            return response.StatusCode;
        }

        private static Task<HttpResponseMessage> PostAsync(HttpClient client, string token, string path, object body = null) =>
            client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, path) { Content = body == null ? null : JsonContent.Create(body) }, token));

        /// <summary>Signs out and checks the answer: 204, and the browser is told to delete its cookie.</summary>
        private static async Task SignOutAsync(HttpClient client, string token, string path)
        {
            using var response = await PostAsync(client, token, path);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(SessionCookieName));
            Assert.StartsWith(SessionCookieName + ";", cookie); // emptied, not renewed
            Assert.Contains("expires=Thu, 01 Jan 1970", cookie);
        }

        private async Task<HttpResponseMessage> PostAnonymousAsync(string path, object body)
        {
            using var client = _factory.CreateDefaultClient();
            using var af = await client.GetAsync("/api/v1/antiforgery");
            string token = (await af.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("token");
            client.DefaultRequestHeaders.Add("Cookie", af.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]);
            return await PostAsync(client, token, path, body);
        }

        private async Task<string> CodeAsync(ApplicationUser user, Func<UserManager<ApplicationUser>, ApplicationUser, Task<string>> generate)
        {
            using var scope = _factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            return await generate(users, await users.FindByIdAsync(user.Id));
        }

        [Fact]
        public async Task SignOutEverywhere_EndsThisSessionAndTheAccountsOthers_ButNobodyElses()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "everywhere@example.com");
            var (here, token) = await SignInAsync(user);
            var (elsewhere, _) = await SignInAsync(user);
            var (somebodyElse, _) = await SignInAsync(await TestingAuth.CreateUserAsync(_factory, "bystander@example.com"));
            Assert.Equal(HttpStatusCode.OK, await SessionStatusAsync(here));
            Assert.Equal(HttpStatusCode.OK, await SessionStatusAsync(elsewhere));

            await SignOutAsync(here, token, SignOutEverywhere);

            // The clients still send the cookies captured at sign-in, as a copy held elsewhere would.
            Assert.Equal(HttpStatusCode.Unauthorized, await SessionStatusAsync(here));
            Assert.Equal(HttpStatusCode.Unauthorized, await SessionStatusAsync(elsewhere));
            Assert.Equal(HttpStatusCode.OK, await SessionStatusAsync(somebodyElse));

            // The password is unchanged and signs in again.
            var (again, _) = await SignInAsync(user);
            Assert.Equal(HttpStatusCode.OK, await SessionStatusAsync(again));
        }

        [Fact]
        public async Task Logout_OnlyDeletesThisBrowsersCookie()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "logout@example.com");
            var (here, token) = await SignInAsync(user);
            var (elsewhere, _) = await SignInAsync(user);

            await SignOutAsync(here, token, Logout);

            // Documented limit: a copy of the cookie outlives an ordinary sign-out.
            Assert.Equal(HttpStatusCode.OK, await SessionStatusAsync(here));
            Assert.Equal(HttpStatusCode.OK, await SessionStatusAsync(elsewhere));
        }

        [Theory]
        [InlineData(Logout, HttpStatusCode.NoContent)]
        [InlineData(SignOutEverywhere, HttpStatusCode.BadRequest)]
        public async Task AnUnusedPasswordResetLink_IsCancelledOnlyBySigningOutEverywhere(string signOut, HttpStatusCode expected)
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "reset-link@example.com");
            string code = await CodeAsync(user, (users, u) => users.GeneratePasswordResetTokenAsync(u));
            var (client, token) = await SignInAsync(user);

            await SignOutAsync(client, token, signOut);

            using var response = await PostAnonymousAsync("/api/v1/auth/reset-password", new { email = user.Email, code, password = "N3w-Passw0rd!" });
            await AssertLinkAsync(expected, response);
        }

        [Theory]
        [InlineData(Logout, HttpStatusCode.NoContent)]
        [InlineData(SignOutEverywhere, HttpStatusCode.BadRequest)]
        public async Task AnUnusedConfirmationLink_IsCancelledOnlyBySigningOutEverywhere(string signOut, HttpStatusCode expected)
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "confirm-link@example.com");
            _factory.WithDb(db => db.ApplicationUsers.Find(user.Id).EmailConfirmed = false);
            string code = await CodeAsync(user, (users, u) => users.GenerateEmailConfirmationTokenAsync(u));
            var (client, token) = await SignInAsync(user);

            await SignOutAsync(client, token, signOut);

            using var response = await PostAnonymousAsync("/api/v1/auth/confirm-email", new { userId = user.Id, code });
            await AssertLinkAsync(expected, response);
            Assert.Equal(expected == HttpStatusCode.NoContent, _factory.WithDb(db => db.ApplicationUsers.Find(user.Id).EmailConfirmed));
        }

        private static async Task AssertLinkAsync(HttpStatusCode expected, HttpResponseMessage response)
        {
            Assert.Equal(expected, response.StatusCode);
            if (expected == HttpStatusCode.BadRequest)
                Assert.Contains("link is invalid or has expired", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public void TheApp_ChecksCookiesAgainstTheStampEveryFiveMinutes()
        {
            // The delay documented in docs/security.md and shown on the account page.
            using var app = new QueryTreeFactory();
            Assert.Equal(TimeSpan.FromMinutes(5),
                app.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value.ValidationInterval);
        }
    }
}
