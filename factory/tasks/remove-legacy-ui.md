---
title: Remove the legacy jQuery/Razor UI
status: todo
priority: p2
initiative: release
phase: 5
tags: [cleanup]
decisions: [legacy-ui-removal]
created: 2026-11-30
---

## Context

The SPA is the UI; the legacy MVC UI still runs under `/legacy/...` for side-by-side comparison.
Removing it deletes `Web/Views`, `Web/Scripts`, `Web/Styles` (if the SPA doesn't use it), the legacy
`ApiController`, the MVC page controllers and the `/legacy` route, plus code only they use
(e.g. `DbManager.GetJoinStructure`, marked legacy-only). The `/Account/*` routes are still used by
Identity cookie redirects, so check those before removing them. When to do this is an open decision.

## Acceptance criteria

- [ ] Legacy views, scripts, styles, controllers and the `/legacy` route removed; the build has no dead references
- [ ] Identity redirects (login path, access denied) point at SPA routes
- [ ] All test suites + E2E green; `dotnet publish` output no longer ships legacy assets
- [ ] AGENTS.md, docs and `Web/Program.cs` comments updated

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
