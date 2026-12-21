---
title: "How to trust an SSH server's host key"
status: implemented
tasks: [ssh-host-key-verification, ssh-host-key-confirm-on-test]
created: 2026-12-11
decided: 2026-12-13
---

## Context

`SSHProxy.GetSshClient` (`Web/Managers/SSHProxy.cs`) never handles `HostKeyReceived`, so an SSH
tunnel accepts any host key. Anyone able to intercept traffic to the SSH host can pose as it, receive
the SSH password and see the database traffic. Fixing this means each connection needs a trusted host
key (stored on `DatabaseConnection`, shown in the UI and API, reset by the user), and the way it gets
trusted is a product choice: it affects the connection form, the API and what happens to existing
connections that already use SSH.

## Options

1. **Trust on first use (TOFU)** — the first successful connection stores the server's fingerprint;
   later connections with a different key are refused with a clear error. The connection page shows
   the fingerprint and a "Reset trusted key" action. Existing SSH connections get pinned on their next
   connect, so nothing breaks, but the very first connection is still unprotected.
2. **Explicit fingerprint field** — the user pastes the expected fingerprint (e.g. `SHA256:...`) when
   setting up SSH; connections fail until it matches. Strongest, but more setup friction, and every
   existing SSH connection stops working until someone enters a fingerprint.
3. **Explicit with TOFU as a convenience** — "Test connection" shows the fingerprint the server
   presented and asks the user to confirm it before it is saved (like an SSH client prompt);
   afterwards it works as option 2. Most secure and still guided; the most UI work. Existing
   connections are pinned on next successful connect (with a notice) or need re-confirming.

## Recommendation

Option 1: trust on first use, with the fingerprint visible and resettable. It closes the ongoing
interception risk with least friction and no breakage for existing installs. Option 3 can be layered
on later.

## Decision

Option 1, trust on first use, chosen by the maintainer on 2026-12-13 (the recommendation). The first
successful connection stores the SSH server's fingerprint on the connection; later connections that
present a different key are refused with a clear error. The fingerprint is shown on the connection
page and in the API, with a "Reset trusted key" action. Existing SSH connections are pinned on their
next successful connect, so upgrades break nothing. Option 3 (confirm the fingerprint during "Test
connection") may be layered on later.

## Consequences

- `DatabaseConnections` has a nullable `SshHostKeyFingerprint` column (migration
  `SshHostKeyFingerprint`); it is `SHA256:` plus the unpadded base64 of the host key's SHA-256, as
  `ssh-keygen -lf` prints it.
- `SSHProxy` checks the key in `HostKeyReceived` (logic in `Web/Managers/SshHostKeyTrust.cs`):
  nothing trusted accepts any key and `DbManager` records it on the connection; a stored key must
  match, otherwise the tunnel is refused before authentication with an error naming both
  fingerprints. Open tunnels are only shared with requests trusting the key they accepted.
- The fingerprint is shown in the API (`sshHostKeyFingerprint`) and on the database's Details tab;
  `DELETE /api/v1/connections/{id}/ssh-host-key` (admins) and "Reset trusted key" forget it.
  Changing the SSH server or port, or turning SSH off, forgets it too.
- Existing SSH connections (including upgraded legacy installs) are pinned on their next
  successful connection. The first connection remains unprotected, as chosen.
- `POST /connections/test` checks the stored key for a saved connection with an unchanged SSH
  server, and records nothing. Option 3 (confirm the key during Test connection) was layered on
  by task `ssh-host-key-confirm-on-test`: the test reports the presented key and its status, and a
  confirmed fingerprint sent on create/update becomes the trusted key.

## Notes

- 2026-12-13: decided (option 1) by the maintainer.
- 2026-12-13: implemented by `ssh-host-key-verification`.
- 2026-12-21: option 3 layered on by `ssh-host-key-confirm-on-test` (confirm the key during Test connection).
