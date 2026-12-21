---
title: "Don't hold the SSH proxy lock while waiting for a tunnel to start"
status: done
priority: p3
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [ssh, performance]
created: 2026-12-11
updated: 2026-12-21
branch: task/ssh-proxy-lock-during-connect
---

## Context

Found while building `real-database-matrix-ssh`. `SSHProxyManager.TryAcquireExistingProxy` calls `SSHProxy.RequestUse()` inside the global `_lock`, and `RequestUse` can wait for a proxy that is still connecting. One slow or unreachable SSH host then blocks every tunnel lookup in the app.

## Acceptance criteria

- [x] Waiting for a starting tunnel happens outside the global lock
- [x] A test shows a slow SSH connect doesn't block a lookup for a different tunnel

## Notes

- 2026-12-11: created from findings on `real-database-matrix-ssh`.
- 2026-12-21: `TryAcquireExistingProxy` now picks candidates under `_lock` and calls `RequestUse` outside it; `SshProxyManagerLockTests` covers it. PR number set below once opened.
