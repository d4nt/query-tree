---
title: SPA stack — Vite, React, no UI library, ECharts
status: implemented
initiative: spa
created: 2026-11-30
decided: 2026-11-30
---

## Context

Choosing the frontend tooling for the React rewrite.

## Decision

- **Vite 8 + React 19 + TypeScript 7**, no SSR (authenticated app, same-origin API)
- **No UI component library**: the design mock-ups' `shared.css` ported as plain CSS
  (`src/styles/base.css` + `app.css`) with a small component set, keeping the white-label CSS custom properties
- **TanStack Query 5** for server state, **React Router 7** data router
- Charts: started on Recharts, moved to **Apache ECharts 6** (Apache-2.0) after Phase 3 for animation,
  axis-pointer tooltips and scrolling windows
- **English only** for v1 (no i18n resource pipeline)

## Consequences

Implemented in Phase 3; `npm audit` clean at the time.
