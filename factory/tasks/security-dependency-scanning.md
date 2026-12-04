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
updated: 2026-12-04
---

## Context

No automated scan of vulnerable dependencies exists in CI.

Slice of `security-review` (split 2026-12-03).

## Acceptance criteria

- [x] CI runs `dotnet list package --vulnerable --include-transitive` and `npm audit` and fails on high severity (`dependency-scan` job)
- [x] Dependabot (or equivalent) configured for NuGet, npm, Actions and Docker
- [x] Existing findings fixed or filed as task files (CI run at 44e608e: all four projects "no vulnerable packages", `npm audit` 0 vulnerabilities, so nothing to file)

## Notes

- 2026-12-03: created.
- 2026-12-03: implemented: `dependency-scan` CI job, `.github/dependabot.yml`, docs/dev.md + AGENTS.md updated.
- 2026-12-04: Defence round 1 (D1-D4): NuGet gate rewritten as `.github/scripts/check-nuget-vulns.sh` over `dotnet list ... --format json` (pipefail, fails on High/Critical in any advisory row, errors, missing/invalid output); CI self-tests it on fixtures incl. a multi-advisory High case; criterion text updated.
