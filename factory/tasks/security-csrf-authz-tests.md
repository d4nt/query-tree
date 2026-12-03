---
title: "Anti-forgery and authorisation matrix tests"
status: done
pr: 12
priority: p1
initiative: release
phase: 5
depends_on: [sql-generation-safety-review]
branch: task/security-csrf-authz-tests
created: 2026-12-03
updated: 2026-12-03
---

## Context

Batch A of the Phase 3 review fixed a privilege-escalation bug in member access, so access rules need systematic tests.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [x] A test enumerates every mutating `/api/v1` route and verifies anti-forgery is enforced
- [x] Authorisation matrix tested: every endpoint x (anonymous, no access, view, build, admin, other organisation)
- [x] Findings fixed or filed as task files (MySQL 500, ssh-key 500, antiforgery envelope fixed; scheduled-report-emails-hide-query-failures filed; legacy /api POSTs lack anti-forgery but are removed by remove-legacy-ui)

## Notes

- 2026-12-03: created.
- 2026-12-03: started on branch task/security-csrf-authz-tests.
- 2026-12-03: PR #12 opened: antiforgery + 47x7 authorisation matrix tests, three fixes, one follow-up task filed.
