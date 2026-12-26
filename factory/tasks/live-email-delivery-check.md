---
title: Verify scheduled report email delivery against a real SMTP server
status: in-progress
priority: p3
initiative: release
phase: 5
use_case: Schedule a report
tags: [email]
branch: task/live-email-delivery-check
created: 2026-11-30
updated: 2026-12-26
---

## Context

The MailKit 2 -> 5 upgrade was verified by build only; the Phase 3 "send test email" was checked
with MailHog. TLS/STARTTLS handling against a real provider (and Hangfire firing a schedule on
time) hasn't been checked.

## Acceptance criteria

- [ ] A scheduled report fires from Hangfire and arrives in MailHog with the xlsx/HTML content correct
- [ ] Sending works with STARTTLS (587) and implicit TLS (465) against a real or realistic SMTP server
- [ ] `docs/mail.md` lists the settings that were verified

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 1 deferred check).
- 2026-12-26: started. No Docker in this environment, so a local SMTP server (aiosmtpd) stands in for MailHog.
