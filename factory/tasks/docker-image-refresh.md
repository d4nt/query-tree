---
title: Re-test the Docker image layout, keyfile and email templates
status: done
priority: p2
initiative: release
phase: 5
tags: [docker, ops]
branch: task/docker-image-refresh
pr: 57
created: 2026-11-30
updated: 2026-12-13
---

## Context

The Dockerfile is on `dotnet/sdk:10.0` -> `dotnet/aspnet:10.0` and builds the SPA in a Node
stage, but the runtime layout from the original image (`/var/lib/querytree` volume, keyfile
location, `EmailTemplates/` at the app root) hasn't been re-checked end to end.

## Acceptance criteria

- [x] The image runs as a non-root user; data (SQLite db, keyfile, SSH keys) survives recreating the container
- [x] A user-supplied keyfile (`Passwords:Keyfile`) works; secrets saved before a restart still decrypt
- [x] A scheduled report email renders with the copied `EmailTemplates/` (MailHog)
- [x] `Customization:BaseUri` works behind a reverse proxy in compose
- [x] Image size and base-image tags recorded; health check added if missing

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-12-13: started on branch `task/docker-image-refresh`.
- 2026-12-13: found the image on master didn't start at all: Dependabot (#15, #17) had moved it to
  `sdk:11.0` / `aspnet:11.0`, and the `net10.0` app fails on the 11.0 runtime ("You must install or
  update .NET ... Microsoft.NETCore.App 10.0.0 ... found 11.0.1"). Pinned back to 10.0 and told
  Dependabot to skip major updates of the two .NET images (they move with `TargetFramework`).
- 2026-12-13: image now runs as the base image's `app` user (uid/gid 1654, `USER $APP_UID`);
  `/var/lib/querytree` is created owned by it (mode 700). Checked with `docker run`: `ps` shows
  `app` as PID 1; db, wal and key file are 1654-owned; a connection (password), SSH key upload and
  `querytree.key` hash were identical after `docker rm -f` + a new container on the same named
  volume (`/connections/1/status` ok, tables listed, key still listed). A volume with root-owned
  files (as the old root image left them) stops start-up with `SQLite Error 8: 'attempt to write a
  readonly database'`; the `chown -R 1654:1654` one-off in docs/docker.md and docs/upgrading.md
  fixes it (verified).
- 2026-12-13: user keyfile: a 32-byte file bind-mounted read-only at `/run/secrets/querytree.key`
  with `Passwords__Keyfile` set. No `querytree.key` written to the volume; the stored password
  still decrypted after `docker restart` and after recreating the container; with a different key
  file the status call fails (500) and works again with the right one. A root-owned `600` file
  fails with `UnauthorizedAccessException`; a `644` file works with the "readable by other users"
  warning. Documented.
- 2026-12-13: email: in compose (MailHog, seeded PostgreSQL) a daily schedule set two minutes ahead
  was sent by Hangfire at the set time (`lastRunStatus: Succeeded`) to the recipient; text and HTML
  parts come from `/app/EmailTemplates` (no `{reportname}`/`{editurl}` left, link
  `http://localhost:54182/reports/1`), with the `.xlsx` attachment. The test-send endpoint and the
  confirmation email also arrived.
- 2026-12-13: sub-folder: new compose `proxy` profile runs a second QueryTree with
  `Customization__BaseUri=/reports` behind nginx (`docker/proxy/nginx.conf`) on :8088. Checked:
  `index.html` (on `/reports/` and on a deep link) has `<base href="/reports/" />`, assets load
  under the prefix, register/session work through the proxy, cookies are `path=/reports`, email
  links are `http://localhost:8088/reports/...`, `/` redirects to `/reports/` keeping the port, and
  the app also serves the base href when the prefix is stripped. Not clicked through in a real
  browser (curl only).
- 2026-12-13: `HEALTHCHECK` added (`docker/healthcheck.sh`, bash `/dev/tcp` GET
  `/api/v1/settings`; the image has no curl). Healthy with the default port,
  `ASPNETCORE_HTTP_PORTS=5000`, `ASPNETCORE_URLS` (single and `;`-list), `BaseUri` set; unhealthy
  when nothing listens. Compose's QueryTree now sets `ASPNETCORE_HTTP_PORTS` instead of
  `ASPNETCORE_URLS`. Sizes and base tags recorded in docs/docker.md: 461 MB (133 MB gzipped),
  `aspnet:10.0` = 10.0.16 on Ubuntu 24.04, `node:26-alpine` = 26.15.
- 2026-12-13: not changed here: recreating the container still signs everyone out (old cookie 401
  after recreate, 200 after a plain restart), because data protection keys live in
  `/home/app/.aspnet`. That's `persist-data-protection-keys`; docs/docker.md points at it. The log
  line `Cannot load library libgssapi_krb5.so.2` on PostgreSQL connections is harmless and noted in
  docs/docker.md. The SSH-tunnel connection itself wasn't exercised in the container (key upload and
  persistence only), and the build ran only on linux/amd64.
- 2026-12-13: answered D1: docs/docker.md size figures now on one basis (disk: 461 MB image, 351 MB base; compressed: 133 / 100 MB).
