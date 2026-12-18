---
title: "Snowflake: connection model, driver, introspection and API"
status: done
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [web, api, database, snowflake]
depends_on: [snowflake-engine-dialect-and-unit-tests]
branch: task/snowflake-connection-model-driver-introspection-and-api
pr: 70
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

- [x] Driver added; license recorded (`license-compliance`)
- [x] Connection model + migrations (SQLite and SQL Server sets) for the Snowflake fields
- [x] API validates the fields (ApiTests), rejects SSH for Snowflake, never returns the secret
- [x] Introspection returns tables/columns in a stable order and declared foreign keys
- [x] Test connection and query execution through `DbManager` use `GetCommand` (bind parameters)
- [x] `docs/api.md` updated
- [x] `Snowflake = 4` added to `Web/Enums/DatabaseType.cs` (existing values not renumbered; 2 stays unused), matching the Engine enum
- [x] `EngineCommand.Parameters` keys `:1…:N` (Snowflake dialect) mapped to Snowflake.Data parameters (the driver may need the colon stripped), with a test

## Notes

- 2026-12-17: split out of `snowflake-support`.
- 2026-12-17: follow-ups from PR #69 (Engine dialect) added as criteria: the web `DatabaseType` value and the `:N` parameter mapping.
- 2026-12-17: started on branch `task/snowflake-connection-model-driver-introspection-and-api`.
- 2026-12-17: implemented. `Snowflake.Data` 6.6.0 (Apache-2.0; licences of it and its transitive packages recorded in `license-compliance`). `DatabaseConnection` gains `Account`, `Warehouse`, `SchemaName`, `Role` (migration `20261217183300_SnowflakeConnection` in both sets). API: type `snowflake` with `account`/`warehouse`/`databaseName`/`schema`/`role`/`username`, every bad field in `error.details`, `useSsh: true` a 400 (create, update, test), names without quotes, `;` or control characters (the driver's own connection-string parser cuts quoted db/schema/warehouse/role values at `;`, checked against the driver in `SnowflakeConnectionApiTests`); the password reaches the driver as a `SecureString`, never in the connection string. Introspection: `INFORMATION_SCHEMA.COLUMNS` by schema/table/`ORDINAL_POSITION`, keys from `SHOW PRIMARY KEYS` / `SHOW IMPORTED KEYS IN DATABASE` (tables still load if those fail). `:N` -> driver parameter `N` in `DbManager.CreateCommand` (the driver binds by name as given; probed). No routes added, so no new `AuthorisationMatrixApiTests` rows. Not run against a real Snowflake account (none available): introspection, test connection and parameter binding are covered offline only; live checks added as a criterion to `snowflake-real-account-verification-and-docs`.
- 2026-12-18: Fix turn (round 1): D1 answered, explicit 20s connection_timeout on the Snowflake connection string.
