---
title: "Verify box plot quartiles on SQL Server and Snowflake and compare PERCENTILE_CONT with ROW_NUMBER"
status: todo
priority: p3
initiative: release
depends_on: [box-plot-chart]
decisions: [how-a-box-plot-computes-its-quartiles-over-the-full-result]
created: 2026-12-31
---

## Context

Left over from `box-plot-chart` (PR 118): its box plot SQL passed the live matrix on PostgreSQL 16 and MySQL 8.0 but
has never run on SQL Server or Snowflake, and the decision asks for SQL Server's `PERCENTILE_CONT ... OVER` to be
compared with the `ROW_NUMBER()` form on a large table (native unless clearly slower).

## Acceptance criteria

- [ ] `docker/live-db-tests.sh direct` (or the live-db-matrix workflow) passes the box plot test on SQL Server
- [ ] The box plot test passes on a real Snowflake account (`QUERYTREE_SNOWFLAKE_*`)
- [ ] SQL Server `PERCENTILE_CONT` vs the `ROW_NUMBER()` form timed on a large table; result recorded here, and the choice changed if native is clearly slower

## Notes

- 2026-12-31: created.
