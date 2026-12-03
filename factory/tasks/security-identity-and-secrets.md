---
title: "Review Identity defaults and secrets handling"
status: todo
priority: p1
initiative: release
phase: 5
depends_on: [sql-generation-safety-review]
created: 2026-12-03
---

## Context

Review auth defaults and secrets handling before 1.0.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [ ] Identity defaults reviewed and documented: password policy, lockout, cookie flags (Secure, HttpOnly, SameSite), session lifetime
- [ ] Keyfile permissions checked; no secrets in logs or API responses (test for API responses)
- [ ] Findings fixed or filed as task files

## Notes

- 2026-12-03: created.
