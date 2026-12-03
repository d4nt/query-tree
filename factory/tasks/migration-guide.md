---
title: Upgrade guide for existing QueryTree installs
status: todo
priority: p1
initiative: release
phase: 5
use_case: Existing users upgrade
tags: [docs, compatibility]
depends_on: [versioned-query-schema]
created: 2026-11-30
---

## Context

Existing installs run the 2017-era app on .NET Core with its own EF migrations. Phase 1 deleted
those migrations and generated a single new `Initial` migration, so an existing database will
not upgrade by itself. Users also have saved queries, Hangfire jobs, AES-CBC encrypted secrets
and a keyfile. They need a tested, documented path.

## Acceptance criteria

- [ ] Tested on a database created by the last legacy release (SQLite and SQL Server):
      schema upgrade, saved reports open and run, schedules still fire, secrets still decrypt
- [ ] If the schema can't be migrated automatically, a script or startup step that bridges it
- [ ] `docs/upgrading.md`: backup, keyfile, config changes (`usersettings.json`), Docker volume, rollback
- [ ] Linked from the README and the release notes

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5). Raised to p1: without it, existing
  users can't move to the new version.
- 2026-12-02: from `restore-migration-regressions` (PR #10), the guide must cover: `usersettings.json` now loads in every environment (pre-.NET 6 it loaded only in Development); `RunHangfire` defaults to on and any value other than true/false stops startup; the `/hangfire` dashboard was removed.
