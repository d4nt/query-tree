---
title: "Add a box plot chart"
status: done
branch: task/box-plot-chart
pr: 118
priority: p3
initiative: release
use_case: "Build a report"
phase: 6
depends_on: [more-chart-types]
decisions: [how-a-box-plot-computes-its-quartiles-over-the-full-result]
created: 2026-12-27
updated: 2026-12-31
---

## Context

Split from `more-chart-types` (maintainer asked for scatter, area and box plots, 2026-11-30).

A box plot needs quartiles per group. Charts are drawn from the first 2,000 rows the report page
loads (`CLIENT_LIMIT` in `ReportPage.tsx`), so computing them in the browser is wrong for larger
results. Compute them in SQL (`PERCENTILE_CONT` exists on PostgreSQL and SQL Server but not MySQL)
or in the backend over the full result. Decide at start (decision file if needed). Reuse the chart
plumbing (Engine node registration, `graph.ts`, inspector, `ChartView.tsx`) added by
`more-chart-types`.

## Acceptance criteria

- [x] Box plot node in the builder palette with inspector settings, validation, preview and the report page
- [x] Correct quartiles over the full result (not just the rows loaded in the browser), on all supported databases or with a clear message where unsupported. Run live: PostgreSQL 16, MySQL 8.0 and SQL Server (live-db-matrix run 52915960503, all targets, no BoxPlot failure). Not run live: Snowflake (no account; follow-up `verify-box-plot-on-sql-server-and-snowflake`)
- [x] Engine accepts the node type; engine tests cover it; old reports load unchanged
- [x] graph.ts unit tests; a check that it renders; `docs/advanced.md` lists it with a screenshot
- [x] Carries out `how-a-box-plot-computes-its-quartiles-over-the-full-result`: native percentile functions
      where they exist, window functions on MySQL, whiskers from minimum to maximum
- [x] The live database matrix requires the same quartiles from the same data on every platform it runs, and
      a middle line equal to Median
- [ ] SQL Server's `PERCENTILE_CONT` is compared with the `ROW_NUMBER()` form on a large table, and the
      result recorded here (not measured: see Notes, 2026-12-31)
- [x] `AGENTS.md` states the principle: compile the user's intent to the platform's own commands where they
      exist; fall back to generic SQL only where they don't, or where they measure clearly slower; test that
      every platform gives the same results

## Notes

- 2026-12-27: created.
- 2026-12-28: start-task found a product decision is needed first (quartile computation across dialects); created decision `how-a-box-plot-computes-its-quartiles-over-the-full-result` (recommends one portable window-function SQL). Task stays todo until it is decided.
- 2026-12-29: quartile decision made (option 2: platform-native percentile functions, window functions on
  MySQL; no outlier points in the first version). Criteria added. Ready to start.
- 2026-12-31: started on branch task/box-plot-chart.
- 2026-12-31: implemented. Engine node `BoxPlotNode` (type `Box Plot`, additive, so `SchemaVersion` stays
  1), builder, report page, docs with a screenshot, tests, and the principle in `AGENTS.md`. SQL per
  platform as decided: the `PERCENTILE_CONT` aggregate on PostgreSQL and Snowflake, `PERCENTILE_CONT ...
  OVER` reduced to one row per group on SQL Server, `ROW_NUMBER()` / `COUNT() OVER` on MySQL.
- 2026-12-31: the live matrix's box plot test passed on PostgreSQL 16 and MySQL 8.0 (local servers with the
  compose seed); at that point SQL Server and Snowflake were not available. (Superseded by the 2026-12-31 round 1 note below: SQL Server has since run.)
- 2026-12-31: **the SQL Server comparison was not measured**, for the same reason, so its criterion stays
  open. The native `PERCENTILE_CONT ... OVER` is used, as the decision says to unless it is clearly slower.
- 2026-12-31: PR 118. Unmeasured SQL Server comparison and SQL Server/Snowflake runs moved to `verify-box-plot-on-sql-server-and-snowflake`.
- 2026-12-31: round 1 of the Defence (D1): dispatched the *Real-database matrix* workflow on this branch
  (run 52915960503, targets `all`). `Preview_BoxPlot_ReturnsTheSameQuartilesOnEveryDatabase` did not fail on
  any target, SQL Server direct included. Snowflake stays unverified (tracked by the follow-up). The run's
  6 failures are in other tests (SSH host-key trust, a legacy SQL Server upgrade count).
