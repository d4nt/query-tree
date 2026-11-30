using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using QueryTree.Api;
using QueryTree.Enums;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>Enum inputs accept names only; unusable saved definitions are a 422, not a 502/500.</summary>
    public class InputHardeningApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;
        private ApplicationUser _me;

        public InputHardeningApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task SignInAsync()
        {
            _me = await TestingAuth.CreateUserAsync(_factory, "hardening@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, _me);
        }

        [Theory]
        [InlineData("daily", true)]
        [InlineData("DAILY", true)]
        [InlineData(" weekly ", true)]
        [InlineData("1", false)]
        [InlineData("99", false)]
        [InlineData("-1", false)]
        [InlineData("daily,weekly", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void TryParseApiEnum_AcceptsNamesOnly(string value, bool ok)
        {
            Assert.Equal(ok, ApiConventions.TryParseApiEnum<FrequencyScheduled>(value, out _));
        }

        [Fact]
        public void ApiAccess_RejectsUndefinedValues()
        {
            Assert.True(ApiAccess.TryParse("reportBuilder", out var type));
            Assert.Equal(UserDatabaseTypes.ReportBuilder, type);
            Assert.False(ApiAccess.TryParse("2", out _));
            Assert.False(ApiAccess.TryParse("99", out _));
        }

        [Theory]
        [InlineData("1")]
        [InlineData("99")]
        public async Task CreateConnection_NumericType_Returns400(string type)
        {
            await SignInAsync();
            var body = new JsonObject
            {
                ["name"] = "db", ["type"] = type, ["server"] = "db.example.com", ["port"] = 5432,
                ["username"] = "u", ["databaseName"] = "db", ["password"] = "p", ["useSsh"] = false
            };

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections") { Content = JsonContent.Create(body) }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(0, _factory.WithDb(db => System.Linq.Queryable.Count(db.DatabaseConnections)));
        }

        private int AddQuery(string definition) => _factory.WithDb(db =>
        {
            var c = new DatabaseConnection
            {
                OrganisationId = _me.OrganisationId, Name = "db", Type = DatabaseType.PostgreSQL,
                Server = "db.invalid", Port = 5432, Username = "u", DatabaseName = "db", CreatedOn = DateTime.UtcNow
            };
            db.DatabaseConnections.Add(c);
            db.SaveChanges();
            var q = new Query { DatabaseConnectionID = c.DatabaseConnectionID, Name = "broken", QueryDefinition = definition, CreatedOn = DateTime.UtcNow };
            db.Queries.Add(q);
            db.SaveChanges();
            return q.QueryID;
        });

        [Theory]
        [InlineData(null)]
        [InlineData("not json")]
        [InlineData("[1,2,3]")]
        [InlineData("{\"Nodes\":[]}")]
        public async Task Results_UnusableDefinition_Returns422(string definition)
        {
            await SignInAsync();
            int queryId = AddQuery(definition);

            foreach (var path in new[] { $"/api/v1/queries/{queryId}/results", $"/api/v1/queries/{queryId}/export" })
            {
                using var response = await _client.GetAsync(path);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
                var body = await response.Content.ReadFromJsonAsync<JsonObject>();
                Assert.Equal("invalid_definition", body.GetValue<JsonObject>("error").GetValue<string>("code"));
            }
        }

        [Fact]
        public async Task Schedule_NumericFrequency_Returns400()
        {
            await SignInAsync();
            int queryId = AddQuery("{\"Nodes\":[],\"SelectedNodeId\":\"a\"}");

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{queryId}/schedule")
                {
                    Content = JsonContent.Create(new { frequency = "2", time = "06:00", recipients = "a@example.com" })
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }
}
