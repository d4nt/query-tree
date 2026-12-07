---
title: "Real-database matrix: connect, introspect and report on MSSQL, PostgreSQL and MySQL"
status: todo
priority: p2
initiative: engine-review
use_case: "Connect a database"
phase: 4
created: 2026-12-07
---

## Context

Part of `real-database-test-matrix`. `Microsoft.Data.SqlClient` 8 and `MySql.Data` 26 were verified only by build and unit tests; CI E2E covers PostgreSQL only. Exercise each of MSSQL, PostgreSQL and MySQL from `docker-compose.yml` through the API.

## Acceptance criteria

- [ ] Connection test works on each of MSSQL, PostgreSQL and MySQL
- [ ] Table introspection, including foreign keys, is correct on each
- [ ] A report with join + filter + summarise runs and returns correct rows on each
- [ ] A repeatable script (e.g. under `docker/` or `ApiTests`) runs this, and how to run it is documented
- [ ] Bugs found are fixed or filed as new task files

## Notes

- 2026-12-07: created by splitting `real-database-test-matrix` (too big for one PR; the scheduled run had no Docker daemon to verify it).
