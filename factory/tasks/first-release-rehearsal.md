---
title: "First release rehearsal"
status: todo
priority: p2
initiative: release
created: 2026-12-15
depends_on: [release-workflow]
decisions: [default-branch-and-releases]
---

## Context

`release.yml` (task `release-workflow`) can only really run on GitHub and needs Docker Hub secrets, so it
has never run end to end. Only the maintainer can add the secrets and push a tag. See docs/dev.md, *Releasing*.

## Acceptance criteria

- [ ] Maintainer adds the repository secrets `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN`
- [ ] Manual dry run (Actions > Release > Run workflow) is green: multi-arch image builds, zip is built, nothing is pushed
- [ ] A pre-release tag such as `v0.0.1-rc.1` publishes the image (no `latest`) and a GitHub release with the zip and notes linking docs/upgrading.md
- [ ] The rehearsal tag, release and image tag are deleted; any fix found is made or recorded as a task

## Notes

- 2026-12-15: created.
