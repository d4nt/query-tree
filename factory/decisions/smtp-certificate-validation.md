---
title: "Whether to refuse mail servers with an untrusted certificate"
status: implemented
initiative: release
tasks: [verify-smtp-server-certificate]
created: 2026-12-26
decided: 2026-12-29
---

## Context

QueryTree accepts any TLS certificate from the mail server (see the task). Turning validation on
closes that, but email stops on an install whose mail server uses a self-signed, private-CA or
mismatched certificate until its administrator acts.

## Options

1. **Validate by default, with a setting to accept any certificate** (e.g.
   `Email:AllowInvalidCertificate=true`): secure by default, one-line way back. Needs an upgrade note.
2. **Validate always**: simplest, but administrators must add their CA to the system store, and a
   name mismatch has no way round.
3. **Keep accepting by default, with an opt-in to validate**: breaks nobody, but leaves almost
   every install exposed.

## Recommendation

Option 1.

## Decision

**Option 1: validate by default, with a setting to accept any certificate.** Chosen by the maintainer
on 2026-12-29, following the recommendation: secure by default, with a one-line way back for installs
whose mail server has a self-signed, private-CA or mismatched certificate.

## Consequences

Email stops on those installs after upgrading until the administrator trusts the certificate or turns
the setting on, so `docs/upgrading.md` must say so. `verify-smtp-server-certificate` carries this out.

Implemented as option 1 on PR PRNUM; `docs/upgrading.md` carries the upgrade note.
