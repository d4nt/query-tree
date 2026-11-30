---
title: "Turn the visual node builder on by default"
status: todo
priority: p2
initiative: release
phase: 5
created: 2026-11-30
use_case: Build a report
tags: [spa, config]
---

## Context

Asked for by the maintainer (2026-11-30). The visual node builder is behind
`Customization:AllowAdvancedQuery`, which defaults to `false` in `Web/appsettings.json`, so a fresh
install only offers the guided wizard. Docker Compose and the Playwright config already set it to
`true`. Decision `report-builder-wizard-and-visual` made the wizard the default *entry point* and
the builder optional; this changes only the setting's default: the wizard stays the
"Recommended" first choice and **New report** still opens it.

Existing installs that set `AllowAdvancedQuery: false` explicitly keep the builder off.

## Acceptance criteria

- [ ] `AllowAdvancedQuery` defaults to `true` (in appsettings and the C# default in `CustomizationConfiguration`, so a missing key also means on); setting `false` still hides the builder
- [ ] The wizard stays the recommended path: **New report** opens it, and the builder card sits beside it
- [ ] The now-redundant `Customization__AllowAdvancedQuery` overrides in `docker-compose.yml` and `Web/Client/playwright.config.ts` are removed (or kept on purpose), and e2e still passes
- [ ] An ApiTest checks that `GET /api/v1/settings` reports `allowAdvancedQuery: true` with no override
- [ ] Docs updated: `docs/customizing.md`, `docs/advanced.md` ("Turning it on" becomes "Turning it off"), `docs/dev.md`, README; decision `report-builder-wizard-and-visual` gets a dated note about the new default

## Notes

- 2026-11-30: created at the maintainer's request.
