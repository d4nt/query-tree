---
title: Verify and support Cross joins
status: done
priority: p3
initiative: engine-review
phase: 4
tags: [engine, builder]
branch: task/cross-join-support
pr: 77
created: 2026-11-30
updated: 2026-12-20
---

## Context

The SPA offers Inner / Left / Right / Full joins. `Cross` is left out because the engine still
requires join columns for it, so its generated SQL is suspect. Work out in the PR whether the
engine should emit a true `CROSS JOIN` with no columns, then expose it in the builder.

## Acceptance criteria

- [x] Engine generates `CROSS JOIN` (no `ON`) for all three dialects, with tests
- [x] The Join inspector in the visual builder offers Cross and hides the column pickers for it
- [x] Saved legacy reports that use Cross still load (check the old JSON shape)
- [x] `src/lib/graph.ts` column flow / validation handles a join with no columns (unit test)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
- 2026-12-20: in progress on `task/cross-join-support`.
- 2026-12-20: done. The Engine already wrote `CROSS JOIN` with no `ON`, but resolved both join
  columns first, so a Cross join without them (or with stale ones) failed; it now skips them and
  `IsConfigured` accepts a column-less Cross. Tests on SQL Server / PostgreSQL / MySQL and Snowflake,
  plus a fixture of the old jQuery builder's Cross shape (`JoinType: "Cross"` with its unused
  first-column dropdown values) in `QuerySchemaTests`. The SPA offers Cross (`JOIN_TYPES`,
  `joinUsesColumns`) and leaves the column settings in place, so the saved shape is unchanged and
  `SchemaVersion` stays as it is. Not run against live databases (no Docker in this environment):
  the real-database matrix has no Cross case yet.
- 2026-12-20: PR #77 opened; evidence posted.
