---
title: "Review Identity defaults and secrets handling"
status: done
branch: task/security-identity-and-secrets
pr: 31
priority: p1
initiative: release
phase: 5
depends_on: [sql-generation-safety-review]
created: 2026-12-03
updated: 2026-12-04
---

## Context

Review auth defaults and secrets handling before 1.0.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [x] Identity defaults reviewed and documented: password policy, lockout, cookie flags (Secure, HttpOnly, SameSite), session lifetime
- [x] Keyfile permissions checked; no secrets in logs or API responses (test for API responses)
- [x] Findings fixed or filed as task files

## Notes

- 2026-12-03: created.
- 2026-12-04: started on task/security-identity-and-secrets.
- 2026-12-04: review findings. Documented in `docs/security.md` (linked from `docs/readme.md`).
  Fixed: lockout was configured but never applied (both sign-in actions passed
  `lockoutOnFailure: false`), now on (10 wrong passwords -> 30 min); removed a dead extra cookie
  scheme that suggested 150-day sessions; the application cookie's flags and lifetime are now
  explicit (HttpOnly, SameSite=Lax, Secure same-as-request, 14 days sliding); security-stamp
  check every 5 minutes instead of 30; `querytree.key` is created with mode 0600 (CreateNew, so a
  concurrent request can't overwrite it) and a warning is logged once if an existing key file is
  readable by others. New `ApiTests/SecretsApiTests.cs`: every matrix endpoint (as member and
  database admin) and the connection/SSH-key flows return no stored secret, encrypted blob, key
  file, password hash or security stamp, and none reach the log; the key file is owner-only.
  Behind a TLS-terminating proxy, cookies need `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (documented).
  Filed: `persist-data-protection-keys` (p2), `revoke-session-on-sign-out` (p3).
- 2026-12-04: PR #31 opened; criteria met, follow-ups filed. Takes effect on merge.
