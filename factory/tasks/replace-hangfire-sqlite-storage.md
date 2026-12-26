---
title: "Replace Hangfire.SQLite storage (every worker gets each job)"
status: todo
priority: p3
initiative: release
phase: 5
created: 2026-12-10
---

## Context

Found by `migration-guide`: Hangfire.SQLite 1.4.2 hands each job to every one of the 20 workers. Emails are now protected by a singleton duplicate guard, but other jobs still run once per worker.

## Acceptance criteria

- [ ] A recurring job runs once per fire with the chosen storage (test)
- [ ] Existing installs' stored Hangfire jobs keep working (see `migration-guide`)

## Notes

- 2026-12-10: created.
- 2026-12-26: `live-email-delivery-check` found this also hid failures (a skipping worker marked the
  failed job succeeded), and set the job server to one worker on SQLite
  (`HostConfiguration.ConfigureHangfireServer`). A job now runs once per fire on SQLite, with a test
  (`HangfireServer_OnSqlite_RunsAJobOnce_AndRecordsItsFailure`). What's left here is whether the storage
  still needs replacing (sending reports in parallel, or several processes on one SQLite file).
