using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using MimeKit;
using QueryTree.Engine;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// <see cref="LegacyUpgradeApiTests"/> on SQL Server (task legacy-upgrade-sql-server-check,
    /// docs/upgrading.md): the app starts with <c>Customization:DataStore=MSSqlServer</c> on the
    /// database the last legacy release left behind (Fixtures/legacy-sqlserver.sql: the legacy EF
    /// migrations as EF Core 6 scripts them for SQL Server, plus Hangfire.SqlServer 1.7.32's
    /// schema), once in a database with the server's default collation and once with a
    /// case-sensitive one. Each test creates its own database on the live server and drops it
    /// afterwards. The user's database is the SQLite stand-in from <see cref="SqlInjectionApiTests"/>.
    ///
    /// Skipped unless <c>QUERYTREE_LIVE_DB_TESTS</c> selects it (<c>1</c> / <c>all</c>,
    /// <c>sqlserver</c> or <c>sqlserver-legacy</c>); it uses the compose SQL Server
    /// (<c>QUERYTREE_LIVE_DB_HOST</c>, <c>QUERYTREE_LIVE_MSSQL_PORT</c>, user <c>sa</c>). Run it
    /// with <c>docker/live-db-tests.sh sqlserver-legacy</c> (see docs/dev.md).
    /// </summary>
    [Trait("Category", "LiveDatabase")]
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class LegacySqlServerUpgradeApiTests : IDisposable
    {
        /// <summary>The server's default collation (SQL_Latin1_General_CP1_CI_AS in the image) and a case-sensitive one.</summary>
        public const string DefaultCollation = "", CaseSensitive = "Latin1_General_CS_AS";

        public static IEnumerable<object[]> Collations() => new[] { new object[] { DefaultCollation }, new object[] { CaseSensitive } };

        private readonly string _database = "qt_legacy_" + Guid.NewGuid().ToString("N")[..12];
        private readonly SqliteTarget _target = new SqliteTarget();
        private readonly CapturingEmailSender _mail = new CapturingEmailSender();
        private QueryTreeFactory _factory;

        public void Dispose()
        {
            _factory?.Dispose();
            SqliteConnection.ClearAllPools();
            SqlConnection.ClearAllPools();
            try
            {
                Execute(Master(), $"IF DB_ID(N'{_database}') IS NOT NULL BEGIN ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; END");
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

        private static string Master() => ConnectionString("master");
        private string AppDb() => ConnectionString(_database);

        private static void Execute(string connectionString, string sql)
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private T Scalar<T>(string sql)
        {
            using var connection = new SqlConnection(AppDb());
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            return (T)command.ExecuteScalar();
        }

        /// <summary>Creates the legacy database (the fixture's batches, split on GO lines, on one connection).</summary>
        private void CreateLegacyDatabase(string collation)
        {
            Execute(Master(), $"CREATE DATABASE [{_database}]" + (collation.Length > 0 ? $" COLLATE {collation}" : ""));
            var script = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-sqlserver.sql"));
            using var connection = new SqlConnection(AppDb());
            connection.Open();
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline).Where(b => b.Trim().Length > 0))
            {
                using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
                command.ExecuteNonQuery();
            }
        }

        /// <summary>The legacy database with the legacy key file; the host starts on first use of <c>_factory.Services</c>.</summary>
        private void Arrange(string collation, bool runHangfire = false, Action<string> beforeStart = null)
        {
            CreateLegacyDatabase(collation);
            beforeStart?.Invoke(AppDb());
            _factory = new QueryTreeFactory(b =>
            {
                b.UseSetting("Customization:DataStore", "MSSqlServer");
                b.UseSetting("ConnectionStrings:DefaultConnection", AppDb());
                b.UseSetting("RunHangfire", runHangfire ? "true" : "false");
                b.UseSetting("Email:SenderAddress", "querytree@legacy.example.com");
                b.ConfigureTestServices(services =>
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
                });
            });
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(_factory.WorkDir, "test.key"), LegacyUpgradeApiTests.LegacyKey);
            _target.Path = System.IO.Path.Combine(_factory.WorkDir, "userdb.sqlite");
            _target.Seed("Carol");
        }

        private ApplicationDbContext OpenContext() => SqlServerApplicationDbContext.Create(AppDb());

        // ------------------------------------------------------------------ schema

        [LiveSqlServerTheory]
        [MemberData(nameof(Collations))]
        public void Startup_BridgesTheLegacySchema_AndKeepsEveryRow(string collation)
        {
            Arrange(collation);
            Assert.Equal(collation.Length > 0 ? collation : Scalar<string>("SELECT CONVERT(nvarchar(128), SERVERPROPERTY('Collation'))"),
                Scalar<string>("SELECT CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(), 'Collation'))"));
            _ = _factory.Services; // starts the host: bridge + Migrate()

            _factory.WithDb(db =>
            {
                var applied = db.Database.GetAppliedMigrations().ToList();
                Assert.Equal(LegacySchemaUpgrade.LegacyMigrations.Concat(db.Database.GetMigrations()), applied);
                Assert.Empty(db.Database.GetPendingMigrations());
                Assert.False(LegacySchemaUpgrade.BridgeIfLegacy(db)); // idempotent: already bridged

                Assert.Equal(2, db.Organisations.Count());
                Assert.Equal(2, db.ApplicationUsers.Count());
                Assert.Single(db.SshKeyFiles.ToList());
                var connection = db.DatabaseConnections.Single();
                Assert.Equal("bastion.legacy.example.com", connection.SshServer);
                Assert.True(connection.UseSsh);
                Assert.Null(connection.SshHostKeyFingerprint);
                Assert.Equal(2, db.Queries.Count());
                Assert.Equal(3, db.Secrets.Count());
                Assert.Single(db.OrganisationInvites.ToList());
                Assert.Equal(new TimeSpan(8, 30, 0), db.ScheduledReports.Single().Time);
                // Read through the model's CreatedByID (the legacy column is CreatedById).
                var access = db.UserDatabaseConnections.OrderBy(u => u.UserDatabaseConnectionID).ToList();
                Assert.Equal(2, access.Count);
                Assert.All(access, a => Assert.Equal("3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37", a.CreatedByID));
                Assert.Equal(UserDatabaseTypes.ReportViewer, access[0].Type);
                Assert.Equal("pending@legacy.example.com", access[1].InviteEmail);

                // The column added by the later SshHostKeyFingerprint migration takes a value.
                connection.SshHostKeyFingerprint = "SHA256:legacy-upgrade-test";
                return 0;
            });
            Assert.Equal("SHA256:legacy-upgrade-test", _factory.WithDb(db => db.DatabaseConnections.Single().SshHostKeyFingerprint));
            Assert.Equal("nvarchar", Scalar<string>(
                "SELECT DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'DatabaseConnections' AND COLUMN_NAME = 'SshHostKeyFingerprint'"));

            // Every table and column the model maps exists under exactly the model's name (what a
            // case-sensitive collation needs), and so do the renamed index and foreign key.
            var columns = new HashSet<string>(StringComparer.Ordinal);
            using (var connection = new SqlConnection(AppDb()))
            {
                connection.Open();
                using var command = new SqlCommand("SELECT TABLE_NAME + '.' + COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS", connection);
                using var reader = command.ExecuteReader();
                while (reader.Read()) columns.Add(reader.GetString(0));
            }
            using (var db = OpenContext())
            {
                var missing = db.Model.GetEntityTypes()
                    .SelectMany(e => e.GetProperties().Select(p => e.GetTableName() + "." + p.GetColumnName()))
                    .Where(c => !columns.Contains(c)).ToList();
                Assert.Empty(missing);
            }
            Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM sys.indexes WHERE name COLLATE Latin1_General_BIN2 = N'IX_UserDatabaseConnections_CreatedByID'"));
            Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE name COLLATE Latin1_General_BIN2 = N'FK_UserDatabaseConnections_AspNetUsers_CreatedByID'"));
        }

        [LiveSqlServerTheory]
        [MemberData(nameof(Collations))]
        public void Startup_AcceptsACreatedByIdColumnRenamedByHand(string collation)
        {
            // What docs/upgrading.md told admins with a case-sensitive collation to do before upgrading.
            Arrange(collation, beforeStart: cs => Execute(cs, "EXEC sp_rename 'dbo.UserDatabaseConnections.CreatedById', 'CreatedByID', 'COLUMN'"));
            Assert.Equal(2, _factory.WithDb(db => db.UserDatabaseConnections.Count(u => u.CreatedByID != null)));
            Assert.Equal(LegacySchemaUpgrade.LegacyMigrations.Count + 2, _factory.WithDb(db => db.Database.GetAppliedMigrations().Count()));
        }

        // ------------------------------------------------------------------ data

        [LiveSqlServerTheory]
        [MemberData(nameof(Collations))]
        public async Task LegacyUsers_SignIn_AndLegacyReportsLoadAndRun(string collation)
        {
            Arrange(collation);
            var client = _factory.CreateDefaultClient();
            await SignInAsync(client, LegacyUpgradeApiTests.OwnerEmail);

            using (var list = await client.GetAsync("/api/v1/connections/1/queries"))
            {
                var text = await list.Content.ReadAsStringAsync();
                Assert.True(list.StatusCode == HttpStatusCode.OK, text);
                Assert.Contains("Legacy employees", text);
                Assert.Contains("Legacy wizard count", text);
            }
            using (var detail = await client.GetAsync("/api/v1/queries/1"))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                var definition = JsonNode.Parse((await detail.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("queryDefinition"))!;
                Assert.Equal(QuerySchema.CurrentVersion, definition[QuerySchema.VersionKey]!.GetValue<int>());
                Assert.Equal(3, definition["Nodes"]!.AsArray().Count);
            }
            Assert.Equal(new[] { "Alice", "Carol" }, (await RowsAsync(client, 1)).Select(r => (string)r!.AsArray()[1]!).ToArray());
            Assert.Equal(3, (await RowsAsync(client, 2)).Single()!.AsArray()[0]!.GetValue<long>());

            // The member given view access by the legacy Users tab (UserDatabaseConnections) still has it.
            var viewer = _factory.CreateDefaultClient();
            var legacyHash = _factory.WithDb(db => db.ApplicationUsers.Single(u => u.Email == LegacyUpgradeApiTests.ViewerEmail).PasswordHash);
            await SignInAsync(viewer, LegacyUpgradeApiTests.ViewerEmail);
            Assert.Equal(2, (await RowsAsync(viewer, 1)).Count);
            Assert.NotEqual(legacyHash, _factory.WithDb(db => db.ApplicationUsers.Single(u => u.Email == LegacyUpgradeApiTests.ViewerEmail).PasswordHash));
        }

        [LiveSqlServerTheory]
        [MemberData(nameof(Collations))]
        public void LegacyAesCbcSecrets_DecryptWithTheLegacyKeyFile(string collation)
        {
            Arrange(collation);
            using var scope = _factory.Services.CreateScope();
            var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
            Assert.Equal("db-pass-ÆØÅ-1", passwords.GetSecret(SecretKeys.DatabasePassword(1)));
            Assert.Equal("ssh-pass-2", passwords.GetSecret(SecretKeys.SshPassword(1)));
            Assert.StartsWith("-----BEGIN RSA PRIVATE KEY-----", passwords.GetSecret(SecretKeys.SshKeyFile(1)));
            passwords.SetSecret(SecretKeys.DatabasePassword(1), "rotated");
            Assert.Equal("rotated", passwords.GetSecret(SecretKeys.DatabasePassword(1)));
            Assert.Equal("ssh-pass-2", passwords.GetSecret(SecretKeys.SshPassword(1)));
        }

        // ------------------------------------------------------------------ schedules and Hangfire

        [LiveSqlServerTheory]
        [MemberData(nameof(Collations))]
        public async Task LegacySchedule_AndItsHangfireJob_Survive(string collation)
        {
            Arrange(collation);
            var client = _factory.CreateDefaultClient();
            await SignInAsync(client, LegacyUpgradeApiTests.OwnerEmail);

            using var response = await client.GetAsync("/api/v1/queries/1/schedule");
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var schedule = JsonNode.Parse(text)!;
            Assert.Equal("weekly", (string)schedule["frequency"]!);
            Assert.Equal("08:30", (string)schedule["time"]!);
            Assert.Equal("monday", (string)schedule["dayOfWeek"]!);
            Assert.Equal("cto@example.com,cfo@example.com", (string)schedule["recipients"]!);
            Assert.NotNull(schedule["nextRun"]);

            var storage = _factory.Services.GetRequiredService<JobStorage>();
            using (var connection = storage.GetConnection())
            {
                var job = connection.GetRecurringJobs(new[] { "1" }).Single();
                Assert.Null(job.LoadException);
                Assert.Equal("30 8 * * 1", job.Cron);
                Assert.Equal(typeof(IScheduledEmailManager), job.Job.Type);
                Assert.Equal(nameof(IScheduledEmailManager.BuildScheduledEmail), job.Job.Method.Name);
            }

            // Hangfire.SqlServer 1.8 leaves a 1.7 schema (version 7) as it is: its upgrade to 8 is a
            // "heavy" migration it only runs with EnableHeavyMigrations, which QueryTree doesn't set.
            Assert.Equal(7, Scalar<int>("SELECT [Version] FROM [HangFire].[Schema]"));

            // Changing the schedule rewrites the recurring job through the 1.8 client on that schema.
            var token = await TestingAuth.GetAntiforgeryTokenAsync(client);
            using var put = await client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Put, "/api/v1/queries/1/schedule")
            {
                Content = JsonContent.Create(new { frequency = "daily", time = "07:15", recipients = "cto@example.com" })
            }, token));
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
            using (var connection = storage.GetConnection())
                Assert.Equal("15 7 * * *", connection.GetRecurringJobs(new[] { "1" }).Single().Cron);
        }

        [LiveSqlServerTheory]
        [MemberData(nameof(Collations))]
        public async Task HangfireServer_StartsOnTheLegacySchema_AndSendsTheLegacySchedule(string collation)
        {
            // RunHangfire=true: the server starts on the 1.7 schema and its recurring job scheduler
            // fires the schedule's catch-up run (its legacy NextExecution is in the past).
            Arrange(collation, runHangfire: true);
            var storage = _factory.Services.GetRequiredService<JobStorage>();

            string state = null;
            for (var waited = TimeSpan.Zero; waited < TimeSpan.FromSeconds(90) && state != "Succeeded"; waited += TimeSpan.FromSeconds(1))
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
                using var connection = storage.GetConnection();
                var jobId = connection.GetRecurringJobs(new[] { "1" }).Single().LastJobId;
                state = jobId == null ? null : connection.GetStateData(jobId)?.Name;
            }
            Assert.Equal("Succeeded", state);
            Assert.NotEmpty(storage.GetMonitoringApi().Servers()); // the server announced itself in [HangFire].[Server]
            var message = Assert.Single(_mail.Messages);
            Assert.Equal("Here's your scheduled report Legacy employees", message.Subject);
            Assert.Equal(new[] { "cto@example.com", "cfo@example.com" }, message.To.Mailboxes.Select(m => m.Address).ToArray());
            Assert.Contains("https://legacy.example.com/reports/1", message.HtmlBody); // the legacy report link, as the SPA's page
            Assert.Equal(7, Scalar<int>("SELECT [Version] FROM [HangFire].[Schema]"));
        }

        // ------------------------------------------------------------------ helpers

        private async Task SignInAsync(HttpClient client, string email)
        {
            var user = _factory.WithDb(db => db.ApplicationUsers.Single(u => u.Email == email));
            await TestingAuth.LoginAsync(client, _factory, user, LegacyUpgradeApiTests.LegacyPassword);
        }

        private static async Task<JsonArray> RowsAsync(HttpClient client, int queryId)
        {
            using var results = await client.GetAsync($"/api/v1/queries/{queryId}/results");
            var text = await results.Content.ReadAsStringAsync();
            Assert.True(results.StatusCode == HttpStatusCode.OK, text);
            return JsonNode.Parse(text)!["rows"]!.AsArray();
        }

        private sealed class CapturingEmailSender : IEmailSender
        {
            public ConcurrentQueue<MimeMessage> Messages { get; } = new ConcurrentQueue<MimeMessage>();
            public void SendMail(MimeMessage message) => Messages.Enqueue(message);
            public void SendMail(string to, string subject, string body) => Messages.Enqueue(new MimeMessage { Subject = subject });
        }
    }

    /// <summary>
    /// A live SQL Server theory: skipped unless <c>QUERYTREE_LIVE_DB_TESTS</c> is <c>1</c> /
    /// <c>true</c> / <c>all</c> or names <c>sqlserver</c> or the theory's target
    /// (<c>sqlserver-legacy</c> by default, <c>sqlserver-datastore</c> for <see cref="SqlServerDataStoreApiTests"/>).
    /// </summary>
    public sealed class LiveSqlServerTheoryAttribute : TheoryAttribute
    {
        public LiveSqlServerTheoryAttribute(string target = "sqlserver-legacy")
        {
            var tokens = (Environment.GetEnvironmentVariable(LiveDatabaseTheoryAttribute.Variable) ?? "").ToLowerInvariant()
                .Split(',').Select(s => s.Trim());
            if (!tokens.Intersect(new[] { "1", "true", "all", "sqlserver", target }).Any())
            {
                Skip = $"Needs the live SQL Server: set {LiveDatabaseTheoryAttribute.Variable}={target} (see docker/live-db-tests.sh and docs/dev.md).";
            }
        }
    }
}
