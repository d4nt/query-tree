---
title: Release workflow — tag to Docker image and GitHub release
status: done
pr: 65
updated: 2026-12-15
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

- [x] `.github/workflows/release.yml` triggered by `v*` tags
- [x] Runs the same tests as CI before publishing
- [x] Pushes multi-arch Docker images (needs registry secrets `DOCKERHUB_USERNAME` / `DOCKERHUB_TOKEN`: the maintainer must add them)
- [x] Creates a GitHub release with generated notes and the `dotnet publish` zip attached
- [x] The release notes link `docs/upgrading.md`
- [ ] A dry run on a pre-release tag documented in the PR (not done: needs the Docker Hub secrets and a pushed tag, so only the maintainer can; tracked by task `first-release-rehearsal`; the manual `workflow_dispatch` dry run and the procedure are in docs/dev.md, *Releasing*)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-12-09: the release notes should link `docs/upgrading.md` (criterion of `migration-guide`).
- 2026-12-15: PR #65 opened: `release.yml` (reuses `ci.yml` via `workflow_call`), docs/dev.md *Releasing*. Workflow YAML parsed locally; it can only really run on GitHub.
- 2026-12-15: round 1 of the Defence answered (D1 `--platform=$BUILDPLATFORM` build stages, D2 only a pushed tag publishes, D3 local publish/zip check, D4 follow-up task `first-release-rehearsal`).
