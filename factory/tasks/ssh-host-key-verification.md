---
title: "Verify the SSH server's host key when opening a tunnel"
status: done
priority: p2
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [security, ssh]
decisions: [ssh-host-key-trust]
branch: task/ssh-host-key-verification
pr: 60
created: 2026-12-11
updated: 2026-12-13
---

## Context

Found while building `real-database-matrix-ssh`. `SSHProxy.GetSshClient` (Web/Managers/SSHProxy.cs) never handles `HostKeyReceived`, so a tunnel accepts any host key: anyone who can intercept traffic to the SSH host can pose as it, receive the SSH password, and see the database traffic. A fix needs a way to pin or trust a host key per connection (trust on first use, or a fingerprint field), which may need a product decision.

## Acceptance criteria

- [x] A tunnel refuses an SSH server whose host key doesn't match the one trusted for that connection
- [x] Users can see and reset the trusted fingerprint (or the approach chosen in a decision)
- [x] Covered by a test (the bastion's host key changes when its image is rebuilt)

## Notes

- 2026-12-11: created from findings on `real-database-matrix-ssh`.
- 2026-12-11: needs a product decision on how a host key is trusted; written up as `factory/decisions/ssh-host-key-trust.md` (open, awaiting the maintainer). Task stays `todo`.
- 2026-12-13: decision made (option 1, trust on first use); work started on `task/ssh-host-key-verification`.
- 2026-12-13: implemented. `SSHProxy` handles `HostKeyReceived` through the pure `SshHostKeyTrust` helper (fingerprint `SHA256:<unpadded base64>`); nothing trusted accepts and records the key, a trusted key must match or the tunnel is refused before authentication with an error naming both fingerprints. New nullable `DatabaseConnections.SshHostKeyFingerprint` (migration `SshHostKeyFingerprint`; legacy databases get it through the normal migration after the bridge). `DbManager` records the key on a saved connection's first tunnel (conditional `ExecuteUpdate`, never overwrites). Tunnels are reused only by requests trusting the key they accepted (`SSHProxy.Matches`). Changing the SSH server/port or turning SSH off forgets the key. API: `sshHostKeyFingerprint` on connection responses, `DELETE /api/v1/connections/{id}/ssh-host-key` (Admin; matrix row added). SPA: Details tab shows the fingerprint with "Reset trusted key". Docs: api.md, security.md (*SSH host keys*), upgrading.md, dev.md.
- 2026-12-13: tests: `SshHostKeyTrustTests` (decision logic, fingerprint format, tunnel accept/re-key/reuse rules), `ConnectionApiTests` (shown + reset, kept on edits / forgotten on SSH server change, recorded once and never overwritten), matrix row, `LegacyUpgradeApiTests` updated for the second migration. Live case `RealDatabaseMatrixApiTests.SshTunnel_TrustsTheHostKeyOnFirstUse_AndRefusesAChangedOne` (pins on first use, refuses a different trusted key, reset re-pins) was added but not run here: no Docker daemon in this environment. The criterion's "changed key" is simulated by changing the trusted fingerprint rather than rebuilding the bastion.
- 2026-12-13: follow-up `ssh-host-key-confirm-on-test` (option 3 of the decision: show and confirm the fingerprint during Test connection).
