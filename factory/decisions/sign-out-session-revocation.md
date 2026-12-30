---
title: "How sign-out should revoke a session"
status: implemented
initiative: release
tasks: [revoke-session-on-sign-out]
created: 2026-12-27
decided: 2026-12-29
---

## Context

`POST /api/v1/auth/logout` only deletes the cookie in that browser. The sign-in ticket is
self-contained, so a copied cookie stays valid until it expires (14 days, sliding) or the
account's security stamp changes (checked every 5 minutes). See `docs/security.md`.

## Options

1. **Server-side sessions (`ITicketStore`)**: each sign-in is a row in the data store; sign-out
   deletes that row, so only that session ends. Most precise and what users expect from
   "sign out", but needs a new table (migrations for both data stores), cleanup of expired rows,
   and a lookup on every request.
2. **Update the security stamp on sign-out**: tiny change, and a copied cookie dies within 5
   minutes, but signing out on one device signs out every device, which surprises people.
3. **Keep sign-out as is and add "Sign out everywhere"** on the account page (updates the
   stamp): small, explicit, no new storage. A stolen cookie still survives a plain sign-out.

## Recommendation

Option 1 if sign-out must really end that session; otherwise option 3 as the cheapest honest
improvement. Recommended: option 3 now (small, no schema change), and revisit option 1 if
session-level control is wanted.

## Decision

**Option 3: keep sign-out as it is and add "Sign out everywhere" on the account page.** Chosen by the
maintainer on 2026-12-29, following the recommendation: small and explicit, with no new storage.
How it should work:

- It updates the account's security stamp and signs out the current browser too. Keeping this browser
  signed in would let someone with a stolen cookie sign the owner out and stay in themselves.
- It asks for confirmation but not for the password: the worst a stolen cookie can do with it is sign
  everyone out, itself included.
- Other devices are signed out at their next security stamp check (the existing 5-minute interval).

## Consequences

Carried out by `revoke-session-on-sign-out` (`POST /api/v1/account/sign-out-everywhere` and a button on the
account page).

- A copied cookie still survives an ordinary sign-out; `docs/security.md` must keep saying so.
- After "Sign out everywhere", a copied cookie can still be used until its next stamp check, up to 5 minutes later.
- Changing the stamp also cancels the account's unused password-reset and email-confirmation links. Confirmed
  by `ApiTests/SignOutApiTests.cs` and documented.
- Server-side sessions (option 1) stay possible later.
