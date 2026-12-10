---
title: "dotnet publish output lacks EmailTemplates"
status: todo
priority: p2
initiative: release
phase: 5
created: 2026-12-10
---

## Context

Found by `migration-guide`: `dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist` has no `EmailTemplates` folder, so `dotnet dist/QueryTree.dll` (README) cannot send scheduled or invite emails. The Docker image copies it separately; `docs/upgrading.md` says to copy it by hand.

## Acceptance criteria

- [ ] `dotnet publish` output contains `EmailTemplates` and a scheduled email sends from `dotnet dist/QueryTree.dll`
- [ ] `docs/upgrading.md` and AGENTS.md no longer say to copy it by hand

## Notes

- 2026-12-10: created.
