---
title: Security review before 1.0
status: wontfix
priority: p1
initiative: release
phase: 5
tags: [security]
depends_on: [sql-generation-safety-review]
created: 2026-11-30
updated: 2026-12-03
---

## Context

Before a 1.0 release: auth defaults, CSRF, CORS, secrets handling, rate limiting on
`/api/v1/auth/*` (deferred from Phase 2), and a dependency scan in CI. Batch A of the Phase 3
code review already fixed a privilege-escalation bug in member access, so a full pass is warranted.

## Acceptance criteria

- [ ] Rate limiting on login / register / forgot-password (ASP.NET Core rate limiter), with ApiTests
- [ ] Identity defaults reviewed: password policy, lockout, cookie flags (Secure, HttpOnly, SameSite), session lifetime
- [ ] Anti-forgery verified on every mutating `/api/v1` action (a test that enumerates the routes)
- [ ] Authorisation matrix tested: every endpoint × (anonymous, no access, view, build, admin, other organisation)
- [ ] Secrets: keyfile permissions; no secrets in logs or API responses
- [ ] Dependency scanning in CI (`dotnet list package --vulnerable`, `npm audit`, Dependabot or equivalent)
- [ ] Findings fixed or filed as task files

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-12-03: too large for one PR; split into `security-rate-limit-auth`, `security-identity-and-secrets`, `security-csrf-authz-tests`, `security-dependency-scanning`. Marked wontfix (superseded by the slices).
