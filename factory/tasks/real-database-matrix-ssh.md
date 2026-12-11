---
title: "Real-database matrix over SSH tunnels (password and key auth)"
status: done
priority: p2
initiative: engine-review
use_case: "Connect a database"
phase: 4
depends_on: [ssh-bastion-test-fixture,real-database-matrix-plain]
branch: task/real-database-matrix-ssh
pr: 50
created: 2026-12-07
updated: 2026-12-11
---

## Context

Part of `real-database-test-matrix`. Repeat the plain matrix through the SSH bastion for PostgreSQL and MySQL, with password auth and with an uploaded key file (`/api/v1/ssh-keys`).

## Acceptance criteria

- [x] Connection test, introspection and a join + filter + summarise report work on PostgreSQL over SSH with password auth
- [x] The same on MySQL over SSH
- [x] The same on PostgreSQL and MySQL with an uploaded key file
- [x] Bugs found are fixed or filed as new task files (fixed: SSH tunnel reuse ignored SSH host and credentials; bastion scripts got CRLF on Windows checkouts. Filed: `ssh-host-key-verification`, `ssh-tunnel-local-port-exposure`, `ssh-proxy-lock-during-connect`)

## Notes

- 2026-12-07: created by splitting `real-database-test-matrix` (too big for one PR; the scheduled run had no Docker daemon to verify it).
- 2026-12-11: started on `task/real-database-matrix-ssh`.
- 2026-12-11: PR opened. Live matrix gains `ssh-password` / `ssh-key` transports for PostgreSQL and MySQL (35/35 green). Fixed tunnel reuse across different SSH credentials (a wrong SSH password passed the connection test while a good tunnel was open) and LF endings for container scripts; filed three SSH follow-ups.
