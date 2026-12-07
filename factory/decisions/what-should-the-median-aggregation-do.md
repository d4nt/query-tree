---
title: "What should the Median aggregation do"
status: implemented
tasks: [fix-engine-median-aggregation]
created: 2026-12-06
decided: 2026-12-07
---

## Context

The Summarize node offers "Median", but `SummarizeNode.GetAggStr` renders it as `AVG(...)`
(`Engine/SummarizeNode.cs`), so reports labelled "Median X" silently show the average. Found by
the `engine-test-coverage` work. A true median needs dialect-specific SQL: PostgreSQL
`percentile_cont(0.5) WITHIN GROUP (ORDER BY ...)`, MSSQL `PERCENTILE_CONT ... OVER (PARTITION BY ...)`
(a window function, not a plain aggregate, so it doesn't fit a GROUP BY), MySQL has no built-in
median at all.

The SPA does not offer Median (`AGG_FUNCTIONS` in `Web/Client/src/lib/graph.ts`), so today only saved
definitions and direct API calls can use it.

## Options

1. **Remove Median from the UI and engine** — never wrong results. Saved reports using it need a
   migration or a clear error.
2. **Implement a true median per dialect** — what users expect; MSSQL and MySQL need subquery or
   window-function SQL, a larger change that must be verified on live databases.
3. **Keep as is but rename to Average** — cheapest, but two identical options.

## Recommendation

Option 1 now (reject Median with a clear validation error; hide it in the SPA), and open a separate
task for option 2 if users ask for it.

## Decision

**Option 2: implement a true median per dialect.** Chosen by the maintainer on 2026-12-07, over the
recommendation to remove it. No further reasons given.

## Consequences

- PostgreSQL, SQL Server and MySQL each need their own SQL, checked against live databases.
- Saved definitions using Median on number columns keep working and start returning the median instead
  of the average. Median of a text, date or boolean column is now refused with a clear message.
- SQL Server and MySQL use window functions, so Median needs MySQL 8.0 or later.
