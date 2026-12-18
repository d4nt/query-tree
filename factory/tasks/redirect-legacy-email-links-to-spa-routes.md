---
title: "Redirect legacy email links to SPA routes"
status: done
priority: p2
initiative: release
created: 2026-12-06
updated: 2026-12-18
branch: task/redirect-legacy-email-links-to-spa-routes
pr: 71
---

## Context

Scheduled emails created in the legacy UI hold `/legacy/Queries/Details/{id}` (or `/Queries/Details/{id}`) links inside stored Hangfire jobs. With the legacy UI removed (PR #37) those links reach the SPA's Not Found page. Found in the PR #37 review (D3).

## Acceptance criteria

- [x] The SPA redirects `/legacy/Queries/Details/:id` and `/Queries/Details/:id` to `/reports/:id`, with a unit or e2e test
- [x] Alternatively (or as well), stored jobs are re-registered with `SpaLinks` URLs — not applicable: the send-time rewrite (`SpaLinks.UpgradeLegacyLink`) plus the SPA redirect cover stored jobs

## Notes

- 2026-12-06: created.
- 2026-12-09: partly covered by `migration-guide`: scheduled emails sent from legacy Hangfire jobs now rewrite `/Queries/Details/{id}` to `/reports/{id}` at send time (`SpaLinks.UpgradeLegacyLink`). Links in emails sent before the upgrade (and `/legacy/...` links) still need the SPA redirect.
- 2026-12-18: SPA routes `/legacy/Queries/Details/:id` and `/Queries/Details/:id` redirect to `/reports/:id` (`LegacyReportRedirect`, `lib/legacyLinks.ts`, unit tests). Takes effect on merge.
- 2026-12-18: answered D1: `docs/upgrading.md` (*Scheduled reports*) now says old email links redirect to `/reports/:id`.
