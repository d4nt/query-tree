---
title: "Refuse Total and Average of non-number columns"
status: todo
priority: p3
initiative: engine-review
created: 2026-12-07
updated: 2027-01-02
decisions: [what-to-do-when-total-or-average-is-applied-to-a-non-number]
---

## Context

Median of a text, date or boolean column is refused with a clear message
(`SummarizeNode.EnsureMedianColumnIsNumeric`). Total and Average still reach the database, which
gives a database error, or on MySQL silently converts text to numbers. Refusing them could break
saved MySQL reports that total a text column holding numbers, so that case needs thought first
(a decision, if it's to change).

## Acceptance criteria

- [ ] Total and Average of a non-number column give a clear outcome on every dialect, with tests
- [ ] What happens to saved MySQL reports over text columns is decided and documented

## Notes

- 2026-12-07: created.
- 2027-01-02: needs a product decision before coding (what to do about saved MySQL reports); recorded `what-to-do-when-total-or-average-is-applied-to-a-non-number` with a recommendation. Task stays todo until decided.
