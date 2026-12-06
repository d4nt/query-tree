---
title: Expand Engine unit-test coverage across node types and dialects
status: done
pr: 34
branch: task/engine-test-coverage
updated: 2026-12-05
priority: p2
initiative: engine-review
phase: 4
tags: [engine, tests]
created: 2026-11-30
---

## Context

`Tests/` passes after the .NET 10 / System.Text.Json upgrades, but baseline Engine line
coverage was ~44.7% (Phase 0). The other Phase 4 engine work (filter fixes, cross joins, SQL
safety review) is much safer once each node type is covered per dialect.

## Acceptance criteria

- [x] Every node type (Data Table, Join, Filter, Sort, Select, Summarize, Extract, Append) has
      SQL-generation tests for MSSQL, PostgreSQL and MySQL
- [x] Every `FilterOperator` value has a test per dialect
- [x] Line coverage of `Engine/` recorded in the PR (target: 75%+): 71.31% -> 98.18%
- [x] No production code changes except bug fixes found by the tests (each called out): six Engine bugs fixed, listed in the PR

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
- 2026-12-05: PR #34 opened; 421 tests added; coverage 98.18%; unfixed findings split into fix-engine-sql-problems-found-by-the-coverage-tests.
- 2026-12-06: answered Defence D1 (MySQL full join now UNION ALL + unmatched right rows) and D2 (PostgreSQL ordering operators lower both sides); Tests 651, ApiTests 206 pass.
