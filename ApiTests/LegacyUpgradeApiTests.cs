using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Hangfire;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QueryTree.Api;
using QueryTree.Engine;
using QueryTree.Managers;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Upgrading an install of the legacy QueryTree (task migration-guide, docs/upgrading.md):
    /// the app starts on a database the last legacy release left behind
    /// (Fixtures/legacy-sqlite.sql) with that install's key file. The schema is bridged to the
    /// new Initial migration, legacy users sign in, legacy reports load and run, AES-CBC secrets
    /// decrypt and the schedule and its Hangfire 1.7 recurring job are still there. The user's
    /// database is the SQLite stand-in from <see cref="SqlInjectionApiTests"/>.
    /// SQL Server can't be tested here (no server in this suite): see docs/upgrading.md.
    /// </summary>
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class LegacyUpgradeApiTests : IDisposable
    {
        /// <summary>The legacy install's 128-bit key file (legacy PasswordManager wrote 16 random bytes).</summary>
        internal static readonly byte[] LegacyKey = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");
        internal const string LegacyPassword = "Legacy-Passw0rd!";
        internal const string OwnerEmail = "owner@legacy.example.com";
        internal const string ViewerEmail = "viewer@legacy.example.com";

        private readonly QueryTreeFactory _factory;
        private readonly SqliteTarget _target = new SqliteTarget();

        public LegacyUpgradeApiTests()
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
            // Before the host starts: the factory's database and key file paths hold the legacy install.
            CreateLegacyDatabase(System.IO.Path.Combine(_factory.WorkDir, "test.db"));
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(_factory.WorkDir, "test.key"), LegacyKey);
            _target.Path = System.IO.Path.Combine(_factory.WorkDir, "userdb.sqlite");
            _target.Seed("Carol");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            _factory.Dispose();
        }

        public static void CreateLegacyDatabase(string path)
        {
            var script = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-sqlite.sql"));
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = script;
            command.ExecuteNonQuery();
        }

        private static ApplicationDbContext OpenContext(string path) =>
            new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False").Options);

        // ------------------------------------------------------------------ schema

        [Fact]
        public void WithoutTheBridge_MigrateFailsOnTheLegacyDatabase()
        {
            // Why the bridge exists: the new Initial migration (and every later one) isn't in the legacy history.
            var path = System.IO.Path.Combine(_factory.WorkDir, "plain-legacy.db");
            CreateLegacyDatabase(path);
            using var db = OpenContext(path);
            Assert.Equal(db.Database.GetMigrations(), db.Database.GetPendingMigrations());
            var error = Assert.ThrowsAny<SqliteException>(() => db.Database.Migrate());
            Assert.Contains("already exists", error.Message);
        }

        [Fact]
        public void Startup_BridgesTheLegacySchema_AndKeepsEveryRow()
        {
            _ = _factory.Services; // starts the host: bridge + Migrate()

            _factory.WithDb(db =>
            {
                var applied = db.Database.GetAppliedMigrations().ToList();
                // The bridge records Initial; Migrate() then applies the later migrations normally.
                Assert.Equal(LegacySchemaUpgrade.LegacyMigrations.Concat(db.Database.GetMigrations()), applied);
                Assert.Empty(db.Database.GetPendingMigrations());
                Assert.False(LegacySchemaUpgrade.BridgeIfLegacy(db)); // idempotent: already bridged

                // Every mapped table and column reads back (a missing column would throw).
                Assert.Equal(2, db.Organisations.Count());
                Assert.Equal(2, db.ApplicationUsers.Count());
                Assert.Single(db.SshKeyFiles.ToList());
                var connection = db.DatabaseConnections.Single();
                Assert.Equal("bastion.legacy.example.com", connection.SshServer);
                Assert.True(connection.UseSsh);
                Assert.Null(connection.SshHostKeyFingerprint); // added by a later migration; pinned on next connect
                Assert.Equal(2, db.Queries.Count());
                Assert.Equal(3, db.Secrets.Count());
                Assert.Single(db.OrganisationInvites.ToList());
                Assert.Equal(1, db.ScheduledReports.Count());
                // The legacy column is CreatedById; the model's CreatedByID reads it (SQLite names ignore case).
                var access = db.UserDatabaseConnections.OrderBy(u => u.UserDatabaseConnectionID).ToList();
                Assert.Equal(2, access.Count);
                Assert.All(access, a => Assert.Equal("3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37", a.CreatedByID));
                Assert.Equal(UserDatabaseTypes.ReportViewer, access[0].Type);
                Assert.Equal("pending@legacy.example.com", access[1].InviteEmail);
                return 0;
            });
        }

        [Fact]
        public void Bridge_AddsWhatOlderLegacyMigrationsLeftOut()
        {
            // A database that only ever ran the first legacy migration (2017): no Secrets table,
            // no DatabaseConnections.SshServer.
            var path = System.IO.Path.Combine(_factory.WorkDir, "legacy-2017.db");
            CreateLegacyDatabase(path);
            using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                connection.Open();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "DROP TABLE Secrets; ALTER TABLE DatabaseConnections DROP COLUMN SshServer;"
                    + "DELETE FROM __EFMigrationsHistory WHERE MigrationId <> '20170906223136_Initial Version';";
                cmd.ExecuteNonQuery();
            }

            using var db = OpenContext(path);
            Assert.True(LegacySchemaUpgrade.BridgeIfLegacy(db));
            db.Database.Migrate();
            Assert.Empty(db.Database.GetPendingMigrations());
            Assert.Null(db.DatabaseConnections.Single().SshServer);
            db.Secrets.Add(new Secret { SecretID = "x", SecretData = "y" });
            db.SaveChanges();
            Assert.Equal(1, db.Secrets.Count());
        }

        [Fact]
        public void Bridge_LeavesNewDatabasesAlone()
        {
            var path = System.IO.Path.Combine(_factory.WorkDir, "new.db");
            using var db = OpenContext(path);
            Assert.False(LegacySchemaUpgrade.BridgeIfLegacy(db));
            db.Database.Migrate();
            Assert.False(LegacySchemaUpgrade.BridgeIfLegacy(db));
            Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
        }

        // ------------------------------------------------------------------ data

        [Fact]
        public async Task LegacyUsers_SignIn_AndLegacyReportsLoadAndRun()
        {
            var client = _factory.CreateDefaultClient();
            await SignInAsync(client, OwnerEmail);

            using (var list = await client.GetAsync("/api/v1/connections/1/queries"))
            {
                var text = await list.Content.ReadAsStringAsync();
                Assert.True(list.StatusCode == HttpStatusCode.OK, text);
                Assert.Contains("Legacy employees", text);
                Assert.Contains("Legacy wizard count", text);
            }

            // Served at the current SchemaVersion with the legacy builder's nodes and canvas keys kept.
            using (var detail = await client.GetAsync("/api/v1/queries/1"))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                var definition = JsonNode.Parse((await detail.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("queryDefinition"))!;
                Assert.Equal(QuerySchema.CurrentVersion, definition[QuerySchema.VersionKey]!.GetValue<int>());
                Assert.Equal(3, definition["Nodes"]!.AsArray().Count);
                Assert.Equal(40, definition["Nodes"]![0]!["Top"]!.GetValue<int>());
                Assert.Equal("1e2d3c4b-5a69-4788-97a6-b5c4d3e2f1a0", (string)definition["SelectedNodeId"]!);
            }

            // Filter Name <> 'Bob', sorted by Name.
            var rows = await RowsAsync(client, 1);
            Assert.Equal(new[] { "Alice", "Carol" }, rows.Select(r => (string)r!.AsArray()[1]!).ToArray());
            // The legacy wizard's count of employees.
            var count = await RowsAsync(client, 2);
            Assert.Equal(3, count.Single()!.AsArray()[0]!.GetValue<long>());

            using (var export = await client.GetAsync("/api/v1/queries/1/export"))
                Assert.Equal(HttpStatusCode.OK, export.StatusCode);

            // A member given view access by the legacy Users tab still has it.
            var viewer = _factory.CreateDefaultClient();
            var legacyHash = _factory.WithDb(db => db.ApplicationUsers.Single(u => u.Email == ViewerEmail).PasswordHash);
            await SignInAsync(viewer, ViewerEmail);
            Assert.Equal(2, (await RowsAsync(viewer, 1)).Count);
            // Identity re-hashed the legacy (PBKDF2-SHA256, 10000 iterations) password on sign-in.
            Assert.NotEqual(legacyHash, _factory.WithDb(db => db.ApplicationUsers.Single(u => u.Email == ViewerEmail).PasswordHash));
        }

        [Fact]
        public void LegacyAesCbcSecrets_DecryptWithTheLegacyKeyFile()
        {
            using var scope = _factory.Services.CreateScope();
            var passwords = scope.ServiceProvider.GetRequiredService<IPasswordManager>();
            Assert.Equal("db-pass-ÆØÅ-1", passwords.GetSecret(SecretKeys.DatabasePassword(1)));
            Assert.Equal("ssh-pass-2", passwords.GetSecret(SecretKeys.SshPassword(1)));
            Assert.StartsWith("-----BEGIN RSA PRIVATE KEY-----", passwords.GetSecret(SecretKeys.SshKeyFile(1)));

            // A secret saved after the upgrade is AES-GCM under the same (128-bit) key and the
            // legacy ones keep working beside it.
            passwords.SetSecret(SecretKeys.DatabasePassword(1), "rotated");
            Assert.Equal("rotated", passwords.GetSecret(SecretKeys.DatabasePassword(1)));
            Assert.Equal("ssh-pass-2", passwords.GetSecret(SecretKeys.SshPassword(1)));
            Assert.Equal(LegacyKey, System.IO.File.ReadAllBytes(System.IO.Path.Combine(_factory.WorkDir, "test.key")));
        }

        [Fact]
        public async Task LegacySchedule_AndItsHangfireJob_Survive()
        {
            var client = _factory.CreateDefaultClient();
            await SignInAsync(client, OwnerEmail);

            using var response = await client.GetAsync("/api/v1/queries/1/schedule");
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var schedule = JsonNode.Parse(text)!;
            Assert.Equal("weekly", (string)schedule["frequency"]!);
            Assert.Equal("08:30", (string)schedule["time"]!);
            Assert.Equal("monday", (string)schedule["dayOfWeek"]!);
            Assert.Equal("cto@example.com,cfo@example.com", (string)schedule["recipients"]!);
            Assert.NotNull(schedule["nextRun"]); // read from the recurring job Hangfire 1.7 stored

            // The stored job (Hangfire 1.7 payload, .NET 6 type names) loads under Hangfire 1.8 and
            // names the method the current app still has.
            var storage = _factory.Services.GetRequiredService<JobStorage>();
            using var connection = storage.GetConnection();
            var job = Hangfire.Storage.StorageConnectionExtensions.GetRecurringJobs(connection, new[] { "1" }).Single();
            Assert.Null(job.LoadException);
            Assert.Equal("30 8 * * 1", job.Cron);
            Assert.Equal(typeof(IScheduledEmailManager), job.Job.Type);
            Assert.Equal(nameof(IScheduledEmailManager.BuildScheduledEmail), job.Job.Method.Name);
            Assert.Equal(new object[] { "Legacy employees", "https://legacy.example.com/Queries/Details/1", "cto@example.com,cfo@example.com", 1 }, job.Job.Args.ToArray());
            // Its legacy report link is sent as the SPA's report page.
            Assert.Equal("https://legacy.example.com/reports/1", SpaLinks.UpgradeLegacyLink((string)job.Job.Args[1]));
        }

        [Theory]
        [InlineData("https://qt.example.com/Queries/Details/12", "https://qt.example.com/reports/12")]
        [InlineData("http://intranet/reports-app/queries/details/7/", "http://intranet/reports-app/reports/7")]
        [InlineData("https://qt.example.com/reports/12", "https://qt.example.com/reports/12")]
        [InlineData("https://qt.example.com/Queries/Details/12/extra", "https://qt.example.com/Queries/Details/12/extra")]
        [InlineData(null, null)]
        public void UpgradeLegacyLink_RewritesOnlyLegacyReportLinks(string url, string expected)
        {
            Assert.Equal(expected, SpaLinks.UpgradeLegacyLink(url));
        }

        // ------------------------------------------------------------------ helpers

        private async Task SignInAsync(HttpClient client, string email)
        {
            var user = _factory.WithDb(db => db.ApplicationUsers.Single(u => u.Email == email));
            await TestingAuth.LoginAsync(client, _factory, user, LegacyPassword);
        }

        private static async Task<JsonArray> RowsAsync(HttpClient client, int queryId)
        {
            using var results = await client.GetAsync($"/api/v1/queries/{queryId}/results");
            var text = await results.Content.ReadAsStringAsync();
            Assert.True(results.StatusCode == HttpStatusCode.OK, text);
            return JsonNode.Parse(text)!["rows"]!.AsArray();
        }
    }
}
