---
title: "Fix MySQL result ordering lost in derived table"
status: done
priority: p2
initiative: engine-review
phase: 4
depends_on: [real-database-test-matrix]  # wontfix: split into real-database-matrix-plain/ci/ssh; a local MySQL was enough here
created: 2026-12-06
updated: 2026-12-07
branch: task/fix-mysql-result-ordering
pr: PRNUM
---

## Context

Split from `fix-engine-sql-problems-found-by-the-coverage-tests`. A Sort node's `ORDER BY` inside a
derived table may be ignored by MySQL when other nodes wrap it. It must be checked and fixed against
a real MySQL (docker compose), which is why it waits on `real-database-test-matrix`.

## Acceptance criteria

- [x] Reproduce against real MySQL: sorted data feeding a later node keeps its order (or not)
- [x] Fix so the final result is ordered as the Sort node says, with an engine test and a live check

## Notes

- 2026-12-06: created by splitting the engine SQL problems task.
- 2026-12-07: reproduced on MySQL 8.4: a Sort followed by Filter/Select/Join lost its order (on every dialect, the order was only written when the Sort itself was fetched; MySQL also drops ORDER BY in derived tables). Fixed by carrying the Sort order through row-preserving nodes and writing it once on the outermost query; Tests/SortOrderTests.cs. Live-checked on MySQL only (PostgreSQL/SQL Server covered by unit tests).
- 2026-12-07: follow-up `keep-sort-order-through-select-dropping-sort-column` for the case where a later Select drops the sort column.
