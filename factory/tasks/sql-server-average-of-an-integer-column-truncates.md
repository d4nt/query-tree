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
- [x] Result checked against a live SQL Server (`RealDatabaseMatrixApiTests.Preview_AverageOfIntegerColumn_KeepsTheFraction`, run against the compose SQL Server 2022)

## Notes

- 2026-12-07: created.
- 2026-12-19: SQL Server `AVG` of an integer-typed column is now `AVG(CAST(col AS FLOAT))` (same cast as the median); other dialects and types unchanged. Unit tests updated; live check outstanding.
- 2026-12-19 (round 2): answered D1: SQL Server `AVG` now casts to FLOAT for every input type except decimal/numeric/money/smallmoney/float/real and text, so Average over a Summarize output (Count, Sum of an int, reported as `double`) keeps the fraction; new test `AverageOfSummarizeOutputsKeepsTheFraction`. D2 (live SQL Server) still outstanding: no Docker daemon in the scheduled cloud run; needs `docker/live-db-tests.sh` with an INT-column Average assertion, run by the maintainer or a run with Docker.
- 2026-12-19 (round 3): answered D2: started dockerd in the run, added `Preview_AverageOfIntegerColumn_KeepsTheFraction` (Average of `order_items.quantity` = 2.5; Average of a Count and of a Sum of an int over a Summarize = 1.75 / expected from the seed) and ran it live on SQL Server: passes. D3: criterion ticked.
