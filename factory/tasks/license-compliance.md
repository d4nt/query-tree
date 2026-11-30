---
title: Reconcile licence references and check dependency licences
status: todo
priority: p3
initiative: release
phase: 5
tags: [legal]
created: 2026-11-30
---

## Context

The project is LGPLv3. The old plan noted that some headers say GPLv3. EPPlus has been
removed (Excel export uses DocumentFormat.OpenXml, which is MIT), so the EPPlus licence question
is closed; see `factory/decisions/excel-export-library.md`. npm and NuGet dependency licences
haven't been audited since the stack changed.

## Acceptance criteria

- [ ] Every licence reference (README, source headers, `package.json`, csproj metadata) consistently says LGPLv3
- [ ] NuGet + npm licence report generated; no licence incompatible with LGPLv3 distribution
- [ ] A third-party notices file, if any dependency requires attribution in distributed builds

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
