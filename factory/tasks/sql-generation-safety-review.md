---
title: Review SQL generation for correctness and injection safety
status: done
pr: 4
branch: task/sql-generation-safety-review
updated: 2026-12-02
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

- [x] An inventory of every interpolation point in `Engine/` and `Web/Managers/DbManager.cs`,
      with how each is quoted or parameterised, recorded in the PR description
- [x] Filter values are parameterised or correctly escaped for all three dialects (tests with
      quotes, backslashes, `--` and unicode)
- [x] Identifiers are quoted per dialect, or validated against the introspected schema
- [x] Node ids are validated on the server (identifier-safe, unique ignoring case) on save and preview,
      not just generated safely by the SPA
- [x] ApiTests with malicious definitions (save + preview + results) prove injection attempts fail

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4). Feeds `security-review` (split into the `security-*` tasks).
- 2026-12-01: started on branch task/sql-generation-safety-review.
- 2026-12-01: PR #4 opened; implementation + tests done. Needs review, test evidence (incl. E2E on seeded PostgreSQL).
- 2026-12-01: review changes addressed (B1 one parameter per use, B2 id regex \z); awaiting re-review.
- 2026-12-01: second review addressed: unknown tables now refused only when that node's SQL is built; GetData builds both commands inside the definition-error catch (422). Awaiting test + review for the new head.
- 2026-12-02: third review fixes: PR description and docs/api.md reworded for the lazy unknown-table check and per-use parameters. Awaiting CI, test and review for the new head.
- 2026-12-02: PR #4 merged (squash, 1d466ae). Done.
