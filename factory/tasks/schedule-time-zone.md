---
title: "Run scheduled reports in a stated time zone"
status: todo
priority: p2
initiative: release
phase: 5
created: 2026-11-30
use_case: Schedule a report
tags: [scheduling]
---

## Context

The schedule dialog asks for a "Time (24h, server time)", but `ScheduleManager.AddOrUpdateJob`
registers the Hangfire recurring job with `new RecurringJobOptions()`, whose time zone is UTC.
A report scheduled for 08:00 on a server in another time zone arrives at 08:00 UTC. Found while
refreshing the docs; `docs/scheduling.md` currently says times are UTC.

## Acceptance criteria

- [ ] Schedules run in a stated time zone: either the server's local zone (as the UI says), a configurable zone, or UTC with the UI saying so
- [ ] The schedule dialog and the "next send" text show the zone
- [ ] Existing schedules keep firing (re-registered on startup or migration if the zone changes)
- [ ] Test for the cron/time-zone registration; `docs/scheduling.md` updated

## Notes

- 2026-11-30: created from findings while refreshing the docs (`docs-refresh`).
