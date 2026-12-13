---
title: "Persist ASP.NET Core data protection keys"
status: todo
priority: p2
initiative: release
phase: 5
created: 2026-12-04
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

- [ ] A setting (e.g. `DataProtection:KeysFolder`) persists the keys with `PersistKeysToFileSystem`; the Docker image points it under `/var/lib/querytree`
- [ ] A fixed application name (`SetApplicationName`) so servers sharing the folder accept each other's cookies
- [ ] Decide and document whether the keys are encrypted at rest (e.g. derived from `querytree.key`) and how folder permissions are set (owner-only, like the key file)
- [ ] `docs/security.md`, `docs/docker.md` and `docs/customizing.md` updated; ApiTests prove a cookie issued by one app instance is accepted by a second instance sharing the folder

## Notes

- 2026-12-04: created from the `security-identity-and-secrets` review.
- 2026-12-13: confirmed in the Docker image (`docker-image-refresh`): after recreating the container an
  old sign-in cookie gets 401 (a plain `docker restart` keeps it). The image now runs as uid 1654,
  so the folder under `/var/lib/querytree` must be writable by that user. docs/docker.md links here.
