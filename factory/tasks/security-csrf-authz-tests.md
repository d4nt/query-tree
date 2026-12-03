---
title: "Anti-forgery and authorisation matrix tests"
status: in-progress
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

- [ ] A test enumerates every mutating `/api/v1` route and verifies anti-forgery is enforced
- [ ] Authorisation matrix tested: every endpoint x (anonymous, no access, view, build, admin, other organisation)
- [ ] Findings fixed or filed as task files

## Notes

- 2026-12-03: created.
- 2026-12-03: started on branch task/security-csrf-authz-tests.
