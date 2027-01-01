---
title: "Optional configurable privacy/terms link on sign-in pages"
status: done
branch: task/optional-configurable-privacy-terms-link-on-sign-in-pages
pr: 121
priority: p3
initiative: release
created: 2026-12-06
updated: 2027-01-01
---

## Context

PR #37 dropped the privacy policy link from the sign-in pages (boilerplate from the old hosted service). Operators may still want to link their own privacy/terms page, e.g. via a `Customization` setting.

## Acceptance criteria

- [x] A `Customization` setting adds an optional privacy/terms link to the sign-in and register pages; nothing is shown when unset
- [x] Documented in `docs/customizing.md`

## Notes

- 2026-12-06: created.
- 2027-01-01: started.
- 2027-01-01: done (takes effect on merge): `Customization:PrivacyLinkUrl` and `PrivacyLinkText` (default text
  "Privacy policy"), returned by `GET /api/v1/settings`. Only http(s) and relative addresses are accepted
  (`Web/Api/PrivacyLink.cs`); anything else is ignored with a warning in the log at startup. The link opens in a new
  tab, and isn't shown on the forgot/reset password pages. Tests are in `ApiTests/PrivacyLinkApiTests.cs`.
- 2027-01-01: fix (Defence D1): protocol-relative `//host/path` addresses are now rejected like other non-app addresses, with a test case.
