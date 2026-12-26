---
title: Verify scheduled report email delivery against a real SMTP server
status: done
priority: p3
initiative: release
phase: 5
use_case: Schedule a report
tags: [email]
branch: task/live-email-delivery-check
pr: 100
created: 2026-11-30
updated: 2026-12-26
---

## Context

The MailKit 2 -> 5 upgrade was verified by build only; the Phase 3 "send test email" was checked
with MailHog. TLS/STARTTLS handling against a real provider (and Hangfire firing a schedule on
time) hasn't been checked.

## Acceptance criteria

- [ ] A scheduled report fires from Hangfire and arrives in MailHog with the xlsx/HTML content correct
      (not ticked: it fired and arrived with the right content, but in aiosmtpd, not MailHog, as there was no
      Docker; and decimals and dates are text cells in the xlsx: `excel-export-cell-types`)
- [x] Sending works with STARTTLS (587) and implicit TLS (465) against a real or realistic SMTP server
      (realistic: local aiosmtpd with TLS 1.3 and required sign-in, on ports 5587 and 5465)
- [x] `docs/mail.md` lists the settings that were verified

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 1 deferred check).
- 2026-12-26: started. No Docker in this environment, so a local SMTP server (aiosmtpd) stands in for MailHog.
- 2026-12-26: ran the published app (`RunHangfire=true`, SQLite data store) against the seeded sales
  schema on a local PostgreSQL 16. In each mode (plain, STARTTLS, implicit TLS) a daily schedule set through
  `/api/v1` fired from Hangfire and sent one message to both recipients: subject, HTML, text, inline logo and
  report link right, all 240 xlsx rows equal to `/results`. No real provider was used.
- 2026-12-26: found and fixed two bugs, with tests. (1) A schedule with more than one recipient never sent:
  addresses are saved joined with `, ` but split on `,`, and MimeKit refuses the leading space. (2) On
  the SQLite data store a failed send showed as Succeeded and was never retried, because all 20 workers
  got the job and those skipping it marked it succeeded: now one worker there, and send failures are logged.
  With a wrong SMTP password the job is now retried.
- 2026-12-26: follow-ups: `verify-smtp-server-certificate` (any certificate is accepted, confirmed with
  an expired one for another host; needs the decision `smtp-certificate-validation`), `excel-export-cell-types`.
