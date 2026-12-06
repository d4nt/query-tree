---
title: "Redirect legacy email links to SPA routes"
status: todo
priority: p2
initiative: release
created: 2026-12-06
---

## Context

Scheduled emails created in the legacy UI hold `/legacy/Queries/Details/{id}` (or `/Queries/Details/{id}`) links inside stored Hangfire jobs. With the legacy UI removed (PR #37) those links reach the SPA's Not Found page. Found in the PR #37 review (D3).

## Acceptance criteria

- [ ] The SPA redirects `/legacy/Queries/Details/:id` and `/Queries/Details/:id` to `/reports/:id`, with a unit or e2e test
- [ ] Alternatively (or as well), stored jobs are re-registered with `SpaLinks` URLs

## Notes

- 2026-12-06: created.
