---
title: Report builder — guided wizard and visual node builder
status: implemented
initiative: spa
created: 2026-11-30
decided: 2026-11-30
---

## Context

The legacy UI had only a node-graph editor. For the React SPA: React Flow node editor, a simpler
wizard, or both?

## Decision

**Both.** A 4-step guided wizard is the default (and the only option when `AllowAdvancedQuery` is
off); the React Flow builder is available when `AllowAdvancedQuery` is on. Both write the unchanged
Engine JSON; wizard reports reopen in the wizard (`Builder: "wizard"`), legacy graphs open in the
visual builder.

## Consequences

Implemented in Phase 3. Saved definitions must stay compatible with the legacy builder (see AGENTS.md).

## Notes

- 2026-12-16: `AllowAdvancedQuery` now defaults to `true` (task `visual-builder-default-on`): the visual builder is offered beside the wizard on a fresh install; the wizard stays the recommended entry point and **New report** still opens it. Setting `false` still limits everyone to the wizard.
