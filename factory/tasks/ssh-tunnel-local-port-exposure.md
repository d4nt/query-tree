---
title: "Limit who can use an open SSH tunnel's local port"
status: done
priority: p3
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [security, ssh]
created: 2026-12-11
updated: 2026-12-22
branch: task/ssh-tunnel-local-port-exposure
pr: 84
---

## Context

Found while building `real-database-matrix-ssh`. Forwarded ports listen on `127.0.0.1:10102-11102` and stay open for up to 10 minutes after use (Web/Managers/SSHProxy.cs, SSHProxyManager.cs), so any process on the app host can reach the database through an open tunnel without credentials. Options: shorter idle timeout, or a forwarding approach that isn't a listening port (e.g. direct-tcpip channel streams where the driver allows it).

## Acceptance criteria

- [x] The exposure is removed or reduced, and the remaining risk documented in docs/security.md

## Notes

- 2026-12-11: created from findings on `real-database-matrix-ssh`.
- 2026-12-21: idle lifetime cut from ~2 min to 30 s (poll 5 s); loopback-only and remaining risk documented in docs/security.md. A direct-tcpip stream approach was not pursued (the DB drivers need a socket address).
- 2026-12-22: answered D1: docs now say a tunnel in steady use stays open, the 10-minute limit applies to a tunnel with no new request, least-privilege advice stated.
