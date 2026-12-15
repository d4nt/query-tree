---
title: Release workflow — tag to Docker image and GitHub release
status: in-progress
branch: task/release-workflow
priority: p2
initiative: release
phase: 5
tags: [ci, release]
depends_on: [ci-default-branch]
decisions: [default-branch-and-releases]
created: 2026-11-30
---

## Context

There is no release process. What we want: pushing a version tag builds and tests, publishes the
binaries, pushes the Docker image (`d4nt/query-tree:<version>` and `latest`) and creates a
GitHub release with notes.

## Acceptance criteria

- [ ] `.github/workflows/release.yml` triggered by `v*` tags
- [ ] Runs the same tests as CI before publishing
- [ ] Pushes multi-arch Docker images (needs registry secrets: ask the maintainer to add them)
- [ ] Creates a GitHub release with generated notes and the `dotnet publish` zip attached
- [ ] The release notes link `docs/upgrading.md`
- [ ] A dry run on a pre-release tag documented in the PR

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-12-09: the release notes should link `docs/upgrading.md` (criterion of `migration-guide`).
