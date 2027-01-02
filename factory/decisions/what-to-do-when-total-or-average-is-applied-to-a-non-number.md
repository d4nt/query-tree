---
title: "What to do when Total or Average is applied to a non-number column"
status: open
tasks: [refuse-total-and-average-of-non-number-columns]
created: 2027-01-02
---

## Context

Median of a text, date or boolean column is refused with a clear message
(`SummarizeNode.EnsureColumnIsNumeric`). Total (Sum) and Average still reach the database. On
SQL Server, PostgreSQL and Snowflake that gives a database error (for example, `SUM` of text);
on MySQL text is silently converted to a number (`'12abc'` becomes 12, `'abc'` becomes 0), so a
report can show a plausible but wrong figure. Some existing MySQL reports may deliberately total
a text column that holds numbers, and refusing would break them when they next run. Which
behaviour to pick is a product choice, so it is recorded here before any code changes.

## Options

1. **Refuse on every dialect** (same clear message as Median). Consistent and never wrong, but
   saved MySQL reports that total a numeric-looking text column fail until edited.
2. **Refuse on every dialect except MySQL, where text stays allowed.** No saved report breaks,
   but the dialects differ and MySQL keeps its silent wrong-answer risk.
3. **Refuse everywhere, but let text columns through via an explicit cast the user chooses.**
   Safest long term, but needs new UI and engine settings, a much larger change.
4. **Leave as is** and document the behaviour. Cheapest, but the confusing errors remain.

## Recommendation

Option 1, for new and edited reports: refuse in the builder and API validation with a message
that names the column and suggests Count, Minimum or Maximum. Keep saved MySQL definitions
working by applying the refusal only when a report is saved or edited, not when an existing saved
report runs. If that split is too complex, Option 2 is the fallback.

## Decision

(open)
