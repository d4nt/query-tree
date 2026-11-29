using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    public class SessionApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;

        public SessionApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task Session_WhenUnauthenticated_Returns401WithStandardErrorJson()
        {
            using var response = await _client.GetAsync("/api/v1/session");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var body = (JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject).GetValue<JsonObject>("error");
            Assert.Equal("unauthorized", body.GetValue<string>("code"));
            Assert.NotNull(body["message"]);
        }

        [Fact]
        public async Task Session_WhenSignedIn_ReturnsUserAndOrganisation_CamelCase()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "admin1@example.com");
            await TestingAuth.LoginAsync(_client, _factory, user);

            using var response = await _client.GetAsync("/api/v1/session");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();

            // camelCase convention
            Assert.NotNull(body["user"]);
            Assert.NotNull(body["organisation"]);
            var u = body.GetValue<JsonObject>("user");
            Assert.Equal("admin1@example.com", u.GetValue<string>("email"));
            Assert.NotNull(u["firstName"]);
            Assert.NotNull(u["id"]);
        }

        [Fact]
        public async Task Connections_WhenUnauthenticated_Returns401JsonNotRedirect()
        {
            using var response = await _client.GetAsync("/api/v1/connections");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var body = (JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject).GetValue<JsonObject>("error");
            Assert.Equal("unauthorized", body.GetValue<string>("code"));
        }

        [Fact]
        public async Task Antiforgery_ReturnsToken_AndSetsXsrfCookie()
        {
            using var response = await _client.GetAsync("/api/v1/antiforgery");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            var token = body.GetValue<string>("token");
            Assert.False(string.IsNullOrWhiteSpace(token));

            var cookie = response.Headers.GetValues("Set-Cookie").FirstOrDefault(c => c.StartsWith("XSRF-TOKEN="));
            Assert.NotNull(cookie);
        }
    }
}
