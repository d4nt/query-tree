---
title: Remove the legacy jQuery/Razor UI
status: done
priority: p1
initiative: release
phase: 5
tags: [cleanup]
decisions: [legacy-ui-removal]
created: 2026-11-30
updated: 2026-12-06
branch: task/remove-legacy-ui
pr: 37
---

## Context

The SPA is the UI; the legacy MVC UI still runs under `/legacy/...` for side-by-side comparison.
Removing it deletes `Web/Views`, `Web/Scripts`, `Web/Styles` (if the SPA doesn't use it), the legacy
`ApiController`, the MVC page controllers and the `/legacy` route, plus code only they use
(e.g. `DbManager.GetJoinStructure`, marked legacy-only). The `/Account/*` routes are still used by
Identity cookie redirects, so check those before removing them. Decided: remove it now
(`factory/decisions/legacy-ui-removal.md`). Start from `master` once PR #1 (the SPA) has merged.

## Acceptance criteria

- [x] Legacy views, scripts, styles, controllers and the `/legacy` route removed; the build has no dead references
- [x] Identity redirects (login path, access denied) point at SPA routes
- [x] All test suites + E2E green; `dotnet publish` output no longer ships legacy assets
- [x] No state-changing legacy route is left without anti-forgery: the MVC page actions `TeamController.Invite`/`Edit`, `SshKeyFileController.Upload`, `HomeController.Model` and the legacy jQuery `/api` POSTs in `ApiController.cs` (connections/test, cache, Schedule, getquerydata) are deleted with the legacy UI (or, if any survives, gets `[ValidateAntiForgeryToken]`)
- [x] AGENTS.md, docs and `Web/Program.cs` comments updated

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-11-30: decision `legacy-ui-removal` decided (remove now); task unblocked, waiting only on PR #1 merging.
- 2026-12-03: added an acceptance criterion from the PR #12 review: the legacy routes with no anti-forgery (`TeamController.Invite`/`Edit`, `SshKeyFileController.Upload`, `HomeController.Model`, legacy `/api` POSTs) must go with the legacy UI.
- 2026-12-06: raised to p1 by the maintainer: removing the legacy code first leaves less to review in
  `security-review` and less to work around in `versioned-query-schema`.
- 2026-12-06: legacy UI removed on task/remove-legacy-ui (PR opened). Privacy policy link dropped (boilerplate from the old hosted service); follow-up task `optional-configurable-privacy-terms-link-on-sign-in-pages`.
- 2026-12-06: answered Defence round 1: D1 criterion restored and ticked (CI e2e passed on head 5ebee54; Web/ has no Views, Scripts or Styles folders, so publish cannot ship them); D2 follow-up task `optional-configurable-privacy-terms-link-on-sign-in-pages` added, unrelated Dockerfile remark removed; D3 follow-up task `redirect-legacy-email-links-to-spa-routes` added for stored scheduled-email links.
