using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using MailKit;
using MimeKit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QueryTree;
using QueryTree.Models;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Hosts the real app (Program.cs) with a per-test-class temp SQLite database,
    /// an isolated key file, and a no-op mail sender so no SMTP is required.
    /// </summary>
    /// <summary>
    /// Hangfire's <c>AddHangfire</c> hands out the process-wide <c>JobStorage.Current</c>, so apps
    /// built in parallel can end up with each other's storage (and a disposed test deletes the
    /// database under another's server). Test classes that use the job storage or the Hangfire
    /// server join this collection, which never runs in parallel with any other test.
    /// </summary>
    [Xunit.CollectionDefinition(QueryTreeFactory.HangfireCollection, DisableParallelization = true)]
    public sealed class HangfireCollection { }

    public sealed class QueryTreeFactory : WebApplicationFactory<Program>, IDisposable
    {
        public const string HangfireCollection = "Hangfire (job storage is process-wide)";

        public string WorkDir { get; }

        private readonly Action<IWebHostBuilder> _configure;

        /// <param name="configure">Extra host settings for one test class (e.g. a BaseUri).</param>
        public QueryTreeFactory(Action<IWebHostBuilder> configure = null)
        {
            _configure = configure;
            WorkDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "querytree_api_tests", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(WorkDir);
        }

        /// <summary>Runs <paramref name="action"/> against the app database in its own scope.</summary>
        public T WithDb<T>(Func<ApplicationDbContext, T> action)
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var result = action(db);
            db.SaveChanges();
            return result;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", $"Filename={System.IO.Path.Combine(WorkDir, "test.db")};");
            builder.UseSetting("Passwords:Keyfile", System.IO.Path.Combine(WorkDir, "test.key"));
            // Each test app has its own data protection keys (not the test runner's ~/.aspnet).
            builder.UseSetting("DataProtection:KeysFolder", System.IO.Path.Combine(WorkDir, "dataprotection-keys"));
            builder.UseSetting("Customization:BaseUri", "");
            builder.UseSetting("RunHangfire", "false");
            // Suites sign in many times from one (test server) address; only RateLimitApiTests
            // turns the auth rate limits back on.
            builder.UseSetting("RateLimiting:Enabled", "false");
            builder.UseSetting("Logging__LogLevel__Default", "Debug");
            builder.UseSetting("Logging__LogLevel__Microsoft", "Debug");

            builder.ConfigureServices(services =>
            {
                // Replace the real mail sender so tests never touch SMTP.
                var descriptor = services.LastOrDefault(d => d.ServiceType == typeof(IEmailSender));
                if (descriptor != null) services.Remove(descriptor);
                services.AddSingleton<IEmailSender>(_ => new NoOpEmailSender());
            });

            // Last, so a test's own settings and services win over the defaults above.
            _configure?.Invoke(builder);
        }

        public void Dispose()
        {
            base.Dispose();
            try { if (System.IO.Directory.Exists(WorkDir)) System.IO.Directory.Delete(WorkDir, recursive: true); }
            catch { /* best effort cleanup */ }
        }
    }

    /// <summary>Convenience for reading strongly-typed values from parsed JSON in tests.</summary>
    public static class JsonNodeExt
    {
        public static TValue GetValue<TValue>(this System.Text.Json.Nodes.JsonNode node, string key)
        {
            var child = node[key]!;
            switch (child)
            {
                case System.Text.Json.Nodes.JsonValue value:
                    return value.GetValue<TValue>();
                case System.Text.Json.Nodes.JsonObject obj when typeof(TValue) == typeof(System.Text.Json.Nodes.JsonObject):
                    return (TValue)(object)obj;
                case System.Text.Json.Nodes.JsonArray arr when typeof(TValue) == typeof(System.Text.Json.Nodes.JsonArray):
                    return (TValue)(object)arr;
                default:
                    throw new InvalidCastException($"cannot read '{key}' as {typeof(TValue).Name}; node=[{node?.ToJsonString()}]");
            }
        }
    }

    public sealed class NoOpEmailSender : IEmailSender
    {
        public void SendMail(MimeMessage message) { }
        public void SendMail(string to, string subject, string body) { }
    }

    /// <summary>A mail server that refuses every message (for testing what happens when SMTP is down).</summary>
    public sealed class FailingEmailSender : IEmailSender
    {
        public void SendMail(MimeMessage message) => throw new InvalidOperationException("SMTP down");
        public void SendMail(string to, string subject, string body) => throw new InvalidOperationException("SMTP down");
    }

    /// <summary>Helpers for creating signed-in test users.</summary>
    public static class TestingAuth
    {
        public const string Password = "Passw0rd!123";
        public const string ApplicationCookieScheme = "ApplicationCookie";

        public static async Task<ApplicationUser> CreateUserAsync(QueryTreeFactory factory, string email)
        {
            using var scope = factory.Services.CreateScope();
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

            var organisation = new Organisation
            {
                CreatedOn = DateTime.UtcNow,
                OrganisationName = email.Split('@')[0] + " Org"
            };
            db.Organisations.Add(organisation);
            await db.SaveChangesAsync();

            var user = new ApplicationUser
            {
                Id = Guid.NewGuid().ToString("N"),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FirstName = "Test",
                LastName = "User",
                CreatedOn = DateTime.UtcNow,
                OrganisationId = organisation.OrganisationId
            };

            var result = await userManager.CreateAsync(user, Password);
            if (result.Succeeded == false)
            {
                throw new InvalidOperationException("Failed to create test user: " + string.Join("; ", result.Errors.Select(e => e.Description)));
            }

            return user;
        }

        /// <summary>
        /// Holds the explicit cookie state for a signed-in test client.
        /// (The TestServer client does not reliably persist Set-Cookie, so the
        /// session + anti-forgery cookies are tracked here and sent explicitly.)
        /// </summary>
        public sealed class TestSession
        {
            public string AntiforgeryToken { get; set; }
            public string AntiforgeryCookie { get; set; }   // "XSRF-TOKEN=..."
            public string SessionCookie { get; set; }       // "ApplicationCookie=..."

            public string CookieHeader
            {
                get
                {
                    var parts = new List<string>();
                    if (!string.IsNullOrEmpty(AntiforgeryCookie)) parts.Add(AntiforgeryCookie);
                    if (!string.IsNullOrEmpty(SessionCookie)) parts.Add(SessionCookie);
                    return string.Join("; ", parts);
                }
            }
        }

        /// <summary>
        /// Signs the user in through the SPA's real login flow (POST /api/v1/auth/login with
        /// an anti-forgery token), then fetches an anti-forgery token bound to the
        /// authenticated user (anti-forgery tokens embed the identity, so the token
        /// used for mutations must be minted AFTER sign-in).
        ///
        /// The session + anti-forgery cookies are installed as the client's default
        /// Cookie header so every subsequent request carries them, like a browser.
        /// Returns the anti-forgery token to send in the X-XSRF-TOKEN header on mutations.
        /// </summary>
        public static async Task<string> LoginAsync(HttpClient client, QueryTreeFactory factory, ApplicationUser user, string password = Password)
        {
            // 1) anonymous token pair, needed for the login POST
            using var af0 = await client.GetAsync("/api/v1/antiforgery");
            af0.EnsureSuccessStatusCode();
            var body0 = await af0.Content.ReadFromJsonAsync<JsonObject>();
            string token0 = body0.GetValue<string>("token");
            string cookie0 = FirstCookie(af0, "XSRF-TOKEN=");

            // 2) real login POST
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new { email = user.Email, password, rememberMe = true })
            };
            request.Headers.Add("X-XSRF-TOKEN", token0);
            request.Headers.Add("Cookie", cookie0);

            using var login = await client.SendAsync(request);
            if (login.StatusCode != System.Net.HttpStatusCode.NoContent)
            {
                var loginBody = await login.Content.ReadAsStringAsync();
                throw new InvalidOperationException($"login POST failed: {(int)login.StatusCode} body=[{loginBody[..Math.Min(loginBody.Length, 300)]}]");
            }
            var sessionCookie = login.Headers.GetValues("Set-Cookie")
                .FirstOrDefault(sc => !sc.StartsWith("XSRF-TOKEN="))?.Split(';')[0];
            if (sessionCookie == null)
            {
                throw new InvalidOperationException("login did not set a session cookie");
            }

            // 3) anti-forgery token bound to the signed-in user
            var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/antiforgery");
            req.Headers.Add("Cookie", cookie0 + "; " + sessionCookie);
            using var af1 = await client.SendAsync(req);
            af1.EnsureSuccessStatusCode();
            var body1 = await af1.Content.ReadFromJsonAsync<JsonObject>();
            string token1 = body1.GetValue<string>("token");
            var cookie1 = FirstCookie(af1, "XSRF-TOKEN=") ?? cookie0;

            // 4) install the cookies as the client default so every request carries them
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", cookie1 + "; " + sessionCookie);

            return token1;
        }

        private static string FirstCookie(HttpResponseMessage response, string prefix)
        {
            if (response.Headers.TryGetValues("Set-Cookie", out var values) == false)
            {
                return null;
            }
            return values.FirstOrDefault(sc => sc.StartsWith(prefix))?.Split(';')[0];
        }

        /// <summary>Fetches the current anti-forgery token (client cookies must already be installed).</summary>
        public static async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
        {
            using var response = await client.GetAsync("/api/v1/antiforgery");
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            return body.GetValue<string>("token");
        }

        /// <summary>Adds the X-XSRF-TOKEN header for mutation requests.</summary>
        public static HttpRequestMessage WithToken(HttpRequestMessage request, string token)
        {
            request.Headers.Add("X-XSRF-TOKEN", token);
            return request;
        }

    }
}
