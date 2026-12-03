---
title: "Dependency scanning in CI"
status: todo
priority: p1
initiative: release
phase: 5
depends_on: [sql-generation-safety-review]
created: 2026-12-03
---

## Context

No automated scan of vulnerable dependencies exists in CI.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [ ] CI runs `dotnet list package --vulnerable --include-transitive` and `npm audit` and fails on high severity
- [ ] Dependabot (or equivalent) configured for NuGet, npm, Actions and Docker
- [ ] Existing findings fixed or filed as task files

## Notes

- 2026-12-03: created.
