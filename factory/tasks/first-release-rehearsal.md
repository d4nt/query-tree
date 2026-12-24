---
title: "First release rehearsal"
status: done
priority: p2
initiative: release
created: 2026-12-15
updated: 2026-12-24
pr: 94
depends_on: [release-workflow]
decisions: [default-branch-and-releases]
---

## Context

`release.yml` (task `release-workflow`) can only really run on GitHub and needs Docker Hub secrets, so it
has never run end to end. Only the maintainer can add the secrets and push a tag. See docs/dev.md, *Releasing*.

## Acceptance criteria

- [x] Maintainer adds the repository secrets `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN`
- [x] Manual dry run (Actions > Release > Run workflow) is green: multi-arch image builds, zip is built, nothing is pushed
- [x] A pre-release tag such as `v0.0.1-rc.1` publishes the image (no `latest`) and a GitHub release with the zip and notes linking docs/upgrading.md
- [x] The rehearsal tag, release and image tag are deleted; any fix found is made or recorded as a task

## Notes

- 2026-12-15: created.
- 2026-12-23: set to blocked by an unattended factory run: needs maintainer-only actions (secrets, tag push), so the factory skips it.
- 2026-12-24: secrets added; the manual dry run passed (run 51560512065). Tag `v0.0.1-rc.1` failed at the image push (`insufficient_scope`): the workflow named `d4nt/query-tree`, but the maintainer's Docker Hub account is `thompdaniel`. Image renamed to `thompdaniel/query-tree`; rehearse again with `v0.0.1-rc.2`.
- 2026-12-24: `v0.0.1-rc.2` published the amd64/arm64 image (no `latest`) and a pre-release with the zip; the image started healthy and the zip held the app, SPA and email templates. The release and both rc tags are deleted. Closed at the maintainer's request; the Docker Hub tag `0.0.1-rc.2` is still there for them to delete.
- 2026-12-24: the maintainer deleted the Docker Hub rc tag. `v4.0.0`, the first real release, then published.
- 2026-12-24: added `pr: 94` to the front matter (Defence D1 on PR #94).
