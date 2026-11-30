---
title: Version the saved query JSON so old reports survive engine changes
status: todo
priority: p2
initiative: engine-review
phase: 4
tags: [engine, compatibility]
decisions: [query-json-versioning]
created: 2026-11-30
updated: 2026-11-30
---

## Context

Saved reports are the Engine's node JSON with no version marker. The SPA already follows several
compatibility rules (legacy `Top`/`Left`/`Name` keys, filter chains with `Group`, GUID ids,
legacy numeric Extract values). Future engine changes need a way to recognise old definitions and
upgrade them. Decided approach (`factory/decisions/query-json-versioning.md`): a top-level
`SchemaVersion` (missing = 1) with upgrade-on-read steps in the Engine; saves write the latest version.

## Acceptance criteria

- [ ] Implements the approach chosen in `factory/decisions/query-json-versioning.md`
- [ ] Unversioned definitions are treated as version 1 and still load and run unchanged
- [ ] Upgrade path tested with fixtures of real legacy-UI, builder and wizard reports
- [ ] Documented in `docs/api.md` (query definition section)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 4).
- 2026-11-30: decision `query-json-versioning` decided (option 1); task unblocked.
