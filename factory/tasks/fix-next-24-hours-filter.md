---
title: Fix FilterOperator.Next24Hours generating Last90Days SQL
status: in-review
priority: p1
initiative: engine-review
phase: 4
tags: [engine, bug]
branch: task/fix-next-24-hours-filter
pr: 3
created: 2026-11-30
updated: 2026-11-30
---

## Context

Found in Phase 3: `FilterOperator.Next24Hours` generates the `Last90Days`-style SQL
(`BETWEEN -90 AND -1`) for all three dialects (`Engine/FilterNode.cs`). Reports saved by the
legacy UI with this operator silently return the wrong rows. The SPA leaves "in the next 24 hours"
out of its operator list until this is fixed.

## Acceptance criteria

- [x] `Engine/FilterNode.cs` emits a correct "now .. now + 24h" range for MSSQL, PostgreSQL and MySQL
- [x] Engine tests for Next24Hours per dialect (and for its neighbours, so the fix can't shift them)
- [x] The SPA offers "in the next 24 hours" again (`src/lib/graph.ts` operator list + unit test)
- [x] Checked against a real PostgreSQL (docker compose) with one row inside the window and one outside

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
- 2026-11-30: started on `task/fix-next-24-hours-filter`.
- 2026-11-30: PR #3 opened. Also fixed two neighbours with the same kind of sign error (PostgreSQL Last24Hours matched the next 24h; MySQL Last7Days/Next7Days had DATEDIFF's arguments reversed). Checked on real PostgreSQL + MySQL; MSSQL not run.
