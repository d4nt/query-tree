---
title: "Document SQLite's job limits and recommend SQL Server for production"
status: done
priority: p3
decisions: [replace-hangfire-sqlite-decision]
initiative: release
phase: 5
created: 2026-12-10
updated: 2026-12-30
branch: task/replace-hangfire-sqlite-storage
pr: 115
---

## Context

Found by `migration-guide`: Hangfire.SQLite 1.4.2 hands each job to every one of the 20 workers. Emails are now protected by a singleton duplicate guard, but other jobs still run once per worker.

`replace-hangfire-sqlite-decision` keeps Hangfire.SQLite with one worker, so what's left is
documentation. No code change is needed.

## Acceptance criteria

- [x] A recurring job runs once per fire on SQLite (`HangfireServer_OnSqlite_RunsAJobOnce_AndRecordsItsFailure`)
- [x] `docs/customizing.md` (*DataStore*) says prominently that production and enterprise installs should
      use SQL Server for QueryTree's own database, and that this avoids the SQLite limits
- [x] The SQLite limits are documented: reports are sent one at a time, and only one QueryTree process
      may use each SQLite file
- [x] The docs say that changing `DataStore` doesn't bring existing data across, so choose SQL Server from
      the start
- [x] `README.md`, `docs/docker.md` and `docs/scheduling.md` point to that recommendation

## Notes

- 2026-12-10: created.
- 2026-12-26: `live-email-delivery-check` found this also hid failures (a skipping worker marked the
  failed job succeeded), and set the job server to one worker on SQLite
  (`HostConfiguration.ConfigureHangfireServer`). A job now runs once per fire on SQLite, with a test
  (`HangfireServer_OnSqlite_RunsAJobOnce_AndRecordsItsFailure`). What's left here is whether the storage
  still needs replacing (sending reports in parallel, or several processes on one SQLite file).
- 2026-12-27: factory run: whether to replace the storage at all is a product choice; recorded as decision `replace-hangfire-sqlite-decision`. Task stays `todo` pending it.
- 2026-12-29: `replace-hangfire-sqlite-decision` decided (option 1: keep Hangfire.SQLite, recommend SQL
  Server for production and enterprise installs). Rewritten as a docs task; the storage isn't replaced,
  so the criterion about keeping stored jobs working no longer applies. Ready to start.
- 2026-12-30: factory run: docs written (customizing, README, docker, scheduling); done on the PR, takes effect on merge.
- 2026-12-30: answered the Defence's D1: the SQLite trailing `;` sentence is its own paragraph again, outside
  the callout in `docs/customizing.md`.
