---
title: "Write decimals, big integers and dates as real Excel cells"
status: done
branch: task/excel-export-cell-types
pr: 101
priority: p2
initiative: release
phase: 5
tags: [export, bug]
created: 2026-12-26
updated: 2026-12-27
---

## Context

`ConvertManager.PopulateData` writes only `int`, `double` and `DateTime` values as typed cells and
everything else with `ToString()`. Found by `live-email-delivery-check` on PostgreSQL: in the
scheduled report's spreadsheet `numeric` and `date` columns are text (`189.00`, `09/03/2025`), so Excel
can't sum or sort them, and the date's format depends on the server's culture. From the code, `long`, `float` and
`short` values go the same way. **Export Excel** uses the same code.

## Acceptance criteria

- [x] Every numeric type is a number cell, including decimals with more than 15 significant digits (Excel rounds them); only a value whose integer part is longer than 15 digits (a big `long`, say) is written as exact text
- [x] `DateOnly` (and time types, as appropriate) are date/time cells, in columns wide enough to show them; dates before 1900-03-01, which Excel can't show correctly, are ISO text; text stays text
- [x] Tests read the generated workbook back, and the result doesn't depend on the server's culture

## Notes

- 2026-12-26: created.
- 2026-12-26: done on PR #101 (takes effect on merge). `ConvertManager.WriteCell` types every cell (numbers, `DateTime`/`DateTimeOffset`/`DateOnly`, `TimeOnly`/`TimeSpan` under a day, booleans); dates are number cells with date styles (`DateTime` already was one, with no `t` attribute; `DateOnly` and `DateTimeOffset` were text), doubles are written invariant. `ApiTests/ExcelExportTests.cs` reads the workbook back, including under de-DE/tr-TR/fr-FR.
- 2026-12-27: review asks D1-D8 done. `float` goes through its shortest text (`1.1`, not `1.100000023841858`); the sheet is saved once, not per cell; date columns are 12 wide and date-time columns 20; long decimals stay numbers (criterion 1 reworded); dates before 1900-03-01 are ISO text. Corrected the note above: master never wrote `t="d"`.
- 2026-12-27: decision (D6): a `DateTimeOffset` is written in UTC. A cell has no offset, and UTC keeps the column a sortable date where the same moment is the same value, as PostgreSQL's `timestamptz` already arrives; ISO text with the offset would have lost that. Told to users in `docs/reports.md`.
