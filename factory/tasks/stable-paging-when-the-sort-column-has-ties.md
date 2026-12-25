---
title: "Stable paging when the sort column has ties"
status: done
priority: p2
initiative: engine-review
branch: task/stable-paging-when-the-sort-column-has-ties
pr: 95
created: 2026-12-24
updated: 2026-12-25
---

## Context

Found in dbmanager-performance-review (PR #90). When the sort column has ties, paging with a non-unique ORDER BY can repeat or skip rows between pages: MySQL (`LIMIT`) returned 1,573 distinct rows out of 2,000 over 20 pages, SQL Server `ROW_NUMBER()` repeated 12; PostgreSQL `ROW_NUMBER()` was fine. Snowflake not checked.

## Acceptance criteria

- [x] A tie-breaker column is added to the outermost ORDER BY for paged results on every dialect
      (every other output column that can be ordered by; on Snowflake checked only as generated SQL, no account)
- [x] A live-matrix test pages 20 pages over a tied sort column and gets every row exactly once
      (`Preview_PagesOfASortWithTies_ReturnEveryRowExactlyOnce`; run on SQL Server 2022, PostgreSQL 16 and MySQL 8.4, not on Snowflake)

## Notes

- 2026-12-24: created.
- 2026-12-24: implemented. Without the fix the live test fails on MySQL only: SQL Server and PostgreSQL happen to pass
  on the seed's 480 rows. Column types not known to be orderable are left out of the tie-breakers, so rows that differ only
  in such a column can still move between pages; so can rows whose text the collation treats as equal (e.g. only case
  differs). MySQL text is compared by its first 100 characters: whole values made a page with one 20,000-character text
  fail with "Out of sort memory" (1038).
- 2026-12-24: cost on a 1M-row, 5-column table, run as SQL, before / after in ms. Sorted by a 4-value column, first page:
  PostgreSQL 145 / 268, MySQL 220 / 390, SQL Server 245 / 307; last page: 433 / 564, 500 / 920, 616 / 694. Ordered by the
  primary key, first page: 1 / 21, under 10 / 430, 3 / 2 (MySQL no longer reads the page from the index).
- 2026-12-24: PR #95 opened; evidence posted.
- 2026-12-25: review D1: Extract's own column is no longer a tie-breaker. Ordering by it computed it for every row, so one
  row without the end text, on any page, failed the page on PostgreSQL and SQL Server. A Summarize that groups by it still
  uses it (grouping has computed it already). Remaining limit: when a later Select drops the source column, rows that
  differ only in the extracted text can still move between pages.
- 2026-12-25: review D2: at most 10 MySQL text columns are tie-breakers in one ORDER BY; other types all still are. On
  MySQL 8.4 with the default sort buffer, error 1038 started at 18 to 21 `utf8mb4_unicode_ci` columns;
  10 leaves room for the user's own text sort keys. Rows that differ only in later text columns can still move between pages.
