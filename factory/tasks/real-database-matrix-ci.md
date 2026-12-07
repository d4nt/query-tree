---
title: "CI workflow_dispatch job that runs the real-database matrix"
status: todo
priority: p3
initiative: engine-review
use_case: "Connect a database"
phase: 4
depends_on: [real-database-matrix-ssh]
created: 2026-12-07
---

## Context

Part of `real-database-test-matrix`. Make the matrix repeatable in CI without slowing every push.

## Acceptance criteria

- [ ] A GitHub Actions workflow with `workflow_dispatch` brings up the compose services and runs the plain and SSH matrices
- [ ] The workflow tears down and uploads logs on failure

## Notes

- 2026-12-07: created by splitting `real-database-test-matrix` (too big for one PR; the scheduled run had no Docker daemon to verify it).
