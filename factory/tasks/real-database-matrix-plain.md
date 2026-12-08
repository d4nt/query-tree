---
title: "Real-database matrix: connect, introspect and report on MSSQL, PostgreSQL and MySQL"
status: done
priority: p2
initiative: engine-review
use_case: "Connect a database"
phase: 4
branch: task/real-database-matrix-plain
pr: 43
created: 2026-12-07
updated: 2026-12-08
---

## Context

Part of `real-database-test-matrix`. `Microsoft.Data.SqlClient` 8 and `MySql.Data` 26 were verified only by build and unit tests; CI E2E covers PostgreSQL only. Exercise each of MSSQL, PostgreSQL and MySQL from `docker-compose.yml` through the API.

## Acceptance criteria

- [x] Connection test works on each of MSSQL, PostgreSQL and MySQL
- [x] Table introspection, including foreign keys, is correct on each
- [x] A report with join + filter + summarise runs and returns correct rows on each
- [x] A repeatable script (e.g. under `docker/` or `ApiTests`) runs this, and how to run it is documented
- [x] Bugs found are fixed or filed as new task files

## Notes

- 2026-12-07: created by splitting `real-database-test-matrix` (too big for one PR; the scheduled run had no Docker daemon to verify it).
- 2026-12-08: done on PR #43. `ApiTests/RealDatabaseMatrixApiTests.cs` + `docker/live-db-tests.sh` ran 14/14 live tests on MSSQL 2022, PostgreSQL 16, MySQL 8.4. Bug fixed: primary-key lookup matched constraint names across schemas (502 on /tables). Follow-up filed: `tables-introspection-error-message`.
- 2026-12-08: round 1 answers: `QUERYTREE_LIVE_DB_TESTS=mysql` no longer fails the schema theory (D1); PostgreSQL foreign-key introspection with duplicate constraint names filed as `postgres-fk-introspection-duplicate-constraint-names` (D2).
