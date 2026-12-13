using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace QueryTree.Models
{
    /// <summary>
    /// Lets a database created by the legacy QueryTree (2017–2024, .NET Core 2 to .NET 6) start
    /// under this version. The legacy app had its own EF migrations; they were replaced by a
    /// single new <c>Initial</c> migration that creates the same tables. Without this step,
    /// <c>Migrate()</c> sees <c>Initial</c> as not applied and fails on "table already exists".
    /// <para>
    /// The legacy schema matches the <c>Initial</c> model (same tables, columns and keys; the
    /// legacy one has an extra unused <c>AspNetUsers.UserId</c> column and spells
    /// <c>UserDatabaseConnections.CreatedById</c> with a lower-case d). So the bridge adds
    /// whatever the legacy migrations the database never ran would have added, on SQL Server
    /// renames <c>CreatedById</c> (and its index and foreign key) to the model's spelling, since
    /// a database with a case-sensitive collation would not find the column otherwise (SQLite
    /// names ignore case), then records <c>Initial</c> as applied. Later migrations then apply
    /// normally. Nothing is dropped and no row is rewritten. See docs/upgrading.md.
    /// </para>
    /// </summary>
    public static class LegacySchemaUpgrade
    {
        public const string LegacyInitial = "20170906223136_Initial Version";
        public const string LegacySecrets = "20170915175020_Added Secrets table";
        public const string LegacySshServer = "20180307104120_Added SSH Server";

        /// <summary>The legacy migrations, in order (the last legacy release had all three).</summary>
        public static readonly IReadOnlyList<string> LegacyMigrations = new[] { LegacyInitial, LegacySecrets, LegacySshServer };

        /// <summary>
        /// When <paramref name="db"/> is a legacy database, brings it in line with the current
        /// <c>Initial</c> migration and records that migration as applied (one transaction).
        /// Returns true if it did; false for a new or already-upgraded database. Call it
        /// before <c>Database.Migrate()</c>.
        /// </summary>
        public static bool BridgeIfLegacy(ApplicationDbContext db, ILogger logger = null)
        {
            var applied = db.Database.GetAppliedMigrations().ToHashSet(StringComparer.Ordinal);
            if (!applied.Contains(LegacyInitial)) return false;

            var initial = db.Database.GetMigrations().First();
            if (applied.Contains(initial)) return false;

            bool sqlite = db.Database.IsSqlite();
            if (!sqlite && !db.Database.IsSqlServer())
                throw new NotSupportedException("Upgrading a legacy QueryTree database is supported on SQLite and SQL Server only.");

            logger?.LogWarning(
                "Upgrading a legacy QueryTree database (migrations {Applied}) to the {Initial} schema.",
                string.Join(", ", LegacyMigrations.Where(applied.Contains)), initial);

            using var transaction = db.Database.BeginTransaction();

            if (!applied.Contains(LegacySecrets))
            {
                db.Database.ExecuteSqlRaw(sqlite
                    ? "CREATE TABLE \"Secrets\" (\"SecretID\" TEXT NOT NULL CONSTRAINT \"PK_Secrets\" PRIMARY KEY, \"SecretData\" TEXT NULL)"
                    : "CREATE TABLE [Secrets] ([SecretID] nvarchar(450) NOT NULL, [SecretData] nvarchar(max) NULL, CONSTRAINT [PK_Secrets] PRIMARY KEY ([SecretID]))");
            }

            if (!applied.Contains(LegacySshServer))
            {
                db.Database.ExecuteSqlRaw(sqlite
                    ? "ALTER TABLE \"DatabaseConnections\" ADD COLUMN \"SshServer\" TEXT NULL"
                    : "ALTER TABLE [DatabaseConnections] ADD [SshServer] nvarchar(max) NULL");
            }

            if (!sqlite)
            {
                // Case-sensitive collations compare names exactly: give the column, its index and
                // its foreign key the Initial model's names. Only where the legacy spelling is
                // there (an admin may have renamed the column by hand, as docs/upgrading.md once said).
                foreach (var (catalog, parent, oldName, newName, type) in new[]
                {
                    ("sys.columns", "object_id", "CreatedById", "CreatedByID", "COLUMN"),
                    ("sys.indexes", "object_id", "IX_UserDatabaseConnections_CreatedById", "IX_UserDatabaseConnections_CreatedByID", "INDEX"),
                    ("sys.foreign_keys", "parent_object_id", "FK_UserDatabaseConnections_AspNetUsers_CreatedById", "FK_UserDatabaseConnections_AspNetUsers_CreatedByID", "OBJECT"),
                })
                {
                    string objectName = type == "OBJECT" ? oldName : "UserDatabaseConnections." + oldName;
                    db.Database.ExecuteSqlRaw(
                        $"IF EXISTS (SELECT 1 FROM {catalog} WHERE {parent} = OBJECT_ID(N'UserDatabaseConnections') AND name COLLATE Latin1_General_BIN2 = N'{oldName}') "
                        + $"EXEC sp_rename N'{objectName}', N'{newName}', N'{type}'");
                }
            }

            // Recorded the way Migrate() records a migration (unquoted name works on both providers).
            db.Database.ExecuteSqlRaw(
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({0}, {1})",
                initial, EfProductVersion());

            transaction.Commit();
            return true;
        }

        private static string EfProductVersion()
        {
            var version = typeof(DbContext).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            int plus = version.IndexOf('+');
            return plus < 0 ? version : version[..plus];
        }
    }
}
