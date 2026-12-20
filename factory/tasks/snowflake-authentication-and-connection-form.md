---
title: "Snowflake: authentication and connection form"
status: done
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [web, spa, snowflake, security]
depends_on: [snowflake-connection-model-driver-introspection-and-api]
decisions: [which-snowflake-authentication-methods-to-support]
branch: task/snowflake-authentication-and-connection-form
pr: 80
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

- [x] Connection form: Snowflake option with the fields above; **Test connection** works (offline: the request reaches the driver with the right settings and key, the driver signs its login JWT with every accepted key form, and failures are reported; not run against a real account, see Notes)
- [x] Auth methods per the decision implemented; secrets only via `IPasswordManager`, never in a response or log (`SecretsApiTests`)
- [x] `AuthorisationMatrixApiTests` rows for any new route (none added: the key travels in the existing connection create/update/test bodies)
- [x] SPA unit tests / E2E for the form; screenshots in `docs/images/` retaken if a pictured page changes

## Notes

- 2026-12-17: split out of `snowflake-support`. Waits on the open decision.
- 2026-12-20: decision `which-snowflake-authentication-methods-to-support` decided: password + key pair (passphrase-protected keys supported); no OAuth.
- 2026-12-20: started on branch `task/snowflake-authentication-and-connection-form`.
- 2026-12-20: implemented. `DatabaseConnection.AuthMethod` (`DatabaseAuthMethod` Password = 0 / KeyPair = 1, migration `20261220183208_SnowflakeKeyPairAuth` in both sets). API: `authMethod` (`password` | `keypair`, omitted keeps the saved method; key pair only for Snowflake), write-only `privateKey` (PEM text) and `privateKeyPassphrase` in the existing create/update/test bodies, so no new routes or matrix rows; responses carry `authMethod` only. The key is checked before connecting (`Web/Managers/SnowflakeKeyPair.cs`: RSA; PKCS#8, encrypted PKCS#8 or PKCS#1; the passphrase must open an encrypted key; legacy `Proc-Type` PKCS#1 refused) and stored as just the PEM block through `IPasswordManager` (`SnowflakePrivateKey_<id>`, `SnowflakePrivateKeyPassphrase_<id>`); a new key replaces key and passphrase together; switching method drops the other secret; delete removes them. Per-connection secrets (like the database password) rather than the per-user SSH key table: a Snowflake key belongs to one Snowflake user. Snowflake.Data takes the key only in the connection string (`authenticator=snowflake_jwt`, `private_key`, `private_key_pwd`; it masks them in its own logs); the builder's quoting round-trips through the driver's parser, and the driver signs its JWT with each accepted form (offline tests reaching into driver internals). SPA: Snowflake type card, account/warehouse/database/schema/role/user fields, Password / Key pair switch, key file read in the browser; logic in `src/lib/connectionForm.ts` with unit tests; Details tab shows the Snowflake settings. E2E: the Snowflake form (key file checks, wrong passphrase refused by the server, save, edit keeps the stored key). `docs/snowflake.md` added; `docs/images/new-connection.png` retaken (fourth type card), `snowflake-connection.png` added. Not run against a real Snowflake account (none available): a live **Test connection** with password and key pair added as a criterion to `snowflake-real-account-verification-and-docs`.
