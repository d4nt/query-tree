---
title: New query nodes get short base58 ids
status: implemented
initiative: spa
created: 2026-11-30
decided: 2026-11-30
---

## Context

Node ids end up in unquoted SQL aliases (`node_<id>`, `table_<id>`); the Engine only replaces `-`.
PostgreSQL folds unquoted identifiers, so ids must be identifier-safe and unique ignoring case.
GUID ids made the generated SQL hard to read.

## Decision

New nodes get **6-character base58 ids** (`newId` in `Web/Client/src/lib/graph.ts`), unique
case-insensitively within the graph. Multi-condition Filter chain ids are `<id>_cn`. Reports saved
with GUID ids keep working unchanged.

## Consequences

Server-side validation of ids is part of the `sql-generation-safety-review` task.
