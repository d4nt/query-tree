---
title: Verify and support Cross joins
status: todo
priority: p3
initiative: engine-review
phase: 4
tags: [engine, builder]
created: 2026-11-30
---

## Context

The SPA offers Inner / Left / Right / Full joins. `Cross` is left out because the engine still
requires join columns for it, so its generated SQL is suspect. Work out in the PR whether the
engine should emit a true `CROSS JOIN` with no columns, then expose it in the builder.

## Acceptance criteria

- [ ] Engine generates `CROSS JOIN` (no `ON`) for all three dialects, with tests
- [ ] The Join inspector in the visual builder offers Cross and hides the column pickers for it
- [ ] Saved legacy reports that use Cross still load (check the old JSON shape)
- [ ] `src/lib/graph.ts` column flow / validation handles a join with no columns (unit test)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
