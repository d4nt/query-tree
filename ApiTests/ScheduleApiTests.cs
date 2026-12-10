using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace QueryTree.ApiTests
{
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class ScheduleApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;
        private int _queryId;

        public ScheduleApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public void ScheduledEmailGuard_IsShared_SoAJobSeveralWorkersPickUpSendsOnce()
        {
            // Hangfire.SQLite can hand one job to several workers; each resolves its own
            // ScheduledEmailManager, so the "just sent" guard must be one instance per process.
            var first = _factory.Services.GetRequiredService<QueryTree.Services.IEmailSenderService>();
            using var scope = _factory.Services.CreateScope();
            var second = scope.ServiceProvider.GetRequiredService<QueryTree.Services.IEmailSenderService>();
            Assert.True(first.TrySetDelivered(42));
            Assert.False(second.TrySetDelivered(42));
        }

        [Fact]
        public async Task ScheduledEmailGuard_FailedSend_DoesNotSuppressTheRetry()
        {
            await SeedAsync();
            using (var scope = _factory.Services.CreateScope())
            {
                // A definition the engine can't read: the send throws.
                var db = scope.ServiceProvider.GetRequiredService<QueryTree.Models.ApplicationDbContext>();
                var q = db.Queries.Single(x => x.QueryID == _queryId);
                q.QueryDefinition = new JsonObject { ["Nodes"] = new JsonArray() }.ToJsonString();
                db.SaveChanges();
            }

            using var run = _factory.Services.CreateScope();
            var mgr = run.ServiceProvider.GetRequiredService<QueryTree.Managers.IScheduledEmailManager>();
            Assert.ThrowsAny<Exception>(() => mgr.BuildScheduledEmail("q", "http://x/reports/1", "a@example.com", _queryId));

            // Hangfire's retry seconds later must be attempted, not skipped as "already sent".
            var guard = _factory.Services.GetRequiredService<QueryTree.Services.IEmailSenderService>();
            Assert.True(guard.TrySetDelivered(_queryId));
        }

        private async Task SeedAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "sched-admin@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);

            var conn = new JsonObject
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
            using var createConn = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(conn)
                }, _token));
            createConn.EnsureSuccessStatusCode();
            var connId = (await createConn.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            var query = new JsonObject
            {
                ["connectionId"] = connId,
                ["name"] = "Scheduled query"
            };
            using var createQuery = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/queries")
                {
                    Content = JsonContent.Create(query)
                }, _token));
            createQuery.EnsureSuccessStatusCode();
            _queryId = (await createQuery.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
        }

        private JsonObject ScheduleBody(string frequency = "weekly")
        {
            return new JsonObject
            {
                ["frequency"] = frequency,
                ["time"] = "08:30",
                ["dayOfWeek"] = "Monday",
                ["recipients"] = "cto@example.com, cfo@example.com"
            };
        }

        [Fact]
        public async Task Schedule_PutThenGet_RoundTrip()
        {
            await SeedAsync();

            // nothing scheduled yet
            using (var none = await _client.GetAsync($"/api/v1/queries/{_queryId}/schedule"))
            {
                Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
            }

            // schedule
            using var put = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{_queryId}/schedule")
                {
                    Content = JsonContent.Create(ScheduleBody("weekly"))
                }, _token));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var body = await put.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("weekly", body.GetValue<string>("frequency"));
            Assert.Equal("08:30", body.GetValue<string>("time"));
            Assert.Equal("monday", body.GetValue<string>("dayOfWeek"));
            Assert.Equal("cto@example.com, cfo@example.com", body.GetValue<string>("recipients"));

            // read back
            using var get = await _client.GetAsync($"/api/v1/queries/{_queryId}/schedule");
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            var read = await get.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("weekly", read.GetValue<string>("frequency"));

            // remove
            using var remove = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{_queryId}/schedule")
                {
                    Content = JsonContent.Create(new JsonObject { ["frequency"] = "none" })
                }, _token));
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

            using var gone = await _client.GetAsync($"/api/v1/queries/{_queryId}/schedule");
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }

        [Fact]
        public async Task Schedule_PutWithInvalidTime_Returns400()
        {
            await SeedAsync();

            var body = ScheduleBody("daily");
            body["time"] = "25:99";

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{_queryId}/schedule")
                {
                    Content = JsonContent.Create(body)
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var err = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", err.GetValue<string>("code"));
            Assert.NotNull(err.GetValue<JsonObject>("details")["time"]);
        }

        [Fact]
        public async Task Schedule_PutMonthlyWithoutDay_Returns400()
        {
            await SeedAsync();

            var body = ScheduleBody("monthly");
            body.Remove("dayOfWeek");

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{_queryId}/schedule")
                {
                    Content = JsonContent.Create(body)
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Schedule_PutWithBadRecipients_Returns400()
        {
            await SeedAsync();

            var body = ScheduleBody("daily");
            body["recipients"] = "not-an-email";

            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, $"/api/v1/queries/{_queryId}/schedule")
                {
                    Content = JsonContent.Create(body)
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var err = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", err.GetValue<string>("code"));
        }
    }
}
