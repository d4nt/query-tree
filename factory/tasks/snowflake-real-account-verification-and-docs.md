---
title: "Snowflake: real-account verification and docs"
status: todo
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [tests, docs, snowflake]
depends_on: [snowflake-authentication-and-connection-form]
created: 2026-12-17
---

## Context

Slice 4 of `snowflake-support`. There is no Snowflake container, so verification needs a trial
account and secrets that only the maintainer can add (list under **Needs you** when reached).
Add a live Snowflake case to the real-database matrix (skipped unless configured, like
`RealDatabaseMatrixApiTests`) covering every node type, relative date filters, Extract and
Summarise by month/year. Docs: README features, connection docs, `docs/dev.md`, license note.

## Acceptance criteria

- [ ] Live matrix covers every node type on a real Snowflake account (skipped when unconfigured)
- [ ] Wizard, builder, report page, Excel export and scheduled email verified on a Snowflake connection
- [ ] Docs: README features, connection docs, `docs/dev.md` (how to run the live tests)

## Notes

- 2026-12-17: split out of `snowflake-support`. Needs a Snowflake account and CI secrets from the maintainer.
