---
title: "Snowflake: real-account verification and docs"
status: blocked
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [tests, docs, snowflake]
depends_on: [snowflake-authentication-and-connection-form, snowflake-live-matrix-harness-and-docs]
created: 2026-12-17
updated: 2026-12-22
---

## Context

Slice 4 of `snowflake-support`. There is no Snowflake container, so verification needs a trial
account and secrets that only the maintainer can add (list under **Needs you** when reached).
Add a live Snowflake case to the real-database matrix (skipped unless configured, like
`RealDatabaseMatrixApiTests`) covering every node type, relative date filters, Extract and
Summarise by month/year. Docs: README features, connection docs, `docs/dev.md`, license note.

## Acceptance criteria

- [ ] Live matrix covers every node type on a real Snowflake account (skipped when unconfigured)
- [ ] Live checks of Engine SQL assumptions pass: timestamp-to-VARCHAR casts in Extract, MONTH/YEAR on TIMESTAMP_TZ, ORDER BY a non-selected column
- [ ] Lateral column alias resolution verified: Summarize reuses `Column_n` as both input column and output alias (`SummarizeNode.GetQuerySql`), correct only if Snowflake resolves the FROM column ahead of an earlier select-list alias; fix the Engine if not
- [ ] Wizard, builder, report page, Excel export and scheduled email verified on a Snowflake connection
- [ ] Live checks of the driver slice: **Test connection** (right and wrong password), introspection on a real account (`INFORMATION_SCHEMA.COLUMNS` order, `SHOW PRIMARY KEYS` / `SHOW IMPORTED KEYS IN DATABASE` column names, `CURRENT_SCHEMA()` display names) and filter values bound as driver parameters `1..N` for `:1..:N`
- [ ] Live **Test connection** and a report run with key pair sign-in (encrypted and unencrypted key) as well as a password
- [ ] Docs: README features, connection docs, `docs/dev.md` (how to run the live tests)

## Blocked

Needs a Snowflake trial account and CI secrets only the maintainer can provide. The harness and
docs are in `snowflake-live-matrix-harness-and-docs`; this task is then running the matrix and the
manual wizard/builder/export/email checks on a real account, and fixing what they find.

## Notes

- 2026-12-17: split out of `snowflake-support`. Needs a Snowflake account and CI secrets from the maintainer.
- 2026-12-17: follow-ups from PR #69 (Engine dialect) added as criteria: live SQL checks and lateral alias resolution.
- 2026-12-17: follow-up from `snowflake-connection-model-driver-introspection-and-api`: its driver, introspection and parameter binding were only tested offline; live checks added as a criterion.
- 2026-12-20: follow-up from `snowflake-authentication-and-connection-form`: key pair sign-in was only tested offline (the driver signs its login JWT); live check added as a criterion. `docs/snowflake.md` exists to extend.
- 2026-12-22: split: harness and docs moved to `snowflake-live-matrix-harness-and-docs`; this task is blocked on the maintainer supplying a Snowflake account and secrets.
