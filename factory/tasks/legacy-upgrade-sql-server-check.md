---
title: "Legacy upgrade check on SQL Server"
status: in-progress
priority: p2
initiative: release
phase: 5
depends_on: [migration-guide]
branch: task/legacy-upgrade-sql-server-check
created: 2026-12-10
updated: 2026-12-13
---

## Context

`migration-guide` (PR #47) verified the legacy-to-`Initial` bridge only on SQLite. Untested on SQL Server: the bridge's SQL Server statements (`Web/Models/LegacySchemaUpgrade.cs`), the Hangfire.SqlServer schema upgrade, and the case-sensitive collation note for `CreatedById`/`CreatedByID` in `docs/upgrading.md`.

## Acceptance criteria

- [ ] A legacy SQL Server database (created by the last legacy release) upgrades on start: schema, saved reports, schedules, secrets
- [ ] The Hangfire.SqlServer schema upgrade is checked
- [ ] The collation note in `docs/upgrading.md` is confirmed or corrected

## Notes

- 2026-12-10: created.
- 2026-12-13: started on branch `task/legacy-upgrade-sql-server-check`.
