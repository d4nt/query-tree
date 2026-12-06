---
title: "Fix MySQL result ordering lost in derived table"
status: todo
priority: p2
initiative: engine-review
phase: 4
depends_on: [real-database-test-matrix]
created: 2026-12-06
---

## Context

Split from `fix-engine-sql-problems-found-by-the-coverage-tests`. A Sort node's `ORDER BY` inside a
derived table may be ignored by MySQL when other nodes wrap it. It must be checked and fixed against
a real MySQL (docker compose), which is why it waits on `real-database-test-matrix`.

## Acceptance criteria

- [ ] Reproduce against real MySQL: sorted data feeding a later node keeps its order (or not)
- [ ] Fix so the final result is ordered as the Sort node says, with an engine test and a live check

## Notes

- 2026-12-06: created by splitting the engine SQL problems task.
