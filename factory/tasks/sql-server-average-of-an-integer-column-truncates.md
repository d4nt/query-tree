---
title: "SQL Server Average of an integer column truncates"
status: todo
priority: p2
initiative: engine-review
created: 2026-12-07
---

## Context

On SQL Server `AVG` of an integer column is integer division: an average of 2.5 is reported as 2
(`SummarizeNode.GetAggStr`, `AVG(Column_n)`). PostgreSQL and MySQL return the fraction. Confirmed
against SQL Server 2022 while checking `fix-engine-median-aggregation`.

## Acceptance criteria

- [ ] Average of integer columns keeps the fraction on SQL Server, without overflowing on large `bigint` values, with tests
- [ ] Result checked against a live SQL Server

## Notes

- 2026-12-07: created.
