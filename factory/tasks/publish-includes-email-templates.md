---
title: "dotnet publish output lacks EmailTemplates"
status: done
priority: p2
initiative: release
phase: 5
created: 2026-12-10
updated: 2026-12-10
branch: task/publish-includes-email-templates
pr: PRNUM
---

## Context

Found by `migration-guide`: `dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist` has no `EmailTemplates` folder, so `dotnet dist/QueryTree.dll` (README) cannot send scheduled or invite emails. The Docker image copies it separately; `docs/upgrading.md` says to copy it by hand.

## Acceptance criteria

- [x] `dotnet publish` output contains `EmailTemplates` (verified); the app reads them from `<app root>/EmailTemplates`, unchanged. An actual email send from the published build was not exercised (no SMTP here)
- [x] `docs/upgrading.md` and AGENTS.md no longer say to copy it by hand

## Notes

- 2026-12-10: created.
- 2026-12-10: done on PR #PRNUM: `Content Include="EmailTemplates\**"` in `Web/QueryTree.csproj`, Dockerfile copy removed, docs/AGENTS updated. ApiTests 233 passed.
