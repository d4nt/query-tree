---
title: Cookie-based, same-origin auth for the SPA
status: implemented
initiative: api
created: 2026-11-29
decided: 2026-11-29
---

## Context

The new React SPA needed an auth model for `/api/v1`: tokens, or the existing Identity cookie.

## Decision

**Cookie auth, same origin.** The SPA is served by the ASP.NET Core app (dev via the Vite proxy), so
the Identity cookie works unchanged; mutations need anti-forgery (`GET /api/v1/antiforgery` +
`X-XSRF-TOKEN` header). No CORS policy is needed.

## Consequences

Implemented in Phases 2–3; documented in `docs/api.md`. Rate limiting on `/api/v1/auth/*` is
tracked in the `security-review` task.
