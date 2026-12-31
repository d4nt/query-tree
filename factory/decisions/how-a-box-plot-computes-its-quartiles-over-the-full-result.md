---
title: "How a box plot computes its quartiles over the full result"
status: decided
initiative: release
tasks: [box-plot-chart, verify-box-plot-on-sql-server-and-snowflake]
created: 2026-12-28
decided: 2026-12-29
---

## Context

A box plot needs the minimum, quartiles and maximum per group (plus outliers). The report page
loads only the first 2,000 rows (`CLIENT_LIMIT` in `ReportPage.tsx`), so quartiles computed in the
browser would be wrong for larger results. They must be computed over the full result. The ordered-set
aggregate `PERCENTILE_CONT` exists on PostgreSQL, SQL Server (as a window function) and Snowflake,
but not on MySQL. The Engine supports all four dialects and must keep generating SQL only through
its dialect helpers (`AGENTS.md`, Engine SQL safety).

## Options

1. **One portable SQL formulation on every dialect**: rank rows per group with `ROW_NUMBER()` and
   `COUNT(*) OVER (PARTITION BY ...)` (window functions exist on all four, MySQL 8+) and
   interpolate linearly between neighbouring ranks. One code path, one set of tests, identical
   results everywhere, runs in the database. Costs a sort of the whole result; the SQL is more
   involved than `PERCENTILE_CONT`; MySQL 5.7 is unsupported (it lacks window functions).
2. **`PERCENTILE_CONT` where it exists, a MySQL-specific fallback elsewhere**: simplest SQL on three
   dialects, but two code paths that can drift apart, and still needs the window-function form for MySQL.
3. **Compute in the backend over the full result**: stream the rows, sort per group in memory.
   Works on any database version, but moves the whole result across the wire and holds it in
   memory, which defeats paging for large results.
4. **Compute in SQL where supported, show a clear "not supported" message on MySQL**: least work,
   but leaves one of the four databases without the chart.

## Recommendation

Option 1: a single window-function formulation in `SqlDialect`-aware Engine code, covered by engine
tests per dialect and by the live database matrix. It meets the task's "all supported databases"
criterion without a second code path.

## Decision

**Option 2: each platform's own percentile function where it exists, window functions on MySQL.** Chosen
by the maintainer on 2026-12-29, over the recommendation. The reason is a principle for the Engine as a
whole: QueryTree translates the intent in the query JSON into SQL for each platform, so where a platform
has a command for that intent, compile to it. That also lets the platform optimise the execution in ways
generic SQL might not allow. Median in `SummarizeNode` already works this way.

- PostgreSQL and Snowflake: `PERCENTILE_CONT` as a grouped aggregate.
- SQL Server: `PERCENTILE_CONT ... OVER`, reduced to one row per group. Compare it with the
  `ROW_NUMBER()` form on a large table, and use the native one unless it is clearly slower.
- MySQL 8: `ROW_NUMBER()` and `COUNT(*) OVER`, interpolating linearly as `PERCENTILE_CONT` does.
- Whiskers run from the minimum to the maximum. The first version has no separate outlier points.

## Consequences

There is more than one code path, so tests must require the same quartiles from the same data on every
platform, and a middle line equal to Median. MySQL 5.7 is unsupported, as it already is for Median. One
extreme value can squash the boxes; outlier points could be a follow-up. `box-plot-chart` carries this
out and adds the principle to `AGENTS.md`.
