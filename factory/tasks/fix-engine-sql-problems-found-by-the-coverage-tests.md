---
title: "Fix Engine SQL problems found by the coverage tests"
status: done
priority: p2
initiative: engine-review
phase: 4
tags: [engine, bug]
depends_on: [engine-test-coverage]
created: 2026-12-05
updated: 2026-12-07
branch: claude/epic-newton-1h101j
pr: PRNUM
---

## Context

The `engine-test-coverage` work found these problems and recorded current behaviour in tests
without fixing them (each needs a decision on the right behaviour or a live database to check).

## Acceptance criteria

- [x] "Median" no longer computed as `AVG`: split to `fix-engine-median-aggregation`
- [x] `LastNDays` / `NextNDays` with a non-integer value is rejected or handled; never `WHERE ` with nothing after it
- [x] MySQL result ordering: split to `fix-mysql-result-ordering` (needs real MySQL)
- [x] LIKE operators on numeric columns work on PostgreSQL (cast to text)
- [x] A Sort on a column that no longer exists doesn't emit `ORDER BY Column_-1`

## Notes

- 2026-12-05: created from the engine-test-coverage PR findings.
- 2026-12-06: split. Median (needs a decision) -> `fix-engine-median-aggregation`; MySQL ordering (needs a live MySQL) -> `fix-mysql-result-ordering`. This task keeps the three engine-only fixes: LastNDays/NextNDays, LIKE on numeric columns (PostgreSQL), Sort on a missing column.
- 2026-12-07: done on PR #PRNUM (branch is the session's claude/ branch, not task/<slug>). Non-integer N days throws QueryDefinitionException; PostgreSQL LIKE casts every non-text column to text; Sort skips missing columns (falls back to `Column_0 ASC` so SQL Server paging stays valid).
