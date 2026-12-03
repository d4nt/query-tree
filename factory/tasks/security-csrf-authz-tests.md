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
- [x] Findings fixed or filed as task files (MySQL 500, ssh-key 500, antiforgery envelope fixed; scheduled-report-emails-hide-query-failures filed; legacy routes without anti-forgery (`TeamController.Invite`/`Edit`, `SshKeyFileController.Upload`, `HomeController.Model`, the legacy jQuery `/api` POSTs) are not fixed here: they are named in a new acceptance criterion of remove-legacy-ui, which deletes them)

## Notes

- 2026-12-03: created.
- 2026-12-03: started on branch task/security-csrf-authz-tests.
- 2026-12-03: PR #12 opened: antiforgery + 48x7 authorisation matrix tests, three fixes, one follow-up task filed.
- 2026-12-03: answered Defence round 1: D1 legacy anti-forgery gaps recorded as an acceptance criterion and note in remove-legacy-ui (option b), criterion 3 reworded; D2 route count corrected to 48.
