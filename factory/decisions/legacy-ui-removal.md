---
title: When to remove the legacy jQuery/Razor UI
status: open
initiative: release
tags: [cleanup]
tasks: [remove-legacy-ui]
created: 2026-11-30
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

(open — needs the maintainer's call)
