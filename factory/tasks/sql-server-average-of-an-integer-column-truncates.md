---
title: "SQL Server Average of an integer column truncates"
status: done
pr: 74
branch: task/sql-server-average-of-an-integer-column-truncates
updated: 2026-12-19
priority: p2
initiative: engine-review
created: 2026-12-07
---

## Context

On SQL Server `AVG` of an integer column is integer division: an average of 2.5 is reported as 2
(`SummarizeNode.GetAggStr`, `AVG(Column_n)`). PostgreSQL and MySQL return the fraction. Confirmed
against SQL Server 2022 while checking `fix-engine-median-aggregation`.

## Acceptance criteria

- [x] Average of integer columns keeps the fraction on SQL Server, without overflowing on large `bigint` values, with tests
- [ ] Result checked against a live SQL Server (not done: no Docker daemon in the scheduled cloud run; run `docker/live-db-tests.sh` or check by hand before merge)

## Notes

- 2026-12-07: created.
- 2026-12-19: SQL Server `AVG` of an integer-typed column is now `AVG(CAST(col AS FLOAT))` (same cast as the median); other dialects and types unchanged. Unit tests updated; live check outstanding.
