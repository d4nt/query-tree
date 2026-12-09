---
title: Make CI push builds and the Docker job run on the real default branch
status: done
priority: p2
initiative: release
phase: 5
tags: [ci]
decisions: [default-branch-and-releases]
created: 2026-11-30
updated: 2026-12-09
branch: task/ci-default-branch
pr: 45
---

## Context

Found while setting up the factory: `.github/workflows/ci.yml` runs push builds only for
`main` / `master`, and the `docker` job only for those refs, but the default branch was
`phase-0-foundation`, so merges got no push build and the Docker image was never built.

Decision `default-branch-and-releases`: the default branch is now **`master`**, which the
workflow already targets. So the main problem is gone. What's left: tidy the triggers (`main` is
no longer used), and confirm that a push to `master` runs the full workflow, including `docker`.
The first chance to see that is when PR #1 (`phase-3-react-spa`) merges.

## Acceptance criteria

- [x] Push builds and the Docker job target the default branch (`master`, already in `ci.yml`)
- [x] `main` removed from the push trigger and from the `docker` job's `if` (only `master` remains)
- [ ] (not done here: can only be observed after this PR merges; the next run should link the push run of this merge and tick it) A merge to `master` is seen to run the full workflow, including `factory` and `docker` (link the run)
- [x] The `factory` lint job runs on PRs (seen on PR #1)

## Notes

- 2026-11-30: created during the factory set-up.
- 2026-11-30: default branch decided as `master` (maintainer renamed `phase-0-foundation`).
  CI already targets `master`, so this drops to p2: remove the stale `main` trigger, and confirm
  the Docker job on the first push to `master` (expected when PR #1 merges).
- 2026-12-09: removed `main` from the push trigger and the `docker` job `if` in `ci.yml`. The push-run criterion stays open until this merges.
