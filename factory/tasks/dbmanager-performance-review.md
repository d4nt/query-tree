---
title: Review introspection and preview-paging performance in DbManager
status: done
priority: p3
initiative: engine-review
phase: 4
tags: [performance]
depends_on: [real-database-test-matrix]
branch: task/dbmanager-performance-review
pr: 90
created: 2026-11-30
updated: 2026-12-24
---

## Context

`Managers/DbManager.cs` reads every table and column (and now the foreign keys) for
`GET /connections/{id}/tables`, and previews/results page through query output. On large
schemas or tables this may be slow or use a lot of memory. Measure first.

## Acceptance criteria

- [x] Measured: the tables endpoint and preview on a schema with 500+ tables and a 1M-row table, per dialect
      (PostgreSQL 16, MySQL 8 and SQL Server 2022 measured; Snowflake not: it needs a real account)
- [x] Paging happens in SQL (OFFSET/FETCH, LIMIT), not by reading rows and throwing them away
      (it already did, on every dialect; SQL Server and PostgreSQL use `ROW_NUMBER()`, kept on purpose, see Notes)
- [x] Introspection results cached per connection with sensible invalidation (only if the measurements justify it)
      (the hour's cache existed; it is now keyed by the connection's settings, so editing them re-reads the schema)
- [x] Before/after numbers in the PR (in the PR description and below)

## Measurements

Release build driven over HTTP, databases in local containers (4 cores), 601 tables / 9,005 columns /
599 foreign keys, and a 1M-row table without an index on the sorted columns. Median of 5, in ms.
Responses were identical before and after.

| | PostgreSQL before | after | MySQL before | after | SQL Server before | after |
|---|---|---|---|---|---|---|
| `/tables`, not cached | 5,944 | 69 | 589 | 364 | 7,407 | 117 |
| `/tables`, cached | 8 | 13 | 5 | 5 | 4 | 4 |
| Preview: table, first 100 rows | 344 | 300 | 454 | 435 | 29 | 27 |
| Preview: table, last 100 rows | 666 | 634 | 833 | 810 | 327 | 322 |
| Preview: sort by unindexed column, first 100 | 762 | 691 | 461 | 427 | 284 | 233 |
| Preview: filter (100k rows match), first 100 | 742 | 721 | 676 | 599 | 54 | 45 |
| Preview: summarise 1M rows | 631 | 575 | 846 | 724 | 73 | 61 |

The preview code is unchanged: its differences are noise between runs. App memory stayed under 300 MB.

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
- 2026-12-24: the uncached `/tables` time was (1) the foreign key query on `INFORMATION_SCHEMA`: about 2.4 s
  on PostgreSQL and 4 s on SQL Server, now 10-50 ms from the system catalogs; (2) about 3 s building the column
  lookup, whose struct key hashed only on the schema name (MySQL has none, so it was spared); (3) about 0.2 s
  comparing every column with every table for implied keys. MySQL's remaining time is its columns query.
- 2026-12-24: the catalog query also changes PostgreSQL results where the old ones were wrong or missing:
  two foreign keys with the same constraint name were cross-matched, and a user with only SELECT saw no declared keys.
- 2026-12-24: `LIMIT`/`OFFSET` instead of `ROW_NUMBER()` on PostgreSQL would cut an unindexed first page from about
  240 to 90 ms, but 20 pages sorted on a column with ties then returned 986 distinct rows out of 2,000 (`ROW_NUMBER()`:
  2,000). On SQL Server `OFFSET`/`FETCH` was slower for deep pages (about 1.4 s against 0.7 s). Neither changed.
- 2026-12-24: possible follow-up, not fixed here: MySQL already pages with `LIMIT` and has that problem (1,573 distinct
  rows out of 2,000 in the same check, run as SQL); SQL Server's `ROW_NUMBER()` repeated 12 of 2,000. Snowflake also uses
  `LIMIT` (not checked). A tie-breaker column in the ORDER BY would fix it.
- 2026-12-24: seen on master too: `LegacySqlServerUpgradeApiTests.Startup_AcceptsACreatedByIdColumnRenamedByHand` (live) fails
  because it expects two migrations after the legacy ones and there are now four.
- 2026-12-24: PR #90 opened; the Measured criterion is ticked for the three dialects that could be measured (Snowflake needs an account). Follow-up task: stable-paging-when-the-sort-column-has-ties.
- 2026-12-24: Answered the Defence (D1 slug, D2 AGENTS.md wording: only foreign keys use the catalogs; primary keys still come from INFORMATION_SCHEMA).
