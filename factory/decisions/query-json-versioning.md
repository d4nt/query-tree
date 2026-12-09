---
title: How to version saved query definitions
status: implemented
initiative: engine-review
tasks: [versioned-query-schema]
created: 2026-11-30
decided: 2026-11-30
updated: 2026-12-09
---

## Context

Saved reports are stored as the Engine's node JSON (a list of node objects, plus SPA extras such
as `Builder: "wizard"` / `Wizard: {...}` and legacy canvas keys). There is no version marker, so
an engine change that alters a node's settings has no reliable way to tell old definitions from
new ones. Compatibility rules already live in several places (SPA `graph.ts`, `Engine/Query.cs`
value normalisation, legacy Extract codes).

## Options

1. **Top-level `SchemaVersion` integer, upgrade on read in the Engine.** Missing = 1. An ordered
   list of `vN -> vN+1` upgrade functions in `Engine/` runs before the graph is built; saves always
   write the latest version. Pros: one place, testable with fixtures, works for scheduled runs too.
   Cons: the Engine must accept a wrapper object as well as a bare node list.
2. **Version per node (`"V": 2` on each node).** Pros: nodes evolve independently. Cons: many
   markers to keep straight; mixed-version graphs are possible.
3. **Upgrade in the web layer only (on API read/write, plus a one-off migration over the `Queries` table).**
   Pros: the Engine stays simple. Cons: the Engine can't run old JSON on its own; a migration
   rewrites user data in place.

## Recommendation

Option 1: a single top-level version with upgrade-on-read in the Engine, and the API writing the
latest version on save. Keeps the Engine standalone (AGENTS.md) and needs no data migration.

## Decision

**Option 1**, chosen by the maintainer on 2026-11-30:

- A saved definition carries a top-level `SchemaVersion` integer. A definition without one (every
  report saved so far, including the bare node lists the legacy UI wrote) is version 1.
- `Engine/` holds an ordered list of `vN -> vN+1` upgrade steps and runs them when it reads a
  definition, before building the node graph. Scheduled reports go through the same path.
- The API always writes the latest version when it saves. Stored reports are never rewritten in bulk;
  each one is upgraded the next time it's read and saved.

## Consequences

- The Engine must accept a wrapper object (`{ SchemaVersion, Nodes, ... }`) as well as a bare node list.
  The wrapper's exact shape, including where the SPA extras (`Builder`, `Wizard`) live, is settled in
  the `versioned-query-schema` PR: `{ SchemaVersion, Builder, Wizard, Nodes, SelectedNodeId }`, with `Builder`/`Wizard` staying top-level. The API also serves definitions upgraded on read.
- Compatibility rules currently in the SPA (`graph.ts`) and `Query.cs` can move into upgrade steps
  over time; each move needs fixtures of real old reports.
- Unblocks `versioned-query-schema`, and through it `migration-guide`.
