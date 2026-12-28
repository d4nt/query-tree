---
title: "Add more chart types: area and scatter"
status: done
pr: PRNUM
branch: task/more-chart-types
priority: p3
initiative: release
phase: 6
created: 2026-11-30
updated: 2026-12-28
use_case: Build a report
tags: [spa, engine, charts]
---

## Context

Asked for by the maintainer (2026-11-30): more chart types, e.g. scatter, area and box plots.
Today there are three: `Bar Chart`, `Line Chart`, `Pie Chart`.

Where chart types live:
- **Engine**: `Engine/Query.cs` maps those three type strings to `GraphNode` (axis column +
  series columns). New types must be registered there (or the check generalised), with tests.
- **SPA**: `src/lib/graph.ts` (`NODE_TYPES`, palette groups, `isChart`, validation, column flow),
  the builder inspector, and `src/components/results/ChartView.tsx` (ECharts 6 options).
- **Saved JSON**: a new type string is an additive change to the report definition; check it
  against `versioned-query-schema` (`SchemaVersion`). The legacy builder doesn't know the new
  types, which is fine once `remove-legacy-ui` lands.

Per chart:
- **Area**: a line chart with filled areas; offer stacked vs overlapping for several series.
- **Scatter**: numeric horizontal axis (not categories), one or more numeric value columns,
  optionally a column that colours points by category.
- **Box plot**: needs quartiles per group. Charts are drawn from the first 2,000 rows the report
  page loads (`CLIENT_LIMIT` in `ReportPage.tsx`), so computing them in the browser is wrong for
  larger results. Compute them in SQL (`PERCENTILE_CONT` exists on PostgreSQL and SQL Server but
  not MySQL) or in the backend over the full result. Decide at start (decision file if needed).

Box plot was split out into `box-plot-chart` (needs a decision on where quartiles are computed).

Other candidates to consider while here: stacked/horizontal bar, histogram, heatmap. Split the
task if it grows past one PR (e.g. area + scatter first, box plot second).

## Acceptance criteria

- [x] Area and scatter charts: in the builder palette, with inspector settings, validation, preview and the report page
- [x] The Engine accepts the new node types; engine tests cover them; old reports load unchanged
- [x] Charts follow the existing ChartView conventions (colours, tooltips, accessible label text, empty and too-many-points states)
- [x] graph.ts unit tests for the new types (column flow, validation); an e2e or component check that each chart renders
- [x] `docs/advanced.md` lists the new charts, with a screenshot in `docs/images/`

## Notes

- 2026-11-30: created at the maintainer's request.
- 2026-12-27: split. Box plot moved to `box-plot-chart` (depends on this task); this task is area + scatter only.
- 2026-12-28: started on branch task/more-chart-types (scheduled factory run).
- 2026-12-28: implemented Area Chart and Scatter Chart (engine, SPA, docs, screenshots, e2e); PR PRNUM. Follow-up: `escape-the-pie-chart-tooltip-text-in-chartview`.
