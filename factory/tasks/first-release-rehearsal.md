---
title: "First release rehearsal"
status: blocked
priority: p2
initiative: release
created: 2026-12-15
updated: 2026-12-24
depends_on: [release-workflow]
decisions: [default-branch-and-releases]
---

## Context

`release.yml` (task `release-workflow`) can only really run on GitHub and needs Docker Hub secrets, so it
has never run end to end. Only the maintainer can add the secrets and push a tag. See docs/dev.md, *Releasing*.

## Acceptance criteria

- [x] Maintainer adds the repository secrets `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN`
- [x] Manual dry run (Actions > Release > Run workflow) is green: multi-arch image builds, zip is built, nothing is pushed
- [ ] A pre-release tag such as `v0.0.1-rc.1` publishes the image (no `latest`) and a GitHub release with the zip and notes linking docs/upgrading.md
- [ ] The rehearsal tag, release and image tag are deleted; any fix found is made or recorded as a task

## Blocked

Every criterion needs the maintainer: adding the Docker Hub repository secrets, running the workflow on GitHub and pushing a tag. Unblock (`status: todo`) once the secrets are added.

## Notes

- 2026-12-15: created.
- 2026-12-23: set to blocked by an unattended factory run: needs maintainer-only actions (secrets, tag push), so the factory skips it.
- 2026-12-24: secrets added; the manual dry run passed (run 51560512065). Tag `v0.0.1-rc.1` failed at the image push (`insufficient_scope`): the workflow named `d4nt/query-tree`, but the maintainer's Docker Hub account is `thompdaniel`. Image renamed to `thompdaniel/query-tree`; rehearse again with `v0.0.1-rc.2`.
