---
title: "Whether to refuse mail servers with an untrusted certificate"
status: open
initiative: release
tasks: [verify-smtp-server-certificate]
created: 2026-12-26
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

(open)
