---
title: "Date operators offered on time-of-day columns fail"
status: todo
priority: p3
initiative: engine-review
tags: [engine, spa, bug]
created: 2026-11-30
---

## Context

Found in the review of PR #3 (`fix-next-24-hours-filter`). The SPA offers every `dateOnly` filter
operator to any column that `isDateType` matches (`Web/Client/src/lib/util.ts`, `/date|time/i`).
That includes pure time-of-day types (`time`, `time without time zone`, SQL Server `time`). The
relative-date SQL in `Engine/FilterNode.cs` doesn't work on those columns: PostgreSQL can't cast
`time` to `date` (the day-window operators), and SQL Server can't compare `time` with `datetime`
(the 24-hour windows). The user gets a database error in the preview instead of a sensible choice
of operators.

## Acceptance criteria

- [ ] Time-of-day columns are told apart from date / datetime columns in the SPA (a helper in `src/lib/util.ts` with a unit test)
- [ ] Relative-date operators (Last/Next 24 hours, 7 / 90 / N days, this/last/next month) aren't offered for time-of-day columns; comparisons (=, <, >, ...) still are
- [ ] A saved filter that already uses one of them on such a column still shows its operator (as `Inspector.tsx` / `WizardPage.tsx` already do for the selected value)

## Notes

- 2026-11-30: created from the PR #3 review (non-blocking finding N2).
