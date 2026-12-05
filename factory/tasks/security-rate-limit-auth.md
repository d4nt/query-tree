---
title: "Rate limit auth endpoints"
status: in-progress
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

- [ ] ASP.NET Core rate limiter on login, register and forgot-password (429 in the API error envelope)
- [ ] Limits configurable and documented in `docs/`
- [ ] ApiTests cover the limit being hit and normal use unaffected (the test factory must not trip limits in other suites)

## Notes

- 2026-12-03: created.
- 2026-12-05: started on branch task/security-rate-limit-auth.
