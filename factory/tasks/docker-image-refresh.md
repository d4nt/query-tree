---
title: Re-test the Docker image layout, keyfile and email templates
status: todo
priority: p2
initiative: release
phase: 5
tags: [docker, ops]
created: 2026-11-30
---

## Context

The Dockerfile is on `dotnet/sdk:10.0` -> `dotnet/aspnet:10.0` and builds the SPA in a Node
stage, but the runtime layout from the original image (`/var/lib/querytree` volume, keyfile
location, `EmailTemplates/` at the app root) hasn't been re-checked end to end.

## Acceptance criteria

- [ ] The image runs as a non-root user; data (SQLite db, keyfile, SSH keys) survives recreating the container
- [ ] A user-supplied keyfile (`Passwords:Keyfile`) works; secrets saved before a restart still decrypt
- [ ] A scheduled report email renders with the copied `EmailTemplates/` (MailHog)
- [ ] `Customization:BaseUri` works behind a reverse proxy in compose
- [ ] Image size and base-image tags recorded; health check added if missing

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
