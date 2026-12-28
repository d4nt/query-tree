---
title: "Add a box plot chart"
status: todo
priority: p3
initiative: release
use_case: "Build a report"
phase: 6
depends_on: [more-chart-types]
decisions: [how-a-box-plot-computes-its-quartiles-over-the-full-result]
created: 2026-12-27
updated: 2026-12-28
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

- [ ] Box plot node in the builder palette with inspector settings, validation, preview and the report page
- [ ] Correct quartiles over the full result (not just the rows loaded in the browser), on all supported databases or with a clear message where unsupported
- [ ] Engine accepts the node type; engine tests cover it; old reports load unchanged
- [ ] graph.ts unit tests; a check that it renders; `docs/advanced.md` lists it with a screenshot

## Notes

- 2026-12-27: created.
- 2026-12-28: start-task found a product decision is needed first (quartile computation across dialects); created decision `how-a-box-plot-computes-its-quartiles-over-the-full-result` (recommends one portable window-function SQL). Task stays todo until it is decided.
