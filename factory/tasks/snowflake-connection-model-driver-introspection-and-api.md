---
title: "Snowflake: connection model, driver, introspection and API"
status: in-progress
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [web, api, database, snowflake]
depends_on: [snowflake-engine-dialect-and-unit-tests]
branch: task/snowflake-connection-model-driver-introspection-and-api
created: 2026-12-17
updated: 2026-12-17
---

## Context

Slice 2 of `snowflake-support`. Adds the `Snowflake.Data` ADO.NET driver (Apache-2.0) and the
server side: the connection model gains account identifier, warehouse, database, schema and
optional role (Snowflake has no host/port; SSH tunnels don't apply and must be rejected).
`Managers/DbManager.cs` tests connections and introspects tables and columns from
`INFORMATION_SCHEMA.COLUMNS` in the column order the Engine relies on (AGENTS.md), and reads
foreign keys via `SHOW IMPORTED KEYS`. `/api/v1/connections` accepts and validates the fields.
Add the EF migration to both migration sets (`docs/dev.md`). Authentication here is the simplest
supported method (password via `IPasswordManager`); further methods belong to
`snowflake-authentication-and-connection-form`.

## Acceptance criteria

- [ ] Driver added; license recorded (`license-compliance`)
- [ ] Connection model + migrations (SQLite and SQL Server sets) for the Snowflake fields
- [ ] API validates the fields (ApiTests), rejects SSH for Snowflake, never returns the secret
- [ ] Introspection returns tables/columns in a stable order and declared foreign keys
- [ ] Test connection and query execution through `DbManager` use `GetCommand` (bind parameters)
- [ ] `docs/api.md` updated
- [ ] `Snowflake = 4` added to `Web/Enums/DatabaseType.cs` (existing values not renumbered; 2 stays unused), matching the Engine enum
- [ ] `EngineCommand.Parameters` keys `:1…:N` (Snowflake dialect) mapped to Snowflake.Data parameters (the driver may need the colon stripped), with a test

## Notes

- 2026-12-17: split out of `snowflake-support`.
- 2026-12-17: follow-ups from PR #69 (Engine dialect) added as criteria: the web `DatabaseType` value and the `:N` parameter mapping.
- 2026-12-17: started on branch `task/snowflake-connection-model-driver-introspection-and-api`.
