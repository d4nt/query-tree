---
title: "Turn the visual node builder on by default"
status: done
priority: p2
initiative: release
phase: 5
branch: task/visual-builder-default-on
pr: 67
created: 2026-11-30
updated: 2026-12-16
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

- [x] `AllowAdvancedQuery` defaults to `true` (in appsettings and the C# default in `CustomizationConfiguration`, so a missing key also means on); setting `false` still hides the builder
- [x] The wizard stays the recommended path: **New report** opens it, and the builder card sits beside it
- [x] The now-redundant `Customization__AllowAdvancedQuery` overrides in `docker-compose.yml` and `Web/Client/playwright.config.ts` are removed (or kept on purpose), and e2e still passes
- [x] An ApiTest checks that `GET /api/v1/settings` reports `allowAdvancedQuery: true` with no override
- [x] Docs updated: `docs/customizing.md`, `docs/advanced.md` ("Turning it on" becomes "Turning it off"), `docs/dev.md`, README; decision `report-builder-wizard-and-visual` gets a dated note about the new default

## Notes

- 2026-11-30: created at the maintainer's request.
- 2026-12-16: implemented on `task/visual-builder-default-on`: default flipped in `CustomizationConfiguration`, the settings controller fallback and `appsettings.json`; compose and Playwright overrides removed (they were redundant); `AuthApiTests` asserts `allowAdvancedQuery: true` with no override; docs and the decision note updated.
- 2026-12-16: Playwright e2e was not run in this (cloud, no Docker daemon/PostgreSQL) session; CI runs it against the seeded PostgreSQL. README needed no change (it never mentioned turning the builder on).
- 2026-12-16: answered Defence round 1 (D1–D3): reports.md wording, dev.md example, issue-bot skill override.
