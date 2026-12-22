---
title: "Snowflake: live test matrix harness and docs"
status: done
priority: p2
initiative: release
use_case: "Connect a database"
phase: 6
tags: [tests, docs, snowflake]
depends_on: [snowflake-authentication-and-connection-form]
created: 2026-12-22
updated: 2026-12-22
branch: task/snowflake-live-matrix-harness-and-docs
pr: 86
---

## Context

First slice of `snowflake-real-account-verification-and-docs` (split 2026-12-22): everything that
can be written and checked without a Snowflake account. The maintainer-only part (running it
against a real trial account) stays in the original task.

Add a Snowflake case to the real-database matrix (`ApiTests/RealDatabaseMatrixApiTests.cs`),
skipped unless configured by environment variables (account, user, password / key pair, warehouse,
database, schema, role), like the other live targets. It should exercise every node type, relative
date filters, Extract and Summarise by month/year, the lateral `Column_n` alias in Summarize,
ORDER BY a non-selected column, Test connection (right and wrong password) and introspection. Also
the docs: README features, `docs/snowflake.md` (connecting), `docs/dev.md` (how to run the live
Snowflake tests, the env vars, a seed script under `docker/seed/`), and the driver license note.

## Acceptance criteria

- [x] Snowflake live target in the matrix, skipped (not failed) when its env vars are unset; `dotnet test` stays green without an account
- [x] The matrix covers every node type, relative date filters, Extract and Summarize by month/year, ORDER BY a non-selected column, and the lateral `Column_n` alias case
- [x] Live checks for Test connection (right/wrong password), introspection and bound parameters `1..N`, plus key pair sign-in (encrypted and unencrypted key)
- [x] A Snowflake seed script equivalent to `docker/seed/` sample sales schema
- [x] Docs: README features, `docs/snowflake.md`, `docs/dev.md` (env vars, how to run), license note
- [x] `AGENTS.md` mentions the new target if structure changes

## Notes

- 2026-12-22: created by splitting `snowflake-real-account-verification-and-docs`.
- 2026-12-22: implemented on `task/snowflake-live-matrix-harness-and-docs` (PR 86). Written and compiled without an account: the live Snowflake tests are skipped here and were only exercised against the `fakesnow` emulator (19 pass, 5 fail on emulator limits). Running them on a real account stays in `snowflake-real-account-verification-and-docs` (blocked).
- 2026-12-22: Defence round 1 (D1): the two extra seed views now use `COPY GRANTS`, so a re-seed keeps the read-only role's SELECT grants.
