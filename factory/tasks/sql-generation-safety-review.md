---
title: Review SQL generation for correctness and injection safety
status: in-progress
branch: task/sql-generation-safety-review
updated: 2026-12-01
priority: p1
initiative: engine-review
phase: 4
tags: [engine, security]
created: 2026-11-30
---

## Context

The Engine builds SQL text from saved report JSON: table and column names from introspection,
filter values typed by users, and node ids in unquoted aliases (`node_<id>`, `table_<id>`).
Saved definitions come in through the API, so any signed-in builder controls them. We need to know
every place user-controlled text reaches SQL, and how it is escaped in each dialect.

## Acceptance criteria

- [ ] An inventory of every interpolation point in `Engine/` and `Web/Managers/DbManager.cs`,
      with how each is quoted or parameterised, recorded in the PR description
- [ ] Filter values are parameterised or correctly escaped for all three dialects (tests with
      quotes, backslashes, `--` and unicode)
- [ ] Identifiers are quoted per dialect, or validated against the introspected schema
- [ ] Node ids are validated on the server (identifier-safe, unique ignoring case) on save and preview,
      not just generated safely by the SPA
- [ ] ApiTests with malicious definitions (save + preview + results) prove injection attempts fail

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4). Feeds `security-review`.
- 2026-12-01: started on branch task/sql-generation-safety-review.
