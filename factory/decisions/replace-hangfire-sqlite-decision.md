---
title: "Whether to replace Hangfire.SQLite storage"
status: open
tasks: [replace-hangfire-sqlite-storage]
created: 2026-12-27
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

(open)
