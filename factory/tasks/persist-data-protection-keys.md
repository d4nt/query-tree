---
title: "Persist ASP.NET Core data protection keys"
status: done
priority: p2
initiative: release
phase: 5
branch: task/persist-data-protection-keys
pr: 63
created: 2026-12-04
updated: 2026-12-14
---

## Context

Found in `security-identity-and-secrets`. The sign-in cookie, anti-forgery tokens and Identity's
password-reset / email-confirmation tokens are protected with ASP.NET Core data protection keys.
`Web/Program.cs` doesn't configure them, so the framework default applies (on Linux,
`~/.aspnet/DataProtection-Keys` of the process user, stored unencrypted).

- In the Docker image that folder isn't on the `/var/lib/querytree` volume: recreating the
  container signs everyone out and breaks open reset links.
- Behind a load balancer each server has its own keys, so a cookie issued by one server is
  rejected by another (the docs already promise load-balanced setups work if they share
  `querytree.key`).

Documented as a known limitation in `docs/security.md` (section "ASP.NET Core data protection keys").

## Acceptance criteria

- [x] A setting (e.g. `DataProtection:KeysFolder`) persists the keys with `PersistKeysToFileSystem`; the Docker image points it under `/var/lib/querytree`
- [x] A fixed application name (`SetApplicationName`) so servers sharing the folder accept each other's cookies
- [x] Decide and document whether the keys are encrypted at rest (e.g. derived from `querytree.key`) and how folder permissions are set (owner-only, like the key file)
- [x] `docs/security.md`, `docs/docker.md` and `docs/customizing.md` updated; ApiTests prove a cookie issued by one app instance is accepted by a second instance sharing the folder

## Notes

- 2026-12-04: created from the `security-identity-and-secrets` review.
- 2026-12-13: confirmed in the Docker image (`docker-image-refresh`): after recreating the container an
  old sign-in cookie gets 401 (a plain `docker restart` keeps it). The image now runs as uid 1654,
  so the folder under `/var/lib/querytree` must be writable by that user. docs/docker.md links here.
- 2026-12-14: done. `DataProtection:KeysFolder` (`HostConfiguration.AddQueryTreeDataProtection`,
  called from `Program.cs`) persists the keys with `PersistKeysToFileSystem`; relative paths resolve
  against the content root; unset keeps the framework default. Application name fixed to `QueryTree`
  (`SetApplicationName`), so upgrading signs everyone out once. The Dockerfile sets
  `DataProtection__KeysFolder=/var/lib/querytree/dataprotection-keys`; the app creates it at start-up
  as uid 1654 (owner of the volume). Decision (documented in docs/security.md): keys are **not**
  encrypted at rest (a key derived from `querytree.key`, which lives on the same volume, would add
  nothing); a missing folder is created mode 0700, an existing one is left alone with a start-up
  warning if group/other can read or write it (like the key file). ApiTests
  (`DataProtectionApiTests`): cookie + anti-forgery token from one instance accepted by a second
  sharing the folder (and by a replacement instance), reset token likewise, cookie rejected with
  separate folders, fixed application name, folder created 0700. The test factory now gives every
  test app its own keys folder. Docker image itself not built here (no Docker in the session).
