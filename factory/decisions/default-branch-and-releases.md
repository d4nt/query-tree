---
title: Default branch name and release flow
status: open
initiative: release
tags: [ci, git]
tasks: [ci-default-branch, release-workflow]
created: 2026-11-30
---

## Context

The repository's default branch is `phase-0-foundation` (a revival-era name); `master` still
exists from the original project, and CI's push and Docker triggers name `main` / `master`.
Work has been merged as long-lived phase branches (`phase-3-react-spa` is 6 commits ahead of the
default branch and has no PR). The `/software-factory` loop opens one PR per task against the
default branch, so the base branch needs to be settled.

## Options

1. **Rename the default branch to `main`** (GitHub retargets open PRs and redirects), fast-forward
   it to include the phase branches, delete or archive `master`; CI triggers on `main`; releases are
   `v*` tags on `main`.
2. **Keep `phase-0-foundation` as the default** and add it to the CI triggers. Least change, but a
   misleading name forever.
3. **Make `master` the default again** after merging the revival into it (matches the original
   project's history and existing forks).

## Recommendation

Option 1: `main` as the default branch, trunk-based with one PR per task, releases by tag.

## Decision

(open — needs the maintainer's call)
