---
title: When to remove the legacy jQuery/Razor UI
status: implemented
initiative: release
tags: [cleanup]
tasks: [remove-legacy-ui]
created: 2026-11-30
decided: 2026-11-30
updated: 2026-12-06
---

## Context

The SPA is feature-complete (Phase 3) and is the UI at `/`. The legacy UI still runs under
`/legacy` "for side-by-side comparison". Keeping it costs maintenance (a second API, Razor views,
legacy-only manager code such as `DbManager.GetJoinStructure`) and widens the security surface
(Batch A found a privilege-escalation bug in `/legacy/Team/Edit` as well as the API).

## Options

1. **Remove now**, before the Phase 4 engine work, so engine changes only need to keep the SPA working.
2. **Remove just before 1.0**, after the real-database test matrix and the security review, keeping
   `/legacy` as a fallback while the SPA gets more real use.
3. **Ship 1.0 with `/legacy` behind a config flag (off by default)**, and remove it in 1.1.

## Recommendation

Option 1. Nothing in the remaining plan needs the legacy UI, saved reports stay compatible
(the SPA reads legacy JSON), and the security review gets smaller.

## Decision

**Remove the legacy UI now** (option 1). The maintainer confirmed on 2026-11-30 that it should go.
They didn't name a timing, so this records the recommended option: remove it before the Phase 4
engine work rather than keeping it until 1.0.

## Consequences

- `remove-legacy-ui` is unblocked. It needs the SPA on `master`, so it starts after PR #1
  (`phase-3-react-spa`) merges.
- Two non-blocking findings from the PR #1 review only matter while `/legacy` exists: the SPA losing
  a filter condition that the legacy builder rewired, and return URLs that point at `/legacy` paths.
  They can be left to this removal instead of being fixed separately.
- The `security-review` gets smaller: one API and one UI to check.

- Implemented by remove-legacy-ui: views, scripts, styles, legacy controllers and /legacy route are gone.
