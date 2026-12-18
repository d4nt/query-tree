using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The two sets of EF migrations (SQLite: <c>Web/Migrations</c>, SQL Server:
    /// <c>Web/Migrations/SqlServer</c>) stay in step with the model and with each other. No
    /// database is opened: these check the migrations and the scripts EF would run. The live
    /// check on an empty SQL Server is <see cref="SqlServerDataStoreApiTests"/>.
    /// </summary>
    public class DataStoreMigrationsTests
    {
        private static ApplicationDbContext Sqlite() =>
            new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite("Filename=:memory:").Options);

        private static ApplicationDbContext SqlServer() =>
            SqlServerApplicationDbContext.Create("Server=unused.invalid;Database=QueryTree;TrustServerCertificate=true");

        [Fact]
        public void BothDataStores_HaveTheSameMigrationIds()
        {
            // Same ids: a SQL Server database recorded under the SQLite migrations (a legacy one
            // bridged before the split) sees the SQL Server migrations as applied.
            using var sqlite = Sqlite();
            using var sqlServer = SqlServer();
            Assert.Equal(sqlite.Database.GetMigrations(), sqlServer.Database.GetMigrations());
            Assert.Equal("20261128193854_Initial", sqlServer.Database.GetMigrations().First());
        }

        [Fact]
        public void NeitherDataStore_HasModelChangesWithoutAMigration()
        {
            // What Migrate() checks (PendingModelChangesWarning): add a migration to both sets.
            using var sqlite = Sqlite();
            using var sqlServer = SqlServer();
            Assert.False(sqlite.Database.HasPendingModelChanges(), "SQLite: run dotnet ef migrations add <Name> --context ApplicationDbContext");
            Assert.False(sqlServer.Database.HasPendingModelChanges(), "SQL Server: run dotnet ef migrations add <Name> --context SqlServerApplicationDbContext --output-dir Migrations/SqlServer");
        }

        [Fact]
        public void SqlServerScript_UsesSqlServerTypesOnly()
        {
            using var sqlServer = SqlServer();
            var script = sqlServer.GetService<IMigrator>().GenerateScript();
            Assert.Contains("CREATE TABLE [AspNetRoles]", script);
            Assert.Contains("[Id] nvarchar(450) NOT NULL", script);
            Assert.Contains("[SshHostKeyFingerprint] nvarchar(max) NULL", script);
            Assert.Contains("ALTER TABLE [DatabaseConnections] ADD [Account] nvarchar(max) NULL", script);
            Assert.DoesNotMatch(new Regex(@"\]\s+(TEXT|INTEGER|REAL|BLOB|ntext|text)\b", RegexOptions.IgnoreCase), script);
            Assert.DoesNotContain("Sqlite:", script);
        }

        [Fact]
        public void SqliteScript_IsTheSqliteOne()
        {
            using var sqlite = Sqlite();
            var script = sqlite.GetService<IMigrator>().GenerateScript();
            Assert.Contains("\"Id\" TEXT NOT NULL", script);
            Assert.Contains("ALTER TABLE \"DatabaseConnections\" ADD \"SshHostKeyFingerprint\" TEXT NULL", script);
            Assert.Contains("ALTER TABLE \"DatabaseConnections\" ADD \"Account\" TEXT NULL", script);
            Assert.DoesNotContain("nvarchar", script);
        }
    }
}
