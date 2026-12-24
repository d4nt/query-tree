---
title: "Stable paging when the sort column has ties"
status: todo
priority: p2
initiative: engine-review
created: 2026-12-24
---

## Context

Found in dbmanager-performance-review (PR #90). When the sort column has ties, paging with a non-unique ORDER BY can repeat or skip rows between pages: MySQL (`LIMIT`) returned 1,573 distinct rows out of 2,000 over 20 pages, SQL Server `ROW_NUMBER()` repeated 12; PostgreSQL `ROW_NUMBER()` was fine. Snowflake not checked.

## Acceptance criteria

- [ ] A tie-breaker column is added to the outermost ORDER BY for paged results on every dialect
- [ ] A live-matrix test pages 20 pages over a tied sort column and gets every row exactly once

## Notes

- 2026-12-24: created.
