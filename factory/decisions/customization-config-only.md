---
title: Branding is configuration-only (no admin UI)
status: implemented
initiative: spa
created: 2026-11-30
decided: 2026-11-30
---

## Context

Logo, system name and extra CSS come from the `Customization` config section. Should the SPA have
an admin UI for them?

## Decision

**Config-only for now.** Branding stays in appsettings / environment variables; the SPA applies it
via `GET /api/v1/settings`. No admin UI, because branding is site-wide and there's no site-admin role.

## Consequences

Revisit if per-organisation branding or a site-admin role is wanted (open a new decision).
