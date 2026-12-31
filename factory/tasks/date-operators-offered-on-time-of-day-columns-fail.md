---
title: "Date operators offered on time-of-day columns fail"
status: done
priority: p3
initiative: engine-review
tags: [engine, spa, bug]
branch: task/date-operators-offered-on-time-of-day-columns-fail
pr: 120
created: 2026-11-30
updated: 2026-12-31
---

## Context

Found in the review of PR #3 (`fix-next-24-hours-filter`). The SPA offers every `dateOnly` filter
operator to any column that `isDateType` matches (`Web/Client/src/lib/util.ts`, `/date|time/i`).
That includes pure time-of-day types (`time`, `time without time zone`, SQL Server `time`). The
relative-date SQL in `Engine/FilterNode.cs` doesn't work on those columns: PostgreSQL can't cast
`time` to `date` (the day-window operators), and SQL Server can't compare `time` with `datetime`
(the 24-hour windows). The user gets a database error in the preview instead of a sensible choice
of operators.

The same review raised a related question (N4): on a plain `date` column, "in the last/next 24 hours"
compares the date as midnight, so "in the next 24 hours" leaves out rows dated today (while "in the next
7 days" includes them). Whether date-only columns should get day semantics for the 24-hour operators
is a product call to settle while doing this task.

## Acceptance criteria

- [x] Time-of-day columns are told apart from date / datetime columns in the SPA (a helper in `src/lib/util.ts` with a unit test)
- [x] Relative-date operators (Last/Next 24 hours, 7 / 90 / N days, this/last/next month) aren't offered for time-of-day columns; comparisons (=, <, >, ...) still are
- [x] A saved filter that already uses one of them on such a column still shows its operator (as `Inspector.tsx` / `WizardPage.tsx` already do for the selected value)
- [x] The 24-hour operators on plain `date` columns behave as chosen (day semantics or the literal 24h window), with engine tests either way

## Notes

- 2026-11-30: created from the PR #3 review (non-blocking finding N2).
- 2026-11-30: added the `date`-column question (review finding N4 on PR #3).
- 2026-12-31: done. `isTimeOfDayType` (`src/lib/util.ts`) and `operatorsFor` (`src/lib/graph.ts`, used by `Inspector.tsx` and `WizardPage.tsx`) keep the relative-date operators off time-of-day columns; an operator already selected stays listed. The value box for these columns is now a text box (`HH:MM`) instead of a date picker, which could only enter a date.
- 2026-12-31: N4: kept the literal 24-hour window on plain `date` columns, the conservative option (no saved report changes its rows; "last/next N days" already has day semantics). Pinned per dialect by `FilterOperatorTests.TwentyFourHoursOnADateColumnIsTheLiteralWindow` and described in `docs/reports.md`. Chosen by the agent, not the maintainer; day semantics would be a new task.
