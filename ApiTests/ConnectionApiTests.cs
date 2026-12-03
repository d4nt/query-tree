using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    public class ConnectionApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;

        public ConnectionApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task EnsureAuthAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "conn-admin@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        private static JsonObject ConnectionBody(string name, string type = "postgresql")
        {
            return new JsonObject
            {
                ["name"] = name,
                ["type"] = type,
                ["server"] = "db.example.com",
                ["port"] = 5432,
                ["username"] = "reportuser",
                ["databaseName"] = "sales",
                ["description"] = "test connection",
                ["password"] = "s3cret",
                ["useSsh"] = false
            };
        }

        [Fact]
        public async Task Connection_Crud_RoundTrip()
        {
            await EnsureAuthAsync();

            // create
            using var create = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(ConnectionBody("Sales DB"))
                }, _token));
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            var created = await create.Content.ReadFromJsonAsync<JsonObject>();
            var id = created.GetValue<int>("id");
            Assert.True(id > 0);
            Assert.Equal("postgresql", created.GetValue<string>("type"));
            if (created["organisationName"] == null)
            {
                throw new InvalidOperationException("organisationName missing. body: " + created.ToJsonString());
            }
            Assert.NotNull(created["databaseName"]);
            Assert.NotNull(created["organisationName"]);
            Assert.NotNull(created["createdOn"]);
            Assert.False(created.ContainsKey("password"));

            // list
            using (var list = await _client.GetAsync("/api/v1/connections"))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                var arr = await list.Content.ReadFromJsonAsync<JsonArray>();
                Assert.Contains(arr, e => ((JsonObject)e).GetValue<int>("id") == id);
            }

            // detail
            using (var detail = await _client.GetAsync($"/api/v1/connections/{id}"))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                var body = await detail.Content.ReadFromJsonAsync<JsonObject>();
                Assert.Equal("Sales DB", body.GetValue<string>("name"));
                Assert.NotNull(body["permissions"]);
                Assert.True(body.GetValue<JsonObject>("permissions").GetValue<bool>("canModifyDatabase"));
            }

            // update
            var updateBody = ConnectionBody("Sales DB v2");
            using var update = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/connections/{id}")
                {
                    Content = JsonContent.Create(updateBody)
                }, _token));
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            var updated = await update.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("Sales DB v2", updated.GetValue<string>("name"));

            // delete
            using var del = await _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/connections/{id}"), _token));
            Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);

            using (var gone = await _client.GetAsync($"/api/v1/connections/{id}"))
            {
                Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
            }
        }

        [Fact]
        public async Task Connection_Create_WithInvalidType_Returns400ValidationError()
        {
            await EnsureAuthAsync();

            var body = ConnectionBody("Bad");
            body["type"] = "oracle";

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(body)
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var json = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", json.GetValue<string>("code"));
        }

        // MySQL used to throw (500) instead of reporting ok=false like the other providers.
        [Theory]
        [InlineData("postgresql")]
        [InlineData("mysql")]
        [InlineData("sqlserver")]
        public async Task Connection_TestEndpoint_WithUnreachableServer_ReturnsOkFalse(string type)
        {
            await EnsureAuthAsync();

            var body = new JsonObject
            {
                ["type"] = type,
                ["server"] = "127.0.0.1",
                ["port"] = 1,
                ["username"] = "nobody",
                ["databaseName"] = "nowhere",
                ["password"] = "x",
                ["useSsh"] = false
            };

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections/test")
                {
                    Content = JsonContent.Create(body)
                }, _token));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonObject>();
            Assert.False(result.GetValue<bool>("ok"));
            Assert.NotNull(result["error"]);
        }

        [Fact]
        public async Task Connection_Status_WithUnreachableServer_ReturnsErrorStatus()
        {
            await EnsureAuthAsync();

            // create a real (but unreachable) connection
            var body = ConnectionBody("Unreachable");
            using var create = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(body)
                }, _token));
            create.EnsureSuccessStatusCode();
            var id = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            using var response = await _client.GetAsync($"/api/v1/connections/{id}/status");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("error", result.GetValue<string>("status"));
        }

        [Fact]
        public async Task Connection_WhenUserHasNoAccess_Returns404()
        {
            var admin = await TestingAuth.CreateUserAsync(_factory, "owner@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, admin);

            var body = ConnectionBody("Private");
            using var create = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(body)
                }, _token));
            create.EnsureSuccessStatusCode();
            var id = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            // second user in a different organisation: no access
            var outsider = await TestingAuth.CreateUserAsync(_factory, "outsider@example.com");
            using var outsiderClient = _factory.CreateDefaultClient();
            await TestingAuth.LoginAsync(outsiderClient, _factory, outsider);

            using var response = await outsiderClient.GetAsync($"/api/v1/connections/{id}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            using var list = await outsiderClient.GetAsync("/api/v1/connections");
            list.EnsureSuccessStatusCode();
            var arr = await list.Content.ReadFromJsonAsync<JsonArray>();
            Assert.DoesNotContain(arr, e => ((JsonObject)e).GetValue<int>("id") == id);
        }
    }
}
