---
title: "Snowflake: Engine dialect and unit tests"
status: done
priority: p2
initiative: release
phase: 6
use_case: Connect a database
tags: [engine, database, snowflake]
branch: claude/epic-newton-5vhdua
pr: 69
updated: 2026-12-17
created: 2026-12-17
---

## Context

Slice 1 of `snowflake-support`. Engine only (no web, no driver), covered by `Tests/` with mock
table info. `DatabaseType` (`Engine/NodeBase.cs`) gains `Snowflake`; every place the Engine
branches on it (`SqlDialect`, `DatabaseTableNode`, `ExtractNode`, `FilterNode`, `SummarizeNode`)
gets a Snowflake case: identifier quoting (double quotes, case-sensitive; unquoted `node_<id>` /
`table_<id>` aliases fold to UPPER, so check every reference to an alias stays consistent), paging
(`LIMIT/OFFSET`), date parts, relative date filters, string functions for Extract, `ILIKE`, bind
parameter style. Keep `Engine/` free of web/EF dependencies.

## Acceptance criteria

- [x] `DatabaseType.Snowflake` exists; existing enum numeric values are unchanged (saved JSON)
- [x] SQL generation for every node type (Data Table, Join, Filter, Sort, Select, Summarize, Extract, Append) under Snowflake, with unit tests
- [x] Identifier quoting and alias case handling tested, including a hostile name (closing quote escaped)
- [x] Values go through bind parameters as for the other dialects (no concatenation of user text)
- [x] `AGENTS.md` mentions the new dialect where it lists them

## Notes

- 2026-12-17: split out of `snowflake-support`.
- 2026-12-17: implemented on PR #69. Follow-up for the driver slice: add Snowflake = 4 to Web/Enums/DatabaseType.cs; bind keys are `:N` (driver may need the colon stripped); SQL not yet run against real Snowflake.
