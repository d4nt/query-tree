---
title: "Real-database matrix over SSH tunnels (password and key auth)"
status: in-progress
priority: p2
initiative: engine-review
use_case: "Connect a database"
phase: 4
depends_on: [ssh-bastion-test-fixture,real-database-matrix-plain]
branch: task/real-database-matrix-ssh
created: 2026-12-07
updated: 2026-12-11
---

## Context

Part of `real-database-test-matrix`. Repeat the plain matrix through the SSH bastion for PostgreSQL and MySQL, with password auth and with an uploaded key file (`/api/v1/ssh-keys`).

## Acceptance criteria

- [ ] Connection test, introspection and a join + filter + summarise report work on PostgreSQL over SSH with password auth
- [ ] The same on MySQL over SSH
- [ ] The same on PostgreSQL and MySQL with an uploaded key file
- [ ] Bugs found are fixed or filed as new task files

## Notes

- 2026-12-07: created by splitting `real-database-test-matrix` (too big for one PR; the scheduled run had no Docker daemon to verify it).
- 2026-12-11: started on `task/real-database-matrix-ssh`.
