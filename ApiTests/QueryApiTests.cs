using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    public class QueryApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;
        private int _connectionId;

        public QueryApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task SeedConnectionAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "query-admin@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);

            var body = new JsonObject
            {
                ["name"] = "Seed DB",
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
                    Content = JsonContent.Create(body)
                }, _token));
            create.EnsureSuccessStatusCode();
            _connectionId = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
        }

        [Fact]
        public async Task Query_Crud_RoundTrip()
        {
            await SeedConnectionAsync();

            // create
            var createBody = new JsonObject
            {
                ["connectionId"] = _connectionId,
                ["name"] = "Monthly revenue",
                ["description"] = "revenue by month",
                ["queryDefinition"] = "{\"Nodes\":[],\"SelectedNodeId\":\"n1\"}"
            };
            using var create = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/queries")
                {
                    Content = JsonContent.Create(createBody)
                }, _token));
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            var created = await create.Content.ReadFromJsonAsync<JsonObject>();
            var queryId = created.GetValue<int>("id");
            Assert.Equal("Monthly revenue", created.GetValue<string>("name"));
            Assert.Equal("query-admin@example.com", created.GetValue<string>("createdByEmail"));

            // list under connection
            using (var list = await _client.GetAsync($"/api/v1/connections/{_connectionId}/queries"))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                var arr = await list.Content.ReadFromJsonAsync<JsonArray>();
                Assert.Contains(arr, e => ((JsonObject)e).GetValue<int>("id") == queryId);
            }

            // detail
            using (var detail = await _client.GetAsync($"/api/v1/queries/{queryId}"))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                var body = await detail.Content.ReadFromJsonAsync<JsonObject>();
                Assert.Equal("Monthly revenue", body.GetValue<string>("name"));
                Assert.NotNull(body["queryDefinition"]);
            }

            // update
            var updateBody = new JsonObject
            {
                ["name"] = "Monthly revenue v2",
                ["description"] = "updated",
                ["queryDefinition"] = "{\"Nodes\":[],\"SelectedNodeId\":\"n2\"}"
            };
            using var update = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{queryId}")
                {
                    Content = JsonContent.Create(updateBody)
                }, _token));
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            var updated = await update.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("Monthly revenue v2", updated.GetValue<string>("name"));

            // delete
            using var del = await _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/queries/{queryId}"), _token));
            Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);

            using var gone = await _client.GetAsync($"/api/v1/queries/{queryId}");
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }

        [Fact]
        public async Task Query_Results_WithUnrunnableDefinition_Returns502UpstreamError()
        {
            await SeedConnectionAsync();

            // a definition that points at a table that doesn't exist on an unreachable server
            var badDef = "{\"Nodes\":[{\"Id\":\"n1\",\"Type\":\"Data Table\",\"Table\":\"missing_table\"}],\"SelectedNodeId\":\"n1\"}";
            var createBody = new JsonObject
            {
                ["connectionId"] = _connectionId,
                ["name"] = "Broken",
                ["queryDefinition"] = badDef
            };
            using var create = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/queries")
                {
                    Content = JsonContent.Create(createBody)
                }, _token));
            create.EnsureSuccessStatusCode();
            var queryId = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            using var response = await _client.GetAsync($"/api/v1/queries/{queryId}/results?start=0&length=10");
            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);

            var body = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("upstream_error", body.GetValue<string>("code"));
            Assert.NotNull(body["message"]);
        }

        [Fact]
        public async Task Query_Create_WithoutName_Returns400()
        {
            await SeedConnectionAsync();

            var createBody = new JsonObject
            {
                ["connectionId"] = _connectionId,
                ["name"] = ""
            };
            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/queries")
                {
                    Content = JsonContent.Create(createBody)
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", body.GetValue<string>("code"));
        }
    }
}
