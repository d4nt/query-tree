using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    public class ApiConventionTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;

        public ApiConventionTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task EnsureAuthAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "conv-admin@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        [Fact]
        public async Task NotFound_ReturnsStandardErrorShape()
        {
            await EnsureAuthAsync();

            using var response = await _client.GetAsync("/api/v1/connections/999999");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var body = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("not_found", body.GetValue<string>("code"));
            Assert.False(string.IsNullOrWhiteSpace(body.GetValue<string>("message")));
        }

        [Fact]
        public async Task MalformedJsonBody_Returns400ValidationError()
        {
            await EnsureAuthAsync();

            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
            {
                Content = new StringContent("{ this is not json", System.Text.Encoding.UTF8, "application/json")
            };
            TestingAuth.WithToken(request, _token);
            using var response = await _client.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != HttpStatusCode.BadRequest)
                throw new InvalidOperationException($"expected 400, got {(int)response.StatusCode} body=[{raw}]");

            var body = (JsonNode.Parse(raw) as JsonObject).GetValue<JsonObject>("error");
            Assert.Equal("validation", body.GetValue<string>("code"));
        }

 
        [Fact]
        public async Task Dates_AreIso8601()
        {
            await EnsureAuthAsync();

            var conn = new JsonObject
            {
                ["name"] = "Conv DB",
                ["type"] = "postgresql",
                ["server"] = "db.example.com",
                ["port"] = 5432,
                ["username"] = "u",
                ["databaseName"] = "sales",
                ["password"] = "p",
                ["useSsh"] = false
            };
            using var create = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(conn)
                }, _token));
            create.EnsureSuccessStatusCode();
            var body = await create.Content.ReadFromJsonAsync<JsonObject>();

            var createdOn = body.GetValue<string>("createdOn");
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}", createdOn);
        }

        [Fact]
        public async Task Mutations_WithoutAntiforgeryToken_Return400()
        {
            await EnsureAuthAsync();

            var conn = new JsonObject
            {
                ["name"] = "NoToken",
                ["type"] = "postgresql",
                ["server"] = "db.example.com",
                ["port"] = 5432,
                ["username"] = "u",
                ["databaseName"] = "sales",
                ["useSsh"] = false
            };

            // signed in (Cookie header sent), but deliberately NO X-XSRF-TOKEN header
            using var create = await _client.PostAsJsonAsync("/api/v1/connections", conn);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);

            // the same mutation WITH a token succeeds...
            using var ok = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(conn)
                }, _token));
            ok.EnsureSuccessStatusCode();
            var id = (await ok.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            // ...and other verbs are protected the same way
            using var del = await _client.DeleteAsync($"/api/v1/connections/{id}");
            Assert.Equal(HttpStatusCode.BadRequest, del.StatusCode);
        }
    }
}
