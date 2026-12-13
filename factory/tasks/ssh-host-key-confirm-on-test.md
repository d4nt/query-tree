---
title: "Show and confirm the SSH host key during Test connection"
status: todo
priority: p3
initiative: engine-review
use_case: "Connect a database"
phase: 4
tags: [security, ssh]
depends_on: [ssh-host-key-verification]
created: 2026-12-13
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

- [ ] `POST /api/v1/connections/test` returns the host key fingerprint the SSH server presented (when SSH is used and the key exchange got that far), documented in docs/api.md
- [ ] The connection form shows it after a test and lets the user confirm it; a confirmed fingerprint is saved with the connection (create and update) and is then the only key accepted
- [ ] A changed key during a test of a saved connection still reports the mismatch (as today) and offers the reset
- [ ] API tests for the new response field and for saving a confirmed fingerprint; SPA unit or E2E coverage for the confirm step

## Notes

- 2026-12-13: created as a follow-up of `ssh-host-key-verification` (option 3 of decision `ssh-host-key-trust`, layered on trust on first use).
