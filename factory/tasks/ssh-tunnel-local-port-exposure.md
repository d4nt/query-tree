---
title: "Limit who can use an open SSH tunnel's local port"
status: todo
priority: p3
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [security, ssh]
created: 2026-12-11
---

## Context

Found while building `real-database-matrix-ssh`. Forwarded ports listen on `127.0.0.1:10102-11102` and stay open for up to 10 minutes after use (Web/Managers/SSHProxy.cs, SSHProxyManager.cs), so any process on the app host can reach the database through an open tunnel without credentials. Options: shorter idle timeout, or a forwarding approach that isn't a listening port (e.g. direct-tcpip channel streams where the driver allows it).

## Acceptance criteria

- [ ] The exposure is removed or reduced, and the remaining risk documented in docs/security.md

## Notes

- 2026-12-11: created from findings on `real-database-matrix-ssh`.
