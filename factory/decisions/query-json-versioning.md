---
title: How to version saved query definitions
status: open
initiative: engine-review
tasks: [versioned-query-schema]
created: 2026-11-30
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

(open — needs the maintainer's call)
