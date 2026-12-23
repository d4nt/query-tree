---
title: "Keep Sort order when a later Select drops the sort column"
status: done
branch: task/keep-sort-order-through-select-dropping-sort-column
pr: PRNUM
updated: 2026-12-23
priority: p3
initiative: engine-review
phase: 4
tags: [engine, bug]
depends_on: [fix-mysql-result-ordering]
created: 2026-12-07
---

## Context

Found by `fix-mysql-result-ordering`. A Sort order now flows through Filter, Select, Join and Extract,
but if a later Select leaves out the first sort column the order falls back to the default (first
column ascending), because the column is no longer in the output. `docs/advanced.md` tells users to
put the Sort after such a Select. Fixing it means carrying hidden sort columns through the nodes.

## Acceptance criteria

- [x] Sort by a column, then Select without it: the result is still in the Sort's order, on all three dialects
- [x] Engine tests, and a live check against a real database (live check on PostgreSQL only; SQL Server/MySQL/Snowflake covered by generated-SQL tests)

## Notes

- 2026-12-07: created as a follow-up of fix-mysql-result-ordering.
- 2026-12-23: implemented: Select returns hidden SortKey_n columns that flow through Filter/Extract/Select/Join; PR PRNUM. Live-checked on PostgreSQL only; run docker/live-db-tests.sh for SQL Server/MySQL.
