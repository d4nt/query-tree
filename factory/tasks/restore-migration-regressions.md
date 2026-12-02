---
title: "Restore settings lost in the .NET 6 migration: RunHangfire and usersettings.json"
status: in-progress
branch: task/restore-migration-regressions
updated: 2026-12-02
priority: p1
initiative: release
phase: 5
created: 2026-11-30
tags: [config, scheduling, regression]
---

## Context

Found while refreshing the docs (`docs-refresh`). Before the .NET 6 migration (`1d51cdb`),
`Program.Main` always set `RunHangfire=true` (only the EF tooling host set it to false) and the
host loaded `usersettings.json` as an optional override. The minimal-hosting `Program.cs` does
neither:

- **Scheduled reports are never sent** unless someone sets `RunHangfire=true` themselves: the
  recurring job is stored (`HangFire.Hash` has `recurring-job:<id>` with its cron), but no
  Hangfire server runs (`HangFire.Server` is empty). Nothing in `appsettings.json`, the
  Dockerfile or `docker-compose.yml` sets it. That breaks a core flow ("Schedule a report").
- **`Web/usersettings.json` is ignored**, although `.gitignore`, `AGENTS.md` and older docs
  describe it as the local override file.
- **The Hangfire dashboard (`/hangfire`) is unreachable**: `HangfireAuthorizationFilter` requires
  a `Role=Admin` claim that no account is ever given (and with `RunHangfire` unset the path falls
  through to the SPA).

The docs now describe the current behaviour (set `RunHangfire=true`, use environment variables)
and point here.

## Acceptance criteria

- [ ] The Hangfire server runs by default in the web app (`RunHangfire` defaults to true; `false` still turns it off, and the ApiTests keep it off)
- [ ] `usersettings.json` is loaded as an optional override, ranked above `appsettings*.json` and below environment variables and the command line
- [ ] The `/hangfire` dashboard is either usable by the right people (e.g. organisation admins or an install-wide admin) or removed; decide and document
- [ ] ApiTests cover the defaults (Hangfire server registered; a `usersettings.json` value is read)
- [ ] `docs/scheduling.md`, `docs/customizing.md`, `docs/dev.md`, `docs/docker.md` and `AGENTS.md` updated to match

## Notes

- 2026-11-30: created from findings while refreshing the docs (`docs-refresh`); verified on a
  local run (recurring job stored, zero Hangfire servers; `usersettings.json` never added to configuration).
- 2026-12-02: started on `task/restore-migration-regressions`.
