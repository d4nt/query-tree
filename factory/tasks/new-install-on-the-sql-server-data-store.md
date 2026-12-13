---
title: "New install on the SQL Server data store"
status: todo
priority: p1
initiative: release
phase: 5
tags: [database, bug]
depends_on: [legacy-upgrade-sql-server-check]
created: 2026-12-13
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

- [ ] QueryTree starts on an empty SQL Server database and creates a schema with SQL Server types (`nvarchar`, `int`, `bit`, `datetime2`, no `text`/`ntext`)
- [ ] An automated (live, opt-in like `RealDatabaseMatrixApiTests`) test registers, connects a database, saves a report and a schedule on the SQL Server data store
- [ ] `PendingModelChangesWarning` is no longer ignored on SQL Server, or the reason it still is is documented
- [ ] Legacy SQL Server upgrade (`LegacySqlServerUpgradeApiTests`) and SQLite databases unaffected

## Notes

- 2026-12-13: created from `legacy-upgrade-sql-server-check` (reproduced on SQL Server 2022 with an empty database).
