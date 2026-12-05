using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using QueryTree.Api;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Rate limits on the anonymous sign-in endpoints (Web/Api/AuthRateLimiting.cs): over the
    /// limit is a 429 in the error envelope with Retry-After; under it, nothing changes.
    /// (QueryTreeFactory turns the limits off for every other suite.)
    /// </summary>
    public class RateLimitApiTests : IDisposable
    {
        private QueryTreeFactory _factory;
        private HttpClient _client;

        public RateLimitApiTests()
        {
            // Low limits so a handful of requests trip them; long windows so they can't reset mid-test.
            Start(b =>
            {
                b.UseSetting("RateLimiting:Enabled", "true");
                b.UseSetting("RateLimiting:Auth:Login:PermitLimit", "3");
                b.UseSetting("RateLimiting:Auth:Login:WindowSeconds", "300");
                b.UseSetting("RateLimiting:Auth:Register:PermitLimit", "2");
                b.UseSetting("RateLimiting:Auth:Register:WindowSeconds", "300");
                b.UseSetting("RateLimiting:Auth:ForgotPassword:PermitLimit", "2");
                b.UseSetting("RateLimiting:Auth:ForgotPassword:WindowSeconds", "300");
                b.UseSetting("RateLimiting:Auth:ResetPassword:PermitLimit", "2");
                b.UseSetting("RateLimiting:Auth:ResetPassword:WindowSeconds", "300");
            });
        }

        private void Start(Action<Microsoft.AspNetCore.Hosting.IWebHostBuilder> configure)
        {
            _factory?.Dispose();
            _factory = new QueryTreeFactory(configure);
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task<HttpResponseMessage> PostAnonymousAsync(string path, object body)
        {
            using var af = await _client.GetAsync("/api/v1/antiforgery");
            af.EnsureSuccessStatusCode();
            var token = (await af.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("token");
            var cookie = af.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0];
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            request.Headers.Add("X-XSRF-TOKEN", token);
            request.Headers.Add("Cookie", cookie);
            return await _client.SendAsync(request);
        }

        private static async Task AssertRateLimitedAsync(HttpResponseMessage response)
        {
            Assert.Equal((HttpStatusCode)429, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            var error = body["error"]!.AsObject();
            Assert.Equal(ApiConventions.RateLimited, error.GetValue<string>("code"));
            Assert.False(string.IsNullOrWhiteSpace(error.GetValue<string>("message")));
            Assert.NotNull(response.Headers.RetryAfter?.Delta);
            Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 300);
        }

        [Fact]
        public async Task Login_UnderTheLimit_SignsInNormally()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "ratelimit-ok@example.com");

            using (var wrong = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = "wrong", rememberMe = false }))
                Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            using (var right = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = false }))
                Assert.Equal(HttpStatusCode.NoContent, right.StatusCode);

            // Endpoints without a limit (antiforgery, settings) aren't counted or limited.
            for (int i = 0; i < 10; i++)
            {
                using var settings = await _client.GetAsync("/api/v1/settings");
                Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
            }
        }

        [Fact]
        public async Task Login_OverTheLimit_Is429WithEnvelopeAndRetryAfter_EvenWithTheRightPassword()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "ratelimit-hit@example.com");

            for (int i = 0; i < 3; i++)
            {
                using var attempt = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = "wrong", rememberMe = false });
                Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
            }

            using var limited = await PostAnonymousAsync("/api/v1/auth/login", new { email = user.Email, password = TestingAuth.Password, rememberMe = false });
            await AssertRateLimitedAsync(limited);
            Assert.False(limited.Headers.Contains("Set-Cookie") &&
                         limited.Headers.GetValues("Set-Cookie").Any(c => c.StartsWith(".AspNetCore.Identity.Application")));

            // The other endpoints have their own budgets.
            using var forgot = await PostAnonymousAsync("/api/v1/auth/forgot-password", new { email = user.Email });
            Assert.Equal(HttpStatusCode.NoContent, forgot.StatusCode);
        }

        [Fact]
        public async Task LegacyLoginPost_SharesTheLoginBudget()
        {
            for (int i = 0; i < 3; i++)
            {
                using var attempt = await PostAnonymousAsync("/api/v1/auth/login", new { email = "nobody@example.com", password = "wrong", rememberMe = false });
                Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
            }
            // The limiter runs before anti-forgery and model binding, so a bare form post is enough.
            using var legacy = await _client.PostAsync("/Account/Login",
                new FormUrlEncodedContent(new[] { new System.Collections.Generic.KeyValuePair<string, string>("Email", "nobody@example.com") }));
            await AssertRateLimitedAsync(legacy);
        }

        [Theory]
        [InlineData("/api/v1/auth/register")]
        [InlineData("/api/v1/auth/forgot-password")]
        [InlineData("/api/v1/auth/reset-password")]
        public async Task OtherAuthEndpoints_OverTheLimit_Are429(string path)
        {
            // Invalid bodies still count: the limit applies before validation.
            for (int i = 0; i < 2; i++)
            {
                using var attempt = await PostAnonymousAsync(path, new { email = "not-an-address" });
                Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
            }
            using var limited = await PostAnonymousAsync(path, new { email = "not-an-address" });
            await AssertRateLimitedAsync(limited);
        }

        [Fact]
        public async Task ZeroPermitLimit_TurnsThatLimitOff()
        {
            Start(b =>
            {
                b.UseSetting("RateLimiting:Enabled", "true");
                b.UseSetting("RateLimiting:Auth:Login:PermitLimit", "0");
            });
            for (int i = 0; i < 15; i++)
            {
                using var attempt = await PostAnonymousAsync("/api/v1/auth/login", new { email = "nobody@example.com", password = "wrong", rememberMe = false });
                Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
            }
        }

        [Fact]
        public async Task Defaults_LimitLoginAtTenPerWindow()
        {
            Start(b => b.UseSetting("RateLimiting:Enabled", null));
            for (int i = 0; i < AuthRateLimiting.DefaultLogin.PermitLimit; i++)
            {
                using var attempt = await PostAnonymousAsync("/api/v1/auth/login", new { email = "nobody@example.com", password = "wrong", rememberMe = false });
                Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
            }
            using var limited = await PostAnonymousAsync("/api/v1/auth/login", new { email = "nobody@example.com", password = "wrong", rememberMe = false });
            await AssertRateLimitedAsync(limited);
        }

        private static string KeyFor(string address)
        {
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(address);
            return AuthRateLimiting.ClientKey(context);
        }

        [Fact]
        public void ClientKey_SharesOneKeyAcrossAnIPv6Slash64()
        {
            Assert.Equal(KeyFor("2001:db8:1:2::1"), KeyFor("2001:db8:1:2:abcd:ef01:2345:6789"));
            Assert.NotEqual(KeyFor("2001:db8:1:2::1"), KeyFor("2001:db8:1:3::1"));
        }

        [Fact]
        public void ClientKey_LeavesIPv4AndMappedIPv4Alone()
        {
            Assert.Equal("203.0.113.7", KeyFor("203.0.113.7"));
            Assert.Equal("203.0.113.7", KeyFor("::ffff:203.0.113.7"));
            Assert.NotEqual(KeyFor("203.0.113.7"), KeyFor("203.0.113.8"));
        }
    }
}
