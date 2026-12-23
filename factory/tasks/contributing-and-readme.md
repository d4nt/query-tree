---
title: Add CONTRIBUTING.md and refresh the README
status: done
priority: p3
initiative: release
phase: 5
tags: [docs, community]
depends_on: [docs-refresh]
created: 2026-11-30
updated: 2026-12-23
branch: task/contributing-and-readme
pr: 87
---

## Context

There's no `CONTRIBUTING.md`, and the README's badges and screenshots predate the revival.

## Acceptance criteria

- [x] `CONTRIBUTING.md`: dev setup (link to `docs/dev.md`), tests, PR expectations, the factory workflow (`factory/README.md`)
- [x] README: current screenshots of the SPA, working CI badge, quick start (done in `docs-refresh`; no Docker badge until an image is published)
- [x] Code of conduct added, or the decision not to add one recorded here (not added: no private contact channel to enforce it yet; CONTRIBUTING.md has a short community expectations section; the maintainer can add a full code of conduct later)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-11-30: README part done in `docs-refresh` (screenshots, CI badge, quick start). CONTRIBUTING.md and the code-of-conduct choice remain.
- 2026-12-23: CONTRIBUTING.md added, linked from the README; code-of-conduct decision recorded above. Done on the PR; takes effect on merge.
- 2026-12-23: answered Defence round 1 (D1 fork flow and trusted-source, D2 e2e:install and cd fix in CONTRIBUTING.md).
