using System;
using System.Collections.Concurrent;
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
using MimeKit;
using QueryTree.Managers;
using QueryTree.Services;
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
        private readonly SqliteTarget _target = new SqliteTarget();
        private readonly CapturingEmailSender _mail = new CapturingEmailSender();

        public ScheduleApiTests()
        {
            // The report emails run on the registered DbManager, so a SQLite file stands in for
            // the user's database (as in SqlInjectionApiTests) and the sent mail is captured.
            _factory = new QueryTreeFactory(b => b.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbManager>();
                services.AddTransient<DbManager>(sp => new SqliteBackedDbManager(
                    _target,
                    sp.GetRequiredService<IPasswordManager>(),
                    sp.GetRequiredService<IMemoryCache>(),
                    sp.GetRequiredService<IConfiguration>(),
                    sp.GetRequiredService<ILoggerFactory>()));
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(_mail);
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

        // ------------------------------------------------- reports that fail to run

        private const string WorkingReport = "{\"Nodes\":[{\"Id\":\"t1\",\"Type\":\"Data Table\",\"Table\":\"employees\"}],\"SelectedNodeId\":\"t1\"}";

        /// <summary>A Data Table on a table the database doesn't have: the Engine refuses it.</summary>
        private const string UnrunnableReport = "{\"Nodes\":[{\"Id\":\"t1\",\"Type\":\"Data Table\",\"Table\":\"no_such_table\"}],\"SelectedNodeId\":\"t1\"}";

        private void StoreDefinition(string definition)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<QueryTree.Models.ApplicationDbContext>();
            db.Queries.Single(x => x.QueryID == _queryId).QueryDefinition = definition;
            db.SaveChanges();
        }

        /// <summary>The user's database can't be reached (its file is in a folder that doesn't exist).</summary>
        private void MakeDatabaseUnreachable() =>
            _target.Path = System.IO.Path.Combine(_factory.WorkDir, "missing-folder", "userdb.sqlite");

        private Task<HttpResponseMessage> SendTestEmail() =>
            _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, $"/api/v1/queries/{_queryId}/schedule/test"), _token));

        private static async Task<string> ErrorCode(HttpResponseMessage response) =>
            (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error").GetValue<string>("code");

        private void RunScheduledJob(string recipients = "cto@example.com")
        {
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<IScheduledEmailManager>()
                .BuildScheduledEmail("Scheduled query", "http://x/reports/1", recipients, _queryId);
        }

        [Fact]
        public async Task TestEmail_WorkingReport_SendsTheResultsSpreadsheet()
        {
            await SeedAsync();
            StoreDefinition(WorkingReport);

            using var response = await SendTestEmail();

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var message = Assert.Single(_mail.Messages);
            Assert.Equal("sched-admin@example.com", message.To.Mailboxes.Single().Address);
            var attachment = Assert.Single(message.Attachments.OfType<MimePart>());
            Assert.Equal("Scheduled query.xlsx", attachment.FileName);
            Assert.Contains("scheduled report Scheduled query:", message.HtmlBody);
            Assert.Contains($"/reports/{_queryId}\"", message.HtmlBody);
            Assert.Contains($"/reports/{_queryId}", message.TextBody);
        }

        [Fact]
        public async Task TestEmail_DatabaseUnreachable_Returns502AndSendsNothing()
        {
            await SeedAsync();
            StoreDefinition(WorkingReport);
            MakeDatabaseUnreachable();

            using var response = await SendTestEmail();

            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
            Assert.Equal("upstream_error", await ErrorCode(response));
            Assert.Empty(_mail.Messages);
        }

        [Theory]
        [InlineData(UnrunnableReport)]
        [InlineData("{\"Nodes\":[]}")]
        [InlineData("not json")]
        [InlineData(null)]
        public async Task TestEmail_DefinitionThatCantRun_Returns422AndSendsNothing(string definition)
        {
            await SeedAsync();
            StoreDefinition(definition);

            using var response = await SendTestEmail();

            Assert.Equal((HttpStatusCode)422, response.StatusCode);
            Assert.Equal("invalid_definition", await ErrorCode(response));
            Assert.Empty(_mail.Messages);
        }

        [Fact]
        public async Task TestEmail_FailsLikeResults()
        {
            // The same report answers the same way on both routes.
            await SeedAsync();
            StoreDefinition(UnrunnableReport);

            using var results = await _client.GetAsync($"/api/v1/queries/{_queryId}/results");
            using var test = await SendTestEmail();

            Assert.Equal(results.StatusCode, test.StatusCode);
            Assert.Equal(await results.Content.ReadAsStringAsync(), await test.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task ScheduledJob_WorkingReport_EmailsTheRecipients()
        {
            await SeedAsync();
            StoreDefinition(WorkingReport);

            RunScheduledJob();

            var message = Assert.Single(_mail.Messages);
            Assert.Equal("cto@example.com", message.To.Mailboxes.Single().Address);
            Assert.Single(message.Attachments);
        }

        [Theory]
        [InlineData("cto@example.com, cfo@example.com")] // as the API saves them
        [InlineData("cto@example.com,cfo@example.com,")]
        public async Task ScheduledJob_SeveralRecipients_EmailsThemAll(string recipients)
        {
            await SeedAsync();
            StoreDefinition(WorkingReport);

            RunScheduledJob(recipients);

            var message = Assert.Single(_mail.Messages);
            Assert.Equal(new[] { "cto@example.com", "cfo@example.com" }, message.To.Mailboxes.Select(m => m.Address));
        }

        [Fact]
        public async Task ScheduledJob_DatabaseUnreachable_FailsTheRunAndSendsNothing()
        {
            await SeedAsync();
            StoreDefinition(WorkingReport);
            MakeDatabaseUnreachable();

            var ex = Assert.Throws<ReportRunException>(() => RunScheduledJob());
            Assert.IsNotType<ReportDefinitionException>(ex);
            Assert.Empty(_mail.Messages);

            // Hangfire's retry (the database may be back) must not be skipped as "already sent".
            Assert.True(_factory.Services.GetRequiredService<IEmailSenderService>().TrySetDelivered(_queryId));
        }

        [Fact]
        public async Task ScheduledJob_DefinitionThatCantRun_FailsTheRunAndSendsNothing()
        {
            await SeedAsync();
            StoreDefinition(UnrunnableReport);

            Assert.Throws<ReportDefinitionException>(() => RunScheduledJob());
            Assert.Empty(_mail.Messages);
        }

        private sealed class CapturingJobManager : Hangfire.IRecurringJobManager
        {
            public Hangfire.Common.Job? Job { get; private set; }
            public Hangfire.RecurringJobOptions? Options { get; private set; }
            public void AddOrUpdate(string recurringJobId, Hangfire.Common.Job job, string cronExpression, Hangfire.RecurringJobOptions options) { Job = job; Options = options; }
            public void Trigger(string recurringJobId) { }
            public void RemoveIfExists(string recurringJobId) { }
        }

        [Fact]
        public void ScheduledJob_IsNotRetried_WhenTheDefinitionCantRun()
        {
            // Build the job exactly as ScheduleManager.AddOrUpdateJob does, from the concrete manager.
            var email = (IScheduledEmailManager)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ScheduledEmailManager));
            var jobs = new CapturingJobManager();
            var schedule = new QueryTree.Models.ScheduledReport
            {
                ScheduleID = 1,
                Query = new QueryTree.Models.Query { QueryID = 1, Name = "q" },
                Recipients = "a@example.com",
                FrequencyScheduled = QueryTree.Enums.FrequencyScheduled.Daily,
                Time = new TimeSpan(8, 0, 0),
            };
            new ScheduleManager(email, jobs).AddOrUpdateJob(schedule, "http://x/reports/1");

            // Schedules run in UTC explicitly, not in whatever zone the server happens to be in.
            Assert.Equal(TimeZoneInfo.Utc, jobs.Options!.TimeZone);

            // Constructing the attribute touches Hangfire's process-wide log provider, which may belong
            // to another (disposed) test host: reset it first.
            Hangfire.Logging.LogProvider.SetCurrentLogProvider(null);
            var filters = new Hangfire.Common.JobFilterAttributeFilterProvider().GetFilters(jobs.Job!);
            var retry = Assert.Single(filters.Select(f => f.Instance).OfType<Hangfire.AutomaticRetryAttribute>());
            Assert.Equal(new[] { typeof(ReportDefinitionException) }, retry.ExceptOn);
            // Attempts is left at Hangfire's default, so database failures are still retried.
            Assert.Equal(10, retry.Attempts);
        }

        private sealed class CapturingEmailSender : IEmailSender
        {
            public ConcurrentQueue<MimeMessage> Messages { get; } = new ConcurrentQueue<MimeMessage>();
            public void SendMail(MimeMessage message) => Messages.Enqueue(message);
            public void SendMail(string to, string subject, string body) => Messages.Enqueue(new MimeMessage { Subject = subject });
        }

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
