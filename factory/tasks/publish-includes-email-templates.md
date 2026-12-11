---
title: "dotnet publish output lacks EmailTemplates"
status: done
priority: p2
initiative: release
phase: 5
created: 2026-12-10
updated: 2026-12-10
branch: task/publish-includes-email-templates
pr: 49
---

## Context

Found by `migration-guide`: `dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist` has no `EmailTemplates` folder, so `dotnet dist/QueryTree.dll` (README) cannot send scheduled or invite emails. The Docker image copies it separately; `docs/upgrading.md` says to copy it by hand.

## Acceptance criteria

- [x] `dotnet publish` output contains `EmailTemplates`, and a scheduled/invite email sends from the published build run the documented way (`cd dist && dotnet QueryTree.dll`; the app resolves templates and the SPA relative to the working directory)
- [x] `docs/upgrading.md` and AGENTS.md no longer say to copy it by hand

## Notes

- 2026-12-10: created.
- 2026-12-10: done on PR #49: `Content Include="EmailTemplates\**"` in `Web/QueryTree.csproj`, Dockerfile copy removed, docs/AGENTS updated. ApiTests 233 passed.
- 2026-12-10: round 1 fix (D1, D2): README.md and AGENTS.md now say `cd dist && dotnet QueryTree.dll` (templates resolve from the content root = working directory). Criterion 1 restored; invite email sent from the published output into a local SMTP sink.
