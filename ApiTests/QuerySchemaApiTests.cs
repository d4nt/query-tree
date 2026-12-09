using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QueryTree.Engine;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Versioned report definitions through the API (decision query-json-versioning): saves
    /// write the current SchemaVersion, reads serve it, stored unversioned reports run as
    /// version 1, and versions this QueryTree can't read are refused. The user's database is
    /// the SQLite stand-in from <see cref="SqlInjectionApiTests"/>.
    /// </summary>
    public class QuerySchemaApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private readonly SqliteTarget _target = new SqliteTarget();
        private string _token;

        public QuerySchemaApiTests()
        {
            _factory = new QueryTreeFactory(b => b.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbManager>();
                services.AddTransient<DbManager>(sp => new SqliteBackedDbManager(
                    _target,
                    sp.GetRequiredService<IPasswordManager>(),
                    sp.GetRequiredService<IMemoryCache>(),
                    sp.GetRequiredService<IConfiguration>(),
                    sp.GetRequiredService<ILoggerFactory>()));
            }));
            _target.Path = System.IO.Path.Combine(_factory.WorkDir, "userdb.sqlite");
            _target.Seed("Carol");
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            _factory.Dispose();
        }

        /// <summary>An SPA wizard report as saved before versioning (Builder/Wizard keys, no SchemaVersion).</summary>
        private const string UnversionedWizardReport =
            "{\"Builder\":\"wizard\",\"Wizard\":{\"table\":\"employees\",\"columns\":[{\"table\":\"employees\",\"column\":\"Name\"}]},"
            + "\"Nodes\":[{\"Id\":\"t1\",\"Type\":\"Data Table\",\"Table\":\"employees\",\"Name\":\"employees\",\"Left\":60,\"Top\":60},"
            + "{\"Id\":\"f1\",\"Type\":\"Filter\",\"Inputs\":[\"t1\"],\"FilterColumnIndex\":1,\"Operator\":\"DoesNotEqual\",\"FilterValue1\":\"Bob\",\"CaseSensitive\":false}],"
            + "\"SelectedNodeId\":\"f1\"}";

        [Fact]
        public async Task StoredUnversionedReport_RunsAsVersion1_AndIsServedAtTheCurrentVersion()
        {
            int connectionId = await SignInWithConnectionAsync();
            int queryId = StoreQuery(connectionId, UnversionedWizardReport);

            using (var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results"))
            {
                var text = await results.Content.ReadAsStringAsync();
                Assert.True(results.StatusCode == HttpStatusCode.OK, text);
                Assert.Equal(2, JsonNode.Parse(text)!["rows"]!.AsArray().Count);
            }
            using (var export = await _client.GetAsync($"/api/v1/queries/{queryId}/export"))
            {
                Assert.Equal(HttpStatusCode.OK, export.StatusCode);
            }

            var served = await DefinitionOf(queryId);
            Assert.Equal(QuerySchema.CurrentVersion, served[QuerySchema.VersionKey]!.GetValue<int>());
            Assert.Equal("wizard", (string)served["Builder"]!);
            Assert.Equal("employees", (string)served["Wizard"]!["table"]!);
            Assert.Equal("f1", (string)served["SelectedNodeId"]!);

            // read paths never rewrite the stored row
            Assert.Equal(UnversionedWizardReport, _factory.WithDb(db => db.Queries.Single().QueryDefinition));
        }

        [Fact]
        public async Task Save_WritesTheCurrentVersion_KeepingTheSpaKeys()
        {
            int connectionId = await SignInWithConnectionAsync();

            using var create = await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = connectionId, ["name"] = "r", ["queryDefinition"] = UnversionedWizardReport });
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            int queryId = (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            var stored = JsonNode.Parse(_factory.WithDb(db => db.Queries.Single().QueryDefinition))!.AsObject();
            Assert.Equal(QuerySchema.VersionKey, stored.First().Key);
            Assert.Equal(QuerySchema.CurrentVersion, stored[QuerySchema.VersionKey]!.GetValue<int>());
            var original = JsonNode.Parse(UnversionedWizardReport)!.AsObject();
            foreach (var kv in original)
                Assert.True(JsonNode.DeepEquals(kv.Value, stored[kv.Key]), kv.Key + " changed");

            // an update with a versioned definition (what the SPA sends) is stored at the current version too
            var versioned = (JsonObject)original.DeepClone();
            versioned[QuerySchema.VersionKey] = 1;
            using var update = await Send(HttpMethod.Put, $"/api/v1/queries/{queryId}",
                new JsonObject { ["name"] = "r", ["queryDefinition"] = versioned.ToJsonString() });
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            stored = JsonNode.Parse(_factory.WithDb(db => db.Queries.Single().QueryDefinition))!.AsObject();
            Assert.Equal(QuerySchema.CurrentVersion, stored[QuerySchema.VersionKey]!.GetValue<int>());

            using var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results");
            Assert.Equal(HttpStatusCode.OK, results.StatusCode);
        }

        [Theory]
        [InlineData("99")]
        [InlineData("0")]
        [InlineData("\"1\"")]
        public async Task Save_WithAVersionThisQueryTreeCantRead_Returns400(string version)
        {
            int connectionId = await SignInWithConnectionAsync();
            var definition = UnversionedWizardReport.Replace("{\"Builder\"", "{\"SchemaVersion\":" + version + ",\"Builder\"");

            using var create = await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = connectionId, ["name"] = "r", ["queryDefinition"] = definition });
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Equal("validation", await ErrorCode(create));
            Assert.Equal(0, _factory.WithDb(db => db.Queries.Count()));
        }

        [Fact]
        public async Task DuplicateKeyDefinition_IsRefusedOnSave_AndStoredRowIsServedRaw()
        {
            int connectionId = await SignInWithConnectionAsync();
            const string duplicate = "{\"Nodes\":[],\"Nodes\":[]}";

            using var create = await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = connectionId, ["name"] = "r", ["queryDefinition"] = duplicate });
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Equal("validation", await ErrorCode(create));

            int queryId = StoreQuery(connectionId, duplicate);
            using var list = await _client.GetAsync($"/api/v1/connections/{connectionId}/queries");
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var detail = await _client.GetAsync($"/api/v1/queries/{queryId}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            Assert.Equal(duplicate, (await detail.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("queryDefinition"));
            using var results = await _client.GetAsync($"/api/v1/queries/{queryId}/results");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, results.StatusCode);
        }

        [Fact]
        public async Task StoredReportFromANewerQueryTree_Returns422_AndIsServedUnchanged()
        {
            int connectionId = await SignInWithConnectionAsync();
            var definition = UnversionedWizardReport.Replace("{\"Builder\"", "{\"SchemaVersion\":99,\"Builder\"");
            int queryId = StoreQuery(connectionId, definition);

            foreach (var path in new[] { $"/api/v1/queries/{queryId}/results", $"/api/v1/queries/{queryId}/export" })
            {
                using var response = await _client.GetAsync(path);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
                var error = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
                Assert.Equal("invalid_definition", error.GetValue<string>("code"));
                Assert.Contains("newer version of QueryTree", error.GetValue<string>("message"));
            }

            using var detail = await _client.GetAsync($"/api/v1/queries/{queryId}");
            Assert.Equal(definition, (await detail.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("queryDefinition"));
        }

        [Fact]
        public async Task Preview_AcceptsTheCurrentVersion_AndRefusesANewerOne()
        {
            int connectionId = await SignInWithConnectionAsync();
            var nodes = JsonNode.Parse(UnversionedWizardReport)!["Nodes"]!;

            foreach (var version in new JsonNode[] { null, JsonValue.Create(QuerySchema.CurrentVersion) })
            {
                var body = new JsonObject { ["nodes"] = nodes.DeepClone(), ["nodeId"] = "f1" };
                if (version != null) body["schemaVersion"] = version;
                using var ok = await Send(HttpMethod.Post, $"/api/v1/connections/{connectionId}/preview", body);
                var text = await ok.Content.ReadAsStringAsync();
                Assert.True(ok.StatusCode == HttpStatusCode.OK, text);
                Assert.Equal(2, JsonNode.Parse(text)!["rows"]!.AsArray().Count);
            }

            using var newer = await Send(HttpMethod.Post, $"/api/v1/connections/{connectionId}/preview",
                new JsonObject { ["nodes"] = nodes.DeepClone(), ["nodeId"] = "f1", ["schemaVersion"] = QuerySchema.CurrentVersion + 1 });
            Assert.Equal(HttpStatusCode.BadRequest, newer.StatusCode);
            Assert.Equal("validation", await ErrorCode(newer));
        }

        // ------------------------------------------------------------------ helpers

        private async Task<int> SignInWithConnectionAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, $"schema-{Guid.NewGuid():N}@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);

            var body = new JsonObject
            {
                ["name"] = "Target", ["type"] = "mysql", ["server"] = "db.example.com", ["port"] = 3306,
                ["username"] = "u", ["databaseName"] = "sales", ["password"] = "p", ["useSsh"] = false
            };
            using var create = await Send(HttpMethod.Post, "/api/v1/connections", body);
            create.EnsureSuccessStatusCode();
            return (await create.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
        }

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonNode body) =>
            _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) }, _token));

        private int StoreQuery(int connectionId, string definition) => _factory.WithDb(db =>
        {
            var q = new Models.Query { DatabaseConnectionID = connectionId, Name = "stored", QueryDefinition = definition, CreatedOn = DateTime.UtcNow, LastEditedOn = DateTime.UtcNow };
            db.Queries.Add(q);
            db.SaveChanges();
            return q.QueryID;
        });

        private async Task<JsonObject> DefinitionOf(int queryId)
        {
            using var detail = await _client.GetAsync($"/api/v1/queries/{queryId}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            var text = (await detail.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("queryDefinition");
            return JsonNode.Parse(text)!.AsObject();
        }

        private static async Task<string> ErrorCode(HttpResponseMessage response) =>
            (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<string>("code");
    }
}
