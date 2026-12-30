---
title: "Whether to replace Hangfire.SQLite storage"
status: implemented
tasks: [replace-hangfire-sqlite-storage]
created: 2026-12-27
decided: 2026-12-29
---

## Context

Hangfire.SQLite 1.4.2 hands each job to every idle worker. Emails have a duplicate guard, and
`HostConfiguration.ConfigureHangfireServer` now runs one worker on the SQLite data store, so a job
runs once per fire (tested). What remains: that limits sending to one report at a time, and the
storage package is a lightly maintained third-party one that is unsafe with several processes on
one SQLite file. Replacing it is a migration risk for existing installs' stored jobs.

## Options

1. **Keep Hangfire.SQLite with one worker; document the limits** (one process per SQLite file,
   reports sent serially). No migration risk; the task's first criterion is already met.
2. **Store Hangfire jobs in the EF data store tables** (own small storage, or a maintained package):
   parallel sending and multi-process safe, but needs a migration path for stored jobs and more code.
3. **Drop Hangfire for a simple in-process scheduler on the data store**: least dependencies, but
   loses retries, and rewrites `ScheduleManager`.

## Recommendation

Option 1; revisit only if serial sending proves too slow or multi-process SQLite is needed.
Then the task becomes `wontfix`/done with a docs note.

## Decision

**Option 1: keep Hangfire.SQLite with one worker and document the limits, with SQL Server as the
recommended data store for production.** Chosen by the maintainer on 2026-12-29. The docs must
emphasise that production and enterprise installs should keep QueryTree's own database on SQL Server
(`Customization:DataStore=MSSqlServer`), which avoids both limits: it uses Hangfire's own SQL Server
storage, with several workers, and several instances can share it.

## Consequences

SQLite stays the default data store, sending one report at a time from one process per file. Changing
`DataStore` on an existing install starts with an empty database: there is no documented way to copy
the data across, so the docs should advise choosing SQL Server from the start.
`replace-hangfire-sqlite-storage` becomes the docs change that carries this out.
