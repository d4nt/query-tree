---
title: "Verify the SSH server's host key when opening a tunnel"
status: todo
priority: p2
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [security, ssh]
decisions: [ssh-host-key-trust]
created: 2026-12-11
---

## Context

Found while building `real-database-matrix-ssh`. `SSHProxy.GetSshClient` (Web/Managers/SSHProxy.cs) never handles `HostKeyReceived`, so a tunnel accepts any host key: anyone who can intercept traffic to the SSH host can pose as it, receive the SSH password, and see the database traffic. A fix needs a way to pin or trust a host key per connection (trust on first use, or a fingerprint field), which may need a product decision.

## Acceptance criteria

- [ ] A tunnel refuses an SSH server whose host key doesn't match the one trusted for that connection
- [ ] Users can see and reset the trusted fingerprint (or the approach chosen in a decision)
- [ ] Covered by a test (the bastion's host key changes when its image is rebuilt)

## Notes

- 2026-12-11: created from findings on `real-database-matrix-ssh`.
- 2026-12-11: needs a product decision on how a host key is trusted; written up as `factory/decisions/ssh-host-key-trust.md` (open, awaiting the maintainer). Task stays `todo`.
