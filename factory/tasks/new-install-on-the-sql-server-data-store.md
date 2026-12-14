---
title: "New install on the SQL Server data store"
status: done
priority: p1
initiative: release
phase: 5
tags: [database, bug]
depends_on: [legacy-upgrade-sql-server-check]
branch: task/new-install-on-the-sql-server-data-store
# pr: set to the PR number once the PR is opened
created: 2026-12-13
updated: 2026-12-14
---

## Context

Found by `legacy-upgrade-sql-server-check`: QueryTree can't start on an **empty** SQL Server
database (`Customization:DataStore` = `MSSqlServer`, docs/customizing.md). The EF migrations in
`Web/Migrations` (`Initial`, `SshHostKeyFingerprint`) were generated against SQLite and name
SQLite column types (`type: "TEXT"`, `"INTEGER"`), and the model snapshot does too.

- Before that task, `Migrate()` stopped at once on SQL Server with EF Core's
  `PendingModelChangesWarning` (the SQL Server model differs from the SQLite snapshot), for new
  and legacy databases alike.
- That task made SQL Server ignore that warning (`ApplicationDbContext.UseSqlServerDataStore`) so
  a legacy database upgrades, and gave `SshHostKeyFingerprint` `nvarchar(max)` on SQL Server. On
  an empty database `Initial` now runs and fails on its first table: `CREATE TABLE [AspNetRoles]
  ([Id] TEXT NOT NULL, ... PRIMARY KEY ([Id]))` -> "Column 'Id' in table 'AspNetRoles' is of a
  type that is invalid for use as a key column in an index."

Options to weigh: a second migrations assembly/folder for SQL Server (EF's documented approach
for multiple providers), or provider-neutral migrations (no explicit store types, SQL Server
filtered unique indexes). Either way the legacy bridge (`Web/Models/LegacySchemaUpgrade.cs`) and
`LegacySqlServerUpgradeApiTests` must keep passing, and existing SQLite databases must not see a
change.

## Acceptance criteria

- [x] QueryTree starts on an empty SQL Server database and creates a schema with SQL Server types (`nvarchar`, `int`, `bit`, `datetime2`, no `text`/`ntext`)
- [x] An automated (live, opt-in like `RealDatabaseMatrixApiTests`) test registers, connects a database, saves a report and a schedule on the SQL Server data store
- [x] `PendingModelChangesWarning` is no longer ignored on SQL Server, or the reason it still is is documented
- [x] Legacy SQL Server upgrade (`LegacySqlServerUpgradeApiTests`) and SQLite databases unaffected

## Notes

- 2026-12-13: created from `legacy-upgrade-sql-server-check` (reproduced on SQL Server 2022 with an empty database).
- 2026-12-14: in progress on `task/new-install-on-the-sql-server-data-store`. Chose EF Core's "multiple context types" approach (a second migrations set) over provider-neutral migrations: `SqlServerApplicationDbContext` (same model, registered as the `ApplicationDbContext` service when `DataStore` is `MSSqlServer`) with its own migrations in `Web/Migrations/SqlServer`, generated against SQL Server. They keep the SQLite migrations' ids (`20261128193854_Initial`, `20261213122927_SshHostKeyFingerprint`), so a SQL Server database bridged by `LegacySchemaUpgrade` before the split already has them recorded and the bridge needs no change. `UseSqlServerDataStore` and its `PendingModelChangesWarning` ignore are gone: the SQL Server snapshot matches the model. The SQLite set is untouched apart from dropping the now-dead `IsSqlServer()` branch in `SshHostKeyFingerprint` (the SQLite script `dotnet ef migrations script` produces is byte-identical to master's). Explicit design-time factories for both contexts (`Web/Models/DesignTimeDbContextFactories.cs`): `IDesignTimeDbContextFactory<out T>` is covariant, so with only the SQL Server one, `--context ApplicationDbContext` generated SQL Server SQL. How to add a migration to both sets: docs/dev.md.
- 2026-12-14: tests. `ApiTests/DataStoreMigrationsTests.cs` (no database: same ids in both sets, no pending model changes on either, SQL Server script has only SQL Server types, SQLite script only SQLite ones). Live `ApiTests/SqlServerDataStoreApiTests.cs` (target `sqlserver-datastore`, also `sqlserver`/`all`; default and `Latin1_General_CS_AS` collations): empty database -> schema with SQL Server types (including Hangfire's), register, connect the seeded sample database, save and run a report, schedule it (recurring job in Hangfire.SqlServer), restart on the same database. Verified against SQL Server 2022 (16.0.4335.5, compose `mssql`): `QUERYTREE_LIVE_DB_TESTS=sqlserver` 22/22 passed (new tests, `LegacySqlServerUpgradeApiTests`, the SQL Server rows of the matrix); `dotnet run` on an empty database started and created the schema with no `text`/`ntext`. Tests 818/818, ApiTests 270 passed, 14 skipped (live). docs/customizing.md now describes a new install on SQL Server (the "use SQLite for a new install" warning is gone).
- 2026-12-14: done (PR carries this file).
