---
title: Make CI push builds and the Docker job run on the real default branch
status: todo
priority: p1
initiative: release
phase: 5
tags: [ci]
decisions: [default-branch-and-releases]
created: 2026-11-30
---

## Context

Found while setting up the factory: `.github/workflows/ci.yml` runs push builds only for
`main` / `master`, and the `docker` job only for those refs, but the repository's default
branch is `phase-0-foundation`. So merges to the default branch get no push build and the
Docker image is never built. PRs are still built (`pull_request` trigger).

## Acceptance criteria

- [ ] Push builds and the Docker job run for the default branch chosen in `default-branch-and-releases`
- [ ] A merge to the default branch is seen to run the full workflow, including `docker`
- [ ] The `factory` lint job (added during the factory set-up) runs on PRs and pushes

## Notes

- 2026-11-30: created during the factory set-up.
