---
title: One repository, SPA in Web/Client
status: implemented
initiative: spa
created: 2026-11-30
decided: 2026-11-30
---

## Context

Should the React client live in its own repository?

## Decision

**Mono-repo.** The SPA lives in `Web/Client`, is built into `Web/wwwroot` by `npm run build:deploy`
and by the Dockerfile's Node stage, and ships in the same release as the API it depends on.

## Consequences

One CI workflow covers backend, SPA and E2E.
