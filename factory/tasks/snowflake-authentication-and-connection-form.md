---
title: "Snowflake: authentication and connection form"
status: in-progress
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [web, spa, snowflake, security]
depends_on: [snowflake-connection-model-driver-introspection-and-api]
decisions: [which-snowflake-authentication-methods-to-support]
branch: task/snowflake-authentication-and-connection-form
created: 2026-12-17
updated: 2026-12-20
---

## Context

Slice 3 of `snowflake-support`. The SPA connection form gets a Snowflake option (account
identifier, warehouse, database, schema, role, user, auth method) and the server supports the
auth methods chosen in the linked decision (Snowflake is phasing out single-factor passwords for
service users; key pair is likely needed). Private keys are stored through `IPasswordManager`
like SSH key files. Wizard, builder, report page, export and scheduled emails must work on a
Snowflake connection (no Snowflake-specific UI assumptions).

## Acceptance criteria

- [ ] Connection form: Snowflake option with the fields above; **Test connection** works
- [ ] Auth methods per the decision implemented; secrets only via `IPasswordManager`, never in a response or log (`SecretsApiTests`)
- [ ] `AuthorisationMatrixApiTests` rows for any new route
- [ ] SPA unit tests / E2E for the form; screenshots in `docs/images/` retaken if a pictured page changes

## Notes

- 2026-12-17: split out of `snowflake-support`. Waits on the open decision.
- 2026-12-20: decision `which-snowflake-authentication-methods-to-support` decided: password + key pair (passphrase-protected keys supported); no OAuth.
- 2026-12-20: started on branch `task/snowflake-authentication-and-connection-form`.
