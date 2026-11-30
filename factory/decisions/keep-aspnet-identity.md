---
title: Keep ASP.NET Core Identity
status: implemented
initiative: foundations
created: 2026-11-28
decided: 2026-11-28
---

## Context

The app used the legacy `Microsoft.AspNetCore.Identity 2.2.0` packages. The question was whether to
upgrade or move to another identity solution.

## Decision

**Keep ASP.NET Core Identity** on the current packages. The 2.2 packages were redundant (all code
already used the shared-framework namespaces), there was no migration pain, and replacing it would
be churn with no benefit.

## Consequences

Legacy packages removed in Phase 1; cookie auth backs the SPA (see `cookie-same-origin-auth`).
