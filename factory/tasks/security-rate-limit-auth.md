---
title: "Rate limit auth endpoints"
status: done
pr: 33
branch: task/security-rate-limit-auth
priority: p1
initiative: release
phase: 5
depends_on: [sql-generation-safety-review]
created: 2026-12-03
updated: 2026-12-05
---

## Context

Rate limiting on `/api/v1/auth/*` was deferred from Phase 2. Needed before 1.0.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [x] ASP.NET Core rate limiter on login, register and forgot-password (429 in the API error envelope)
- [x] Limits configurable and documented in `docs/`
- [x] ApiTests cover the limit being hit and normal use unaffected (the test factory must not trip limits in other suites)

## Notes

- 2026-12-03: created.
- 2026-12-05: started on branch task/security-rate-limit-auth.
- 2026-12-05: PR #33 opened; all criteria met. Legacy MVC posts share the limits (not a bypass). Counts are in-memory per instance (documented).
- 2026-12-05: round 2 turn: answered D1 (docs/api.md paragraph moved below the table) and D2 (IPv6 keyed per /64, tests and docs).
