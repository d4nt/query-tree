---
title: Review introspection and preview-paging performance in DbManager
status: in-progress
priority: p3
initiative: engine-review
phase: 4
tags: [performance]
depends_on: [real-database-test-matrix]
branch: task/dbmanager-performance-review
created: 2026-11-30
updated: 2026-12-24
---

## Context

`Managers/DbManager.cs` reads every table and column (and now the foreign keys) for
`GET /connections/{id}/tables`, and previews/results page through query output. On large
schemas or tables this may be slow or use a lot of memory. Measure first.

## Acceptance criteria

- [ ] Measured: the tables endpoint and preview on a schema with 500+ tables and a 1M-row table, per dialect
- [ ] Paging happens in SQL (OFFSET/FETCH, LIMIT), not by reading rows and throwing them away
- [ ] Introspection results cached per connection with sensible invalidation (only if the measurements justify it)
- [ ] Before/after numbers in the PR

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
