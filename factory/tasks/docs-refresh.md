---
title: Update the docs/ guides for the new UI and stack
status: todo
priority: p2
initiative: release
phase: 5
tags: [docs]
depends_on: [docker-image-refresh]
created: 2026-11-30
---

## Context

`docs/dev.md` and `docs/api.md` were updated in Phase 3. The rest (`advanced.md`,
`autojoin.md`, `customizing.md`, `docker.md`, `mail.md`, `password-manager.md`, `readme.md`,
`scheduling.md`, `sharing.md`, `teams.md`) still describe the jQuery UI and/or the old stack.

## Acceptance criteria

- [ ] Each guide checked against the running SPA; screenshots replaced or removed
- [ ] `docs/docker.md` matches the verified image (`docker-image-refresh`)
- [ ] No references to removed packages, .NET 6, CircleCI, or the `/legacy` pages as the main UI
- [ ] README links only to guides that exist

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
