---
title: Excel export with DocumentFormat.OpenXml (no EPPlus)
status: implemented
initiative: foundations
created: 2026-11-28
decided: 2026-11-28
---

## Context

The old plan asked whether to keep EPPlus (licence changed to commercial in v5) or move to ClosedXML.

## Decision

**Keep DocumentFormat.OpenXml (MIT).** The C# code never actually used EPPlus: `Excel.cs` and
`ConvertManager.cs` use the OpenXml SDK directly. The unused `OfficeOpenXml.Core.ExcelPackage`
package was removed and OpenXml bumped to 3.5.1.

## Consequences

No licence concern for Excel export. The rest of the licence check is the `license-compliance` task.
