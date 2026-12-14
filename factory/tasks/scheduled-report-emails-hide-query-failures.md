---
title: "Scheduled report emails hide query failures"
status: done
priority: p2
initiative: release
use_case: "Schedule a report"
phase: 5
depends_on: [security-csrf-authz-tests]
branch: task/scheduled-report-emails-hide-query-failures
pr: 62
created: 2026-12-03
updated: 2026-12-14
---

## Context

Found while writing the authorisation matrix (`security-csrf-authz-tests`).
`ScheduledEmailManager.BuildScheduledEmail` (used by the Hangfire job and by
`POST /api/v1/queries/{id}/schedule/test`):

- builds its own `new DbManager(...)` instead of taking the registered service, so tests (and any
  replacement registered in DI) can't stand in for the user's database;
- ignores `QueryResponse.Status`: when the report fails (database unreachable, query rejected) it
  still emails an empty spreadsheet, and the test-email endpoint answers `204` as if it worked;
- dedupes with `IEmailSenderService.TrySetDelivered(queryId)`, but `EmailSenderService` is registered
  as transient, so the 60-second "already delivered" map is new on every resolve and dedupes nothing.
  If the dedupe is meant to work it needs a singleton; if not, remove it (note that it is keyed by
  query id, so a test email would also suppress a real scheduled send within the window).

## Acceptance criteria

- [x] `ScheduledEmailManager` takes `DbManager` from DI
- [x] A report that fails to run sends no email with an empty spreadsheet; the test-email endpoint returns
      the failure (`502 upstream_error` / `422 invalid_definition`, like `results`) and the Hangfire job
      logs it (and fails the job so the schedule shows the last run as failed)
- [x] The delivery dedupe is either a working singleton or removed, with an API test either way
      (done in PR #47: singleton, failed sends clear the mark; tests in `ScheduleApiTests`)

## Notes

- 2026-12-03: created.
- 2026-12-10: third criterion done by PR #47 (`migration-guide`); the other two remain, so the task stays todo.
- 2026-12-14: in progress on `task/scheduled-report-emails-hide-query-failures`. Criteria 1 and 2
  done: `ScheduledEmailManager` takes the registered `DbManager`; saved reports run through the
  shared `DbManager.GetSavedQueryData` (also behind `results` / `export`), and a failed run throws
  `ReportRunException` (`ReportDefinitionException` for an unrunnable definition) instead of
  emailing; the test-email endpoint maps it with the shared `ReportFailure` (502 / 422); the job
  logs and rethrows, Hangfire retries database failures but not definition failures
  (`AutomaticRetry(ExceptOn = ...)`). Tests in `ScheduleApiTests` (SQLite user database, captured
  mail); docs/api.md and docs/scheduling.md updated.
- 2026-12-14: PR #62 opened; task is done once it merges.
- 2026-12-14: Defence round 1 (D1, D2): the `AutomaticRetry` exemption was only on the interface
  method, which Hangfire never reads for the stored job; it is now on `ScheduledEmailManager.BuildScheduledEmail`
  too, and the test builds the job through `ScheduleManager.AddOrUpdateJob` and checks the filters Hangfire resolves.
