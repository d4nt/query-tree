---
title: "Revoke the session server-side on sign-out"
status: todo
priority: p3
initiative: release
phase: 5
decisions: [sign-out-session-revocation]
created: 2026-12-04
updated: 2026-12-29
---

## Context

Found in `security-identity-and-secrets`. Signing out (`POST /api/v1/auth/logout`) only deletes
the cookie in that browser. The sign-in ticket is self-contained, so a copied cookie stays valid
until it expires (14 days, sliding) or the account's security stamp changes (password change or
reset; checked every 5 minutes). Documented in `docs/security.md`.

Options: update the security stamp on sign-out (signs out every device: simple, but surprising),
add a "sign out everywhere" action on the account page, or keep server-side sessions
(`ITicketStore`) so one session can be revoked.

## Acceptance criteria

- [ ] Choose the behaviour (a decision file if it isn't obvious) and implement it
- [ ] ApiTests: a cookie captured before sign-out (or "sign out everywhere") is rejected afterwards (allowing for the stamp-validation interval, or with it shortened in the test)
- [ ] `docs/security.md` updated

## Notes

- 2026-12-04: created from the `security-identity-and-secrets` review.
- 2026-12-27: behaviour isn't obvious, so recorded `sign-out-session-revocation` (options and recommendation); the task waits for it.
- 2026-12-29: `sign-out-session-revocation` decided (option 3: add "Sign out everywhere", which also signs
  out the current browser; ordinary sign-out is unchanged). Ready to start.
