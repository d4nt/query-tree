---
title: Update the docs/ guides for the new UI and stack
status: done
pr: 2
branch: task/docs-refresh
updated: 2026-11-30
priority: p2
initiative: release
phase: 5
tags: [docs]
created: 2026-11-30
---

## Context

`docs/dev.md` and `docs/api.md` were updated in Phase 3. The rest (`advanced.md`,
`autojoin.md`, `customizing.md`, `docker.md`, `mail.md`, `password-manager.md`, `readme.md`,
`scheduling.md`, `sharing.md`, `teams.md`) still describe the jQuery UI and/or the old stack.

## Acceptance criteria

- [x] Each guide checked against the running SPA; screenshots replaced or removed
- [x] `docs/docker.md` matches the image (built and run locally: port 8080, data in `/var/lib/querytree`); the full re-test stays with `docker-image-refresh`
- [x] No references to removed packages, .NET 6, CircleCI, or the `/legacy` pages as the main UI
- [x] README links only to guides that exist

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-11-30: started on `task/docs-refresh` (asked for by the maintainer, ahead of
  `docker-image-refresh`). Rewrote the README (with the README part of
  `contributing-and-readme`: CI badge, quick start, current screenshots) and every guide; the four
  empty guides (scheduling, sharing, teams, password-manager) are written, and `docs/reports.md`
  is new. 17 screenshots taken with Chrome from the running SPA against the seeded compose
  PostgreSQL, in `docs/images/`. Bugs found on the way became tasks:
  `restore-migration-regressions` (p1: scheduled emails never send without `RunHangfire=true`;
  `usersettings.json` ignored), `schedule-time-zone`, `email-template-images`.
- 2026-11-30: PR #2 opened.
- 2026-11-30: PR #2 merged.
- 2026-11-30: dropped the dependency on `docker-image-refresh`: the docs were done first (image checked for port and data path); that task still owns the full image re-test and any docker.md follow-up.
