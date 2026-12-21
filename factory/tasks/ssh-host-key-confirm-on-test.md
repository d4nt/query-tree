---
title: "Show and confirm the SSH host key during Test connection"
status: done
priority: p3
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [security, ssh]
depends_on: [ssh-host-key-verification]
decisions: [ssh-host-key-trust]
branch: task/ssh-host-key-confirm-on-test
pr: 82
created: 2026-12-13
updated: 2026-12-21
---

## Context

`ssh-host-key-verification` implemented option 1 of `factory/decisions/ssh-host-key-trust.md`
(trust on first use): the first tunnel a saved connection opens records the SSH server's host key,
and later tunnels refuse any other key. The very first connection is still unprotected, and the user
never sees which key was trusted until they open the Details tab.

The decision left option 3 open as a later layer: "Test connection" shows the fingerprint the SSH
server presented and asks the user to confirm it, and saving the connection stores that confirmed
fingerprint (instead of whatever the first tunnel after saving sees). Today `POST
/api/v1/connections/test` doesn't return the presented fingerprint, and a test of a new connection
records nothing.

## Acceptance criteria

- [x] `POST /api/v1/connections/test` returns the host key fingerprint the SSH server presented (when SSH is used and the key exchange got that far), documented in docs/api.md
- [x] The connection form shows it after a test and lets the user confirm it; a confirmed fingerprint is saved with the connection (create and update) and is then the only key accepted
- [x] A changed key during a test of a saved connection still reports the mismatch (as today) and offers the reset
- [x] API tests for the new response field and for saving a confirmed fingerprint; SPA unit or E2E coverage for the confirm step

## Notes

- 2026-12-13: created as a follow-up of `ssh-host-key-verification` (option 3 of decision `ssh-host-key-trust`, layered on trust on first use).
- 2026-12-21: work started on `task/ssh-host-key-confirm-on-test`.
- 2026-12-21: implemented. `SSHProxy.PresentedHostKeyFingerprint` (set in `HostKeyReceived`, also for a refused key) flows out through `SSHProxyManager.TryUseProxy` and the new virtual `DbManager.TestDbConnection` (`ConnectionTestOutcome`). `POST /connections/test` returns `sshHostKeyFingerprint` + `sshHostKeyStatus` (`new` / `trusted` / `changed`, `SshHostKeyTrust.Status`, enum `SshHostKeyStatus`), and records nothing. The connection body takes an optional confirmed `sshHostKeyFingerprint` (checked by `SshHostKeyTrust.IsFingerprint`: `SHA256:` + 43 base64, else 400 on that field): a test holds the server to it, create/update store it as the trusted key (replacing any other; omitted keeps today's behaviour). No new route. SPA: `connectionForm.ts` (`sshHostKeyFingerprint` state, `setField` forgets it when the SSH server/port/tunnel changes, `hostKeyPrompt`, `confirmHostKey`, payload field); `ConnectionFormPage` shows a host key panel after a test: "Trust this key" (new), confirmed + Undo, "matches" (trusted), and on a changed key the mismatch with both fingerprints and "Trust the new key" (replaces the trusted key on save; the Details tab's "Reset trusted key" still works). Docs: api.md (test response, body field), security.md (*SSH host keys*), README.
- 2026-12-21: tests: `SshHostKeyConfirmApiTests` (a fake `DbManager.TestDbConnection` applying `SshHostKeyTrust.Decide`: new / trusted / changed, key reported after a later failure, none without SSH or key exchange, confirmed key on create/update/test, changed key then confirm-and-save, malformed fingerprints refused on create/update/test, the real `DbManager` against an unreachable SSH port), `SshHostKeyTrustTests` (`Status`, `IsFingerprint`, presented key on refusal), SPA `tests/unit/connectionForm.test.ts` (prompt kinds, confirm, payload, forgetting on SSH server change). The live bastion test (`RealDatabaseMatrixApiTests.SshTunnel_TrustsTheHostKeyOnFirstUse_AndRefusesAChangedOne`) gained assertions for the reported key (new / changed) but was not run here (no Docker); the confirm step in the page itself has no E2E test (the Playwright flow has no SSH server).
