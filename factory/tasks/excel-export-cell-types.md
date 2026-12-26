---
title: "Write decimals, big integers and dates as real Excel cells"
status: done
branch: task/excel-export-cell-types
pr: PRNUM
priority: p2
initiative: release
phase: 5
tags: [export, bug]
created: 2026-12-26
updated: 2026-12-26
---

## Context

`ConvertManager.PopulateData` writes only `int`, `double` and `DateTime` values as typed cells and
everything else with `ToString()`. Found by `live-email-delivery-check` on PostgreSQL: in the
scheduled report's spreadsheet `numeric` and `date` columns are text (`189.00`, `09/03/2025`), so Excel
can't sum or sort them, and the date's format depends on the server's culture. From the code, `long`, `float` and
`short` values go the same way. **Export Excel** uses the same code.

## Acceptance criteria

- [x] Every numeric type is a number cell; past Excel's 15 significant digits (big `long`s, long decimals) the exact value is written as text instead of losing digits
- [x] `DateOnly` (and time types, as appropriate) are date/time cells; text stays text
- [x] Tests read the generated workbook back, and the result doesn't depend on the server's culture

## Notes

- 2026-12-26: created.
- 2026-12-26: done on PR #PRNUM (takes effect on merge). `ConvertManager.WriteCell` types every cell (numbers, `DateTime`/`DateTimeOffset`/`DateOnly`, `TimeOnly`/`TimeSpan` under a day, booleans); dates are number cells with date styles (the old `t="d"` serial was wrong), doubles are written invariant. `ApiTests/ExcelExportTests.cs` reads the workbook back, including under de-DE/tr-TR/fr-FR.
