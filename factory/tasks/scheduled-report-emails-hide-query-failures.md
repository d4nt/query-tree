---
title: "Scheduled report emails hide query failures"
status: todo
priority: p2
initiative: release
use_case: "Schedule a report"
phase: 5
depends_on: [security-csrf-authz-tests]
created: 2026-12-03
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

- [ ] `ScheduledEmailManager` takes `DbManager` from DI
- [ ] A report that fails to run sends no email with an empty spreadsheet; the test-email endpoint returns
      the failure (`502 upstream_error` / `422 invalid_definition`, like `results`) and the Hangfire job
      logs it (and fails the job so the schedule shows the last run as failed)
- [x] The delivery dedupe is either a working singleton or removed, with an API test either way
      (done in PR #47: singleton, failed sends clear the mark; tests in `ScheduleApiTests`)

## Notes

- 2026-12-03: created.
- 2026-12-10: third criterion done by PR #47 (`migration-guide`); the other two remain, so the task stays todo.
