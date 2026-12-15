---
title: Default branch name and release flow
status: implemented
initiative: release
tags: [ci, git]
tasks: [ci-default-branch, release-workflow]
created: 2026-11-30
decided: 2026-11-30
updated: 2026-12-15
---

## Context

The repository's default branch was `phase-0-foundation` (a revival-era name); `master` came from
the original project, and CI's push and Docker triggers name `main` / `master`. Work had been
merged as long-lived phase branches. The `/software-factory` loop opens one PR per task against the
default branch, so the base branch needed to be settled.

## Options

1. **Rename the default branch to `main`**: GitHub retargets open PRs and redirects; CI triggers on `main`.
2. **Keep `phase-0-foundation` as the default** and add it to the CI triggers. Least change, but a
   misleading name forever.
3. **Make `master` the default again**, matching the original project's history and existing forks.

## Recommendation

The factory had recommended option 1 (`main`).

## Decision

**`master` is the default branch** (option 3), chosen by the maintainer. On 2026-11-30 they renamed
`phase-0-foundation` to `master` on GitHub, which also retargeted PR #1 (`phase-3-react-spa`) to
`master`. All PRs, including the factory's one-PR-per-task branches, target `master`.

The release flow isn't part of this decision. The `release-workflow` task proposes it in its PR
(currently `v*` tags on `master`).

## Consequences

- CI already triggers push builds and the Docker job on `master`, so merges to the default branch
  are now built. `ci-default-branch` only has to confirm this and tidy the triggers.
- Local clones need `git fetch --prune && git remote set-head origin -a`; any local
  `phase-0-foundation` branch can be deleted (all its commits are in `master`).
- Implemented by `ci-default-branch` and `release-workflow` (`release.yml`, `v*` tags on any commit; docs/dev.md *Releasing*).
