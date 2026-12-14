---
title: "Legacy upgrade check on SQL Server"
status: done
priority: p2
initiative: release
phase: 5
depends_on: [migration-guide]
branch: task/legacy-upgrade-sql-server-check
pr: 61
created: 2026-12-10
updated: 2026-12-13
---

## Context

`migration-guide` (PR #47) verified the legacy-to-`Initial` bridge only on SQLite. Untested on SQL Server: the bridge's SQL Server statements (`Web/Models/LegacySchemaUpgrade.cs`), the Hangfire.SqlServer schema upgrade, and the case-sensitive collation note for `CreatedById`/`CreatedByID` in `docs/upgrading.md`.

## Acceptance criteria

- [x] A legacy SQL Server database (created by the last legacy release) upgrades on start: schema, saved reports, schedules, secrets
- [x] The Hangfire.SqlServer schema upgrade is checked
- [x] The collation note in `docs/upgrading.md` is confirmed or corrected

## Notes

- 2026-12-10: created.
- 2026-12-13: started on branch `task/legacy-upgrade-sql-server-check`.
- 2026-12-13: `ApiTests/Fixtures/legacy-sqlserver.sql`: the legacy migrations as EF Core 6.0.11 scripts them for SQL Server (`IMigrator.GenerateScript()` in a scratch project with the three migration files), Hangfire.SqlServer 1.7.32's own `Install.sql` (schema version 7), and the rows of `legacy-sqlite.sql`. Not a database made by running the legacy app itself (no .NET 6 runtime here); same DDL that app's EF Core 6 / Hangfire 1.7.32 would run.
- 2026-12-13: `ApiTests/LegacySqlServerUpgradeApiTests.cs` (live, opt-in: `QUERYTREE_LIVE_DB_TESTS=sqlserver-legacy`, `sqlserver` or `all`; `docker/live-db-tests.sh sqlserver-legacy`): 6 tests x 2 collations (server default `SQL_Latin1_General_CP1_CI_AS`, `Latin1_General_CS_AS`) on SQL Server 2022: schema (history, exact column names, row counts), sign-in, reports load and run, secrets, schedule + recurring job, and with `RunHangfire=true` the server starts and sends the catch-up run.
- 2026-12-13: bug: on SQL Server `Migrate()` stopped with EF Core's `PendingModelChangesWarning` (migrations are SQLite-typed), so the app could not start on any SQL Server database. Fixed for the upgrade by ignoring that warning on SQL Server (`ApplicationDbContext.UseSqlServerDataStore`); `SshHostKeyFingerprint` gets `nvarchar(max)` instead of `text` there. A new, empty SQL Server database still fails (`Initial` creates `TEXT` key columns): follow-up `new-install-on-the-sql-server-data-store`, noted in docs/customizing.md.
- 2026-12-13: collation note corrected: with a case-sensitive collation the legacy `CreatedById` column is not found (`Invalid column name 'CreatedByID'`). The bridge now renames the column, its index and its foreign key to the model's spelling on SQL Server (skipped when already renamed by hand); docs/upgrading.md updated.
- 2026-12-13: Hangfire: 1.8.25 leaves the 1.7 schema at version 7 (its 7 -> 8 step is a heavy migration, run only with `EnableHeavyMigrations`, which QueryTree doesn't set) and works on it: server starts, recurring job fires and succeeds, schedules can be changed. Also seen in manual runs of the built app (`RunHangfire=true`, both collations, two starts each).
