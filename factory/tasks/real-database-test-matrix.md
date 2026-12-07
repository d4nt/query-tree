---
title: Test against real MSSQL, PostgreSQL and MySQL, plain and over SSH
status: wontfix
priority: p2
initiative: engine-review
phase: 4
use_case: Connect a database
tags: [engine, tests, ssh]
created: 2026-11-30
updated: 2026-12-07
---

## Context

CI's E2E runs against PostgreSQL only. Several Phase 1 upgrades were verified by build and unit
tests but never against a live server: `Microsoft.Data.SqlClient` 8 (MSSQL), `MySql.Data` 26,
and SSH.NET 2026 tunnels (password and key auth). `docker-compose.yml` already has MSSQL,
PostgreSQL and MySQL.

## Acceptance criteria

- [ ] Connection test, table introspection (incl. foreign keys) and a report with join + filter +
      summarise all work on each of MSSQL, PostgreSQL and MySQL
- [ ] The same through an SSH tunnel with password auth and with an uploaded key (PostgreSQL + MySQL)
- [ ] An SSH bastion container added to docker-compose (or documented) so this can be repeated
- [ ] Repeatable: a script or CI job (a manual `workflow_dispatch` is fine) runs the matrix
- [ ] Bugs found are fixed or filed as new task files

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4, plus the Phase 1 live checks that were
  deferred to Phase 4).
- 2026-12-07: split into `ssh-bastion-test-fixture`, `real-database-matrix-plain`, `real-database-matrix-ssh` and `real-database-matrix-ci` (one PR each); this task is `wontfix` as a superseded umbrella. Its acceptance criteria are carried by those tasks.
