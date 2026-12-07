---
title: "Fix Engine Median aggregation"
status: in-progress
priority: p2
initiative: engine-review
phase: 4
decisions: [what-should-the-median-aggregation-do]
created: 2026-12-06
branch: task/fix-engine-median-aggregation
updated: 2026-12-07
---

## Context

Split from `fix-engine-sql-problems-found-by-the-coverage-tests`. "Median" is computed as `AVG`
(`Engine/SummarizeNode.cs` `GetAggStr`). Decision `what-should-the-median-aggregation-do`:
compute a true median on each dialect.

## Acceptance criteria

- [ ] Median is a true median on PostgreSQL, SQL Server and MySQL (not `AVG`), with and without group-by, with tests
- [ ] Results checked against live PostgreSQL, SQL Server and MySQL (odd and even row counts, NULLs)
- [ ] SPA (`Web/Client/src/lib/graph.ts`, Summarize UI and wizard) offers Median, matching the engine

## Notes

- 2026-12-06: created by splitting the engine SQL problems task.
- 2026-12-07: maintainer decided on a true median per dialect; acceptance criteria updated to match.
- 2026-12-07: started.
