---
title: "Fix Engine SQL problems found by the coverage tests"
status: todo
priority: p2
initiative: engine-review
phase: 4
tags: [engine, bug]
depends_on: [engine-test-coverage]
created: 2026-12-05
---

## Context

The `engine-test-coverage` work found these problems and recorded current behaviour in tests
without fixing them (each needs a decision on the right behaviour or a live database to check).

## Acceptance criteria

- [ ] "Median" no longer computed as `AVG` (or the option is removed/renamed), with tests
- [ ] `LastNDays` / `NextNDays` with a non-integer value is rejected or handled; never `WHERE ` with nothing after it
- [ ] MySQL result ordering holds (`ORDER BY` not lost inside the derived table), checked against real MySQL
- [ ] LIKE operators on numeric columns work on PostgreSQL (cast to text)
- [ ] A Sort on a column that no longer exists doesn't emit `ORDER BY Column_-1`

## Notes

- 2026-12-05: created from the engine-test-coverage PR findings.
