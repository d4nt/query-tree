---
title: "Add Snowflake as a database type"
status: wontfix
priority: p2
initiative: release
phase: 6
created: 2026-11-30
updated: 2026-12-17
use_case: Connect a database
tags: [engine, database, snowflake]
---

## Context

Asked for by the maintainer (2026-11-30). QueryTree connects to SQL Server, PostgreSQL and MySQL
only. Snowflake support touches every layer:

- **Engine**: `DatabaseType` (`Engine/NodeBase.cs`) gains `Snowflake`. Dialect differences show
  up wherever the Engine branches on `DatabaseType` (`DatabaseTableNode`, `ExtractNode`,
  `FilterNode`, `SummarizeNode`): identifier quoting and case (unquoted identifiers fold to
  UPPER case, which matters for the unquoted `node_<id>` / `table_<id>` aliases), paging
  (`LIMIT/OFFSET`), date parts (`DATE_PART`/`EXTRACT`), relative date filters, string functions
  for Extract, case-insensitive matching (`ILIKE`).
- **Web**: a driver (`Snowflake.Data`, the official ADO.NET connector, Apache-2.0), connection
  testing, and schema introspection in `Managers/DbManager.cs`: `INFORMATION_SCHEMA.COLUMNS`
  for columns; foreign keys are informational in Snowflake and need `SHOW IMPORTED KEYS` (or
  `INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS` plus constraint columns), so auto-join may lean on
  the naming convention more often.
- **Connection model / form**: Snowflake connects by account identifier (not host/port), plus
  warehouse, database, schema and optional role. SSH tunnels don't apply.
- **Authentication**: Snowflake is phasing out single-factor password sign-in for service users,
  so key-pair authentication (private key stored through `IPasswordManager`, like SSH key files)
  is likely needed alongside, or instead of, passwords.

Open questions (create a decision file at start if still open): which auth methods to support
(password, key pair, OAuth); how to test against a real Snowflake in CI (needs a trial account and
secrets; there's no Snowflake container), which relates to `real-database-test-matrix`. Likely too
big for one PR: split at start (e.g. Engine dialect + tests; introspection + connection form; auth).

## Acceptance criteria

- [ ] `DatabaseType.Snowflake` in the Engine, with SQL generation for every node type covered by `Tests/`
- [ ] Generated SQL runs on a real Snowflake account for every node type, including relative date filters, Extract and Summarise by month/year
- [ ] Connection form: a Snowflake option with account identifier, warehouse, database, schema, role, user and the chosen auth method(s); **Test connection** works; secrets go through `IPasswordManager`
- [ ] Introspection lists tables and columns in the column order the Engine relies on (see AGENTS.md), and finds declared foreign keys
- [ ] Wizard, builder, report page, Excel export and scheduled emails work on a Snowflake connection
- [ ] API: `/api/v1/connections` accepts and validates the Snowflake fields; ApiTests cover validation
- [ ] Docs: README features, connection docs, `docs/api.md`; the driver's license recorded (`license-compliance`)

## Notes

- 2026-11-30: created at the maintainer's request.
- 2026-12-17: too big for one PR; split into `snowflake-engine-dialect-and-unit-tests`, `snowflake-connection-model-driver-introspection-and-api`, `snowflake-authentication-and-connection-form` (decision `which-snowflake-authentication-methods-to-support`) and `snowflake-real-account-verification-and-docs`. This file is kept as the umbrella; marked wontfix so it leaves the queue.
