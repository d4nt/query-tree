---
title: "Dependency scanning in CI"
status: done
priority: p1
initiative: release
phase: 5
depends_on: [sql-generation-safety-review]
branch: task/security-dependency-scanning
pr: 13
created: 2026-12-03
updated: 2026-12-03
---

## Context

No automated scan of vulnerable dependencies exists in CI.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [x] CI runs `dotnet list package --vulnerable --include-transitive` and `npm audit` and fails on high severity (`dependency-scan` job)
- [x] Dependabot (or equivalent) configured for NuGet, npm, Actions and Docker
- [x] Existing findings fixed or filed as task files (`npm audit`: 0 vulnerabilities; the NuGet scan could not run in this sandbox, which has no .NET SDK, so its first CI run is the check; any finding becomes a task)

## Notes

- 2026-12-03: created.
- 2026-12-03: implemented: `dependency-scan` CI job, `.github/dependabot.yml`, docs/dev.md + AGENTS.md updated.
