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
    /// <c>UserDatabaseConnections.CreatedById</c> with a lower-case d, which SQLite and SQL
    /// Server's default case-insensitive collations treat as the same column). So the bridge
    /// adds whatever the legacy migrations the database never ran would have added, then
    /// records <c>Initial</c> as applied. Later migrations then apply normally. Nothing is
    /// dropped or rewritten. See docs/upgrading.md.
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
