---
title: "Run scheduled reports in a stated time zone"
status: done
priority: p2
initiative: release
phase: 5
branch: task/schedule-time-zone
pr: 66
created: 2026-11-30
updated: 2026-12-15
use_case: Schedule a report
tags: [scheduling]
---

## Context

The schedule dialog asks for a "Time (24h, server time)", but `ScheduleManager.AddOrUpdateJob`
registers the Hangfire recurring job with `new RecurringJobOptions()`, whose time zone is UTC.
A report scheduled for 08:00 on a server in another time zone arrives at 08:00 UTC. Found while
refreshing the docs; `docs/scheduling.md` currently says times are UTC.

## Acceptance criteria

- [x] Schedules run in a stated time zone: either the server's local zone (as the UI says), a configurable zone, or UTC with the UI saying so
- [x] The schedule dialog and the "next send" text show the zone
- [x] Existing schedules keep firing (the zone stays UTC, so nothing to re-register; the job now states it explicitly)
- [x] Test for the cron/time-zone registration; `docs/scheduling.md` updated

## Notes

- 2026-11-30: created from findings while refreshing the docs (`docs-refresh`).
- 2026-12-15: chose UTC with the UI saying so (the criteria allow it; it keeps existing schedules unchanged). `ScheduleManager` sets `TimeZone = ScheduleTimeZone` (UTC); the dialog label, next/last send times and docs say UTC; test asserts the job options. PR #66.
- 2026-12-15: Defence round 1 (D1–D3): `describeSchedule` now states UTC, `docs/api.md` states UTC for `time`/`nextRun`/`lastRun`, e2e expectation updated. D1 (retake `docs/images/schedule.png`) not done: no .NET SDK or Docker in this run.
- 2026-12-16: D1 done: retook `docs/images/schedule.png` from the running SPA (seeded PostgreSQL) showing "Time (24h, UTC)". Full e2e 7/7, ApiTests, Tests, SPA suites green.
- 2026-12-16: Defence round 2 (D4): restored `Web/Client/package-lock.json` to its master content (an older npm had dropped the `libc` entries); `npm ci`, typecheck and unit tests green.
