---
title: "Fix Engine Median aggregation"
status: done
priority: p2
initiative: engine-review
phase: 4
decisions: [what-should-the-median-aggregation-do]
created: 2026-12-06
branch: task/fix-engine-median-aggregation
pr: 42
updated: 2026-12-07
---

## Context

Split from `fix-engine-sql-problems-found-by-the-coverage-tests`. "Median" is computed as `AVG`
(`Engine/SummarizeNode.cs` `GetAggStr`). Decision `what-should-the-median-aggregation-do`:
compute a true median on each dialect.

## Acceptance criteria

- [x] Median is a true median on PostgreSQL, SQL Server and MySQL (not `AVG`), with and without group-by, with tests
- [x] Results checked against live PostgreSQL, SQL Server and MySQL (odd and even row counts, NULLs)
- [x] SPA (`Web/Client/src/lib/graph.ts`, Summarize UI and wizard) offers Median, matching the engine

## Notes

- 2026-12-06: created by splitting the engine SQL problems task.
- 2026-12-07: maintainer decided on a true median per dialect; acceptance criteria updated to match.
- 2026-12-07: started.
- 2026-12-07: implemented in PR #42; checked on PostgreSQL 16, SQL Server 2022 and MySQL 8.4. Follow-ups: `sql-server-average-of-an-integer-column-truncates`, `refuse-total-and-average-of-non-number-columns`.
