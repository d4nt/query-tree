using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Hangfire;
using Hangfire.Storage;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// A new install on the SQL Server data store (task new-install-on-the-sql-server-data-store,
    /// docs/customizing.md): the app starts with <c>Customization:DataStore=MSSqlServer</c> on an
    /// <b>empty</b> database, creates its schema from the SQL Server migrations
    /// (<c>Web/Migrations/SqlServer</c>) with SQL Server column types, and then works end to end
    /// through the real API: register, connect a database (the compose SQL Server's sample sales
    /// database, <c>docker/seed/mssql</c>), save and run a report, schedule it (Hangfire's SQL
    /// Server storage, created on the same database), and start again on the same database. Each
    /// test creates its own database (with the server's default collation and with a
    /// case-sensitive one) and drops it afterwards.
    ///
    /// Skipped unless <c>QUERYTREE_LIVE_DB_TESTS</c> selects it (<c>1</c> / <c>all</c>,
    /// <c>sqlserver</c> or <c>sqlserver-datastore</c>). Run it with
    /// <c>docker/live-db-tests.sh sqlserver-datastore</c> (see docs/dev.md).
    /// </summary>
    [Trait("Category", "LiveDatabase")]
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class SqlServerDataStoreApiTests : IDisposable
    {
        public const string Target = "sqlserver-datastore";

        public static IEnumerable<object[]> Collations() => LegacySqlServerUpgradeApiTests.Collations();

        private readonly string _database = "qt_new_" + Guid.NewGuid().ToString("N")[..12];
        private readonly string _keyFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "querytree_api_tests", "qt_new_keys_" + Guid.NewGuid().ToString("N"));
        private QueryTreeFactory _factory;

        public void Dispose()
        {
            _factory?.Dispose();
            try { if (System.IO.Directory.Exists(_keyFolder)) System.IO.Directory.Delete(_keyFolder, recursive: true); }
            catch { /* best effort cleanup */ }
            SqlConnection.ClearAllPools();
            try
            {
                Execute(ConnectionString("master"), $"IF DB_ID(N'{_database}') IS NOT NULL BEGIN ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; END");
            }
            catch { /* best effort cleanup */ }
        }

        // ------------------------------------------------------------------ setup

        private static string Env(string name, string fallback) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

        private static string ConnectionString(string database) => new SqlConnectionStringBuilder
        {
            DataSource = $"{Env("QUERYTREE_LIVE_DB_HOST", "localhost")},{Env("QUERYTREE_LIVE_MSSQL_PORT", "1433")}",
            InitialCatalog = database,
            UserID = "sa",
            Password = "QueryTree!dev",
            TrustServerCertificate = true,
        }.ConnectionString;

        private string AppDb() => ConnectionString(_database);

        private static void Execute(string connectionString, string sql)
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private List<(string Table, string Column, string Type)> Columns()
        {
            var columns = new List<(string, string, string)>();
            using var connection = new SqlConnection(AppDb());
            connection.Open();
            using var command = new SqlCommand("SELECT TABLE_SCHEMA + '.' + TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read()) columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            return columns;
        }

        /// <summary>
        /// The app on the test's database (a new instance each call, sharing one password key file
        /// so a restarted app reads the secrets the first one stored); it starts on first use of
        /// its services.
        /// </summary>
        private QueryTreeFactory Start()
        {
            _factory?.Dispose();
            _factory = new QueryTreeFactory(b =>
            {
                b.UseSetting("Customization:DataStore", "MSSqlServer");
                b.UseSetting("ConnectionStrings:DefaultConnection", AppDb());
                b.UseSetting("Passwords:Keyfile", System.IO.Path.Combine(_keyFolder, "test.key"));
            });
            System.IO.Directory.CreateDirectory(_keyFolder);
            return _factory;
        }

        private void CreateEmptyDatabase(string collation) =>
            Execute(ConnectionString("master"), $"CREATE DATABASE [{_database}]" + (collation.Length > 0 ? $" COLLATE {collation}" : ""));

        // ------------------------------------------------------------------ tests

        [LiveSqlServerTheory(Target)]
        [MemberData(nameof(Collations))]
        public void Startup_CreatesTheSchema_WithSqlServerTypes(string collation)
        {
            CreateEmptyDatabase(collation);
            var factory = Start();
            factory.WithDb(db =>
            {
                Assert.IsType<SqlServerApplicationDbContext>(db);
                Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
                Assert.False(db.Database.HasPendingModelChanges());
                return 0;
            });
            _ = factory.Services.GetRequiredService<JobStorage>(); // Hangfire.SqlServer creates its tables

            var columns = Columns();
            var app = columns.Where(c => c.Table.StartsWith("dbo.", StringComparison.Ordinal)).ToList();
            // Every column the model maps, under exactly the model's names.
            using (var db = SqlServerApplicationDbContext.Create(AppDb()))
            {
                var names = app.Select(c => c.Table[4..] + "." + c.Column).ToHashSet(StringComparer.Ordinal);
                var missing = db.Model.GetEntityTypes()
                    .SelectMany(e => e.GetProperties().Select(p => e.GetTableName() + "." + p.GetColumnName()))
                    .Where(c => !names.Contains(c)).ToList();
                Assert.Empty(missing);
            }
            // SQL Server types only (nothing SQLite-typed, no deprecated text/ntext), in the app's
            // tables and in Hangfire's.
            var allowed = new[] { "nvarchar", "int", "bigint", "bit", "datetime2", "datetimeoffset", "time", "datetime", "varchar", "nchar", "smallint", "tinyint", "uniqueidentifier", "varbinary", "float" };
            Assert.Empty(columns.Where(c => !allowed.Contains(c.Type)).Select(c => $"{c.Table}.{c.Column} {c.Type}"));
            Assert.Empty(columns.Where(c => c.Type is "text" or "ntext").Select(c => $"{c.Table}.{c.Column}"));
            string Type(string table, string column) => app.Single(c => c.Table == "dbo." + table && c.Column == column).Type;
            Assert.Equal("nvarchar", Type("AspNetUsers", "Id"));
            Assert.Equal("int", Type("Queries", "QueryID"));
            Assert.Equal("bit", Type("DatabaseConnections", "UseSsh"));
            Assert.Equal("datetime2", Type("Queries", "CreatedOn"));
            Assert.Equal("nvarchar", Type("DatabaseConnections", "SshHostKeyFingerprint"));
            Assert.Equal("nvarchar", Type("DatabaseConnections", "Account"));
            Assert.Contains(columns, c => c.Table == "HangFire.Job");
        }

        [LiveSqlServerTheory(Target)]
        [MemberData(nameof(Collations))]
        public async Task NewInstall_RegisterConnectSaveAndSchedule_ThenRestart(string collation)
        {
            CreateEmptyDatabase(collation);
            var factory = Start();
            var client = factory.CreateDefaultClient();

            // Register through the API (anonymous anti-forgery pair), then sign in as that user.
            const string email = "first.user@example.com";
            using (var af = await client.GetAsync("/api/v1/antiforgery"))
            {
                var token0 = (await af.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("token");
                var cookie0 = af.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0];
                var register = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
                {
                    Content = JsonContent.Create(new { firstName = "First", lastName = "User", organisationName = "First Org", email, password = TestingAuth.Password })
                };
                register.Headers.Add("X-XSRF-TOKEN", token0);
                register.Headers.Add("Cookie", cookie0);
                using var registered = await client.SendAsync(register);
                Assert.True(registered.StatusCode == HttpStatusCode.NoContent, await registered.Content.ReadAsStringAsync());
            }
            var token = await TestingAuth.LoginAsync(client, factory, new ApplicationUser { Email = email });

            Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonNode body) =>
                client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) }, token));

            static async Task<JsonNode> Ok(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
            {
                var text = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == expected, $"expected {(int)expected}, got {(int)response.StatusCode}: {text}");
                return JsonNode.Parse(text);
            }

            // Connect the sample sales database on the same server.
            int connectionId;
            using (var create = await Send(HttpMethod.Post, "/api/v1/connections", new JsonObject
            {
                ["name"] = "Sales", ["type"] = "sqlserver",
                ["server"] = Env("QUERYTREE_LIVE_DB_HOST", "localhost"),
                ["port"] = int.Parse(Env("QUERYTREE_LIVE_MSSQL_PORT", "1433"), CultureInfo.InvariantCulture),
                ["username"] = "sa", ["password"] = "QueryTree!dev", ["databaseName"] = "querytree", ["useSsh"] = false
            }))
                connectionId = (await Ok(create, HttpStatusCode.Created)).GetValue<int>("id");
            using (var status = await client.GetAsync($"/api/v1/connections/{connectionId}/status"))
                Assert.Equal("ok", (await Ok(status)).GetValue<string>("status"));

            JsonArray tables;
            using (var response = await client.GetAsync($"/api/v1/connections/{connectionId}/tables"))
                tables = (JsonArray)await Ok(response);
            var orderColumns = tables.Single(t => t.GetValue<string>("name") == "orders")
                .GetValue<JsonArray>("columns").Select(c => c.GetValue<string>("name")).ToList();

            // Save a report (shipped orders) and run it.
            var definition = new JsonObject
            {
                ["Nodes"] = new JsonArray(
                    new JsonObject { ["Id"] = "ord", ["Type"] = "Data Table", ["Table"] = "orders" },
                    new JsonObject
                    {
                        ["Id"] = "flt", ["Type"] = "Filter", ["Inputs"] = new JsonArray("ord"),
                        ["FilterColumnIndex"] = orderColumns.IndexOf("status"), ["Operator"] = "EqualTo", ["FilterValue1"] = "Shipped"
                    }),
                ["SelectedNodeId"] = "flt"
            }.ToJsonString();
            int queryId;
            using (var save = await Send(HttpMethod.Post, "/api/v1/queries",
                new JsonObject { ["connectionId"] = connectionId, ["name"] = "Shipped orders", ["queryDefinition"] = definition }))
                queryId = (await Ok(save, HttpStatusCode.Created)).GetValue<int>("id");

            // docker/seed: order g (1..240) is Cancelled when g % 11 == 0, else Pending when g % 5 == 0, else Shipped.
            long shipped = Enumerable.Range(1, 240).Count(g => g % 11 != 0 && g % 5 != 0);
            using (var results = await client.GetAsync($"/api/v1/queries/{queryId}/results?start=0&length=10"))
                Assert.Equal(shipped, (await Ok(results)).GetValue<long>("rowCount"));

            // Schedule it: the schedule row and its Hangfire recurring job, in SQL Server.
            using (var put = await Send(HttpMethod.Put, $"/api/v1/queries/{queryId}/schedule", new JsonObject
            {
                ["frequency"] = "weekly", ["time"] = "08:30", ["dayOfWeek"] = "Monday", ["recipients"] = "cto@example.com"
            }))
                Assert.Equal("weekly", (await Ok(put)).GetValue<string>("frequency"));
            var storage = factory.Services.GetRequiredService<JobStorage>();
            Assert.Equal("Hangfire.SqlServer.SqlServerStorage", storage.GetType().FullName);
            using (var connection = storage.GetConnection())
            {
                var job = connection.GetRecurringJobs(new[] { queryId.ToString(CultureInfo.InvariantCulture) }).Single();
                Assert.Null(job.LoadException);
                Assert.Equal("30 8 * * 1", job.Cron);
            }

            // A second start on the same database: nothing to migrate, everything still there.
            factory = Start();
            factory.WithDb(db =>
            {
                Assert.Empty(db.Database.GetPendingMigrations());
                Assert.Equal(email, db.ApplicationUsers.Single().Email);
                Assert.Equal("First Org", db.Organisations.Single().OrganisationName);
                Assert.Equal("Shipped orders", db.Queries.Single().Name);
                Assert.Equal(new TimeSpan(8, 30, 0), db.ScheduledReports.Single().Time);
                return 0;
            });
            client = factory.CreateDefaultClient();
            await TestingAuth.LoginAsync(client, factory, new ApplicationUser { Email = email });
            using (var schedule = await client.GetAsync($"/api/v1/queries/{queryId}/schedule"))
                Assert.Equal("08:30", (await Ok(schedule)).GetValue<string>("time"));
            using (var results = await client.GetAsync($"/api/v1/queries/{queryId}/results?start=0&length=10"))
                Assert.Equal(shipped, (await Ok(results)).GetValue<long>("rowCount"));
        }
    }
}
