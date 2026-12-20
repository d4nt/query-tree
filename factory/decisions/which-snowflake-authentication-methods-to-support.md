---
title: "Which Snowflake authentication methods to support"
status: implemented
tasks: [snowflake-authentication-and-connection-form]
created: 2026-12-17
decided: 2026-12-20
updated: 2026-12-20
---

## Context

Snowflake is phasing out single-factor password sign-in for service users, so a password-only
connection may stop working for many accounts. Key-pair auth fits QueryTree's existing handling of
SSH key files (secret stored through `IPasswordManager`). OAuth needs a redirect flow and token
refresh, which is a much larger feature.

## Options

1. **Password + key pair (Recommended)** — covers legacy accounts and the recommended service-user
   setup; modest work (reuse the key upload/storage pattern). Passphrase-protected keys add a field.
2. **Password only** — smallest; likely unusable on accounts enforcing MFA/key pair.
3. **Key pair only** — most future-proof; excludes simple trial/personal accounts using passwords.
4. **Password + key pair + OAuth** — widest; OAuth flow and refresh are a separate large task.

## Recommendation

Option 1. Defer OAuth to a follow-up task if requested.

## Decision

Option 1, **password + key pair**, chosen by the maintainer on 2026-12-20, as recommended: it covers
legacy password accounts and the key-pair service-user setup Snowflake recommends, and reuses the SSH
key upload/storage pattern (private key and optional passphrase stored through `IPasswordManager`).
OAuth is out of scope; it becomes a follow-up task only if requested.

## Consequences

Implemented by `snowflake-authentication-and-connection-form` (2026-12-20): `authMethod`
`password` | `keypair` on Snowflake connections; the private key (PEM) and optional passphrase are
per-connection secrets in the password manager, sent write-only with the connection request
rather than through the SSH key upload route (a Snowflake key belongs to one Snowflake user).
