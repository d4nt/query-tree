---
title: "Restore settings lost in the .NET 6 migration: RunHangfire and usersettings.json"
status: done
pr: 10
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

- [x] The Hangfire server runs by default in the web app (`RunHangfire` defaults to true; `false` still turns it off, and the ApiTests keep it off)
- [x] `usersettings.json` is loaded as an optional override, ranked above `appsettings*.json` and below environment variables and the command line
- [x] The `/hangfire` dashboard is either usable by the right people (e.g. organisation admins or an install-wide admin) or removed; decide and document — removed: it is install-wide and there is no install-wide admin role (see docs/scheduling.md)
- [x] ApiTests cover the defaults (Hangfire server registered; a `usersettings.json` value is read)
- [x] `docs/scheduling.md`, `docs/customizing.md`, `docs/dev.md`, `docs/docker.md` and `AGENTS.md` updated to match

## Notes

- 2026-11-30: created from findings while refreshing the docs (`docs-refresh`); verified on a
  local run (recurring job stored, zero Hangfire servers; `usersettings.json` never added to configuration).
- 2026-12-02: started on `task/restore-migration-regressions`.
- 2026-12-02: PR #10 — Hangfire server on by default (`RunHangfire=false` opts out), `usersettings.json` loaded above appsettings and below env/command line (`Web/Api/HostConfiguration.cs`), `/hangfire` dashboard and `HangfireAuthorizationFilter` removed; 12 ApiTests; docs updated.
- 2026-12-02: fix turn for Defence round 1 — D1: `usersettings.json` is never published (`CopyToPublishDirectory="Never"` in `Web/QueryTree.csproj`) and is excluded from Docker context (`.dockerignore`), so `customizing.md`'s "isn't overwritten when you deploy" stays true; D2: invalid `RunHangfire` values (`1`, `yes`, `off`, `tru`) now tested to throw.
- 2026-12-02: CI `HangfireServer_RunsByDefault` failed once on the runner (not reproducible locally in 8 full runs, also under CPU load); the server-registration wait was raised to 90s and the failure message now says how long it waited (that was a guess; see the next note).
- 2026-12-03: fix turn for Defence round 2 — D3: the CI failure was a race, not a slow runner: Hangfire's `AddHangfire` resolves the process-wide `JobStorage.Current`, so parallel test apps could get another test's storage. `HostConfigurationApiTests` and `ScheduleApiTests` now share a non-parallel xUnit collection (`QueryTreeFactory.HangfireCollection`), and the wait is back to 20s. Production code unchanged (one app per process).
