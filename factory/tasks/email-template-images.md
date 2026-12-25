---
title: "Replace the dead image links in the email templates"
status: done
priority: p3
initiative: release
phase: 5
created: 2026-11-30
updated: 2026-12-25
branch: task/email-template-images
pr: 96
tags: [email]
---

## Context

The HTML email templates in `Web/EmailTemplates/` load their images from the old hosted service
(`https://app.querytreeapp.com/Content/...` and `https://s3-eu-west-1.amazonaws.com/querytree.email/...`).
Those no longer load, so scheduled-report and invitation emails show broken images (seen in
MailHog while refreshing the docs). The templates are also old Mailchimp exports (~700 lines each).

## Acceptance criteria

- [x] No email template references querytreeapp.com or the old S3 bucket
- [x] Images are either embedded (inline CID attachments or data URIs) or dropped in favour of a simpler template that respects `Customization:SystemName`/`SystemLogo`
- [x] Scheduled-report and invitation emails checked in MailHog

## Notes

- 2026-11-30: created from findings while refreshing the docs (`docs-refresh`).
- 2026-12-25: done. Templates rewritten as small table-layout HTML with `{systemname}` and `{logo}`
  (embedded as a CID image; left out when `SystemLogo` isn't a PNG/JPEG/GIF in `wwwroot`), filled in by
  the new `EmailTemplateRenderer`, which also HTML-encodes values. Invitations now carry the text part too.
  Checked in MailHog from the published build with a custom `SystemName`: the schedule dialog's test
  email (same code as the scheduled job; Hangfire firing it is `live-email-delivery-check`) and
  invitations to a new and an existing user. The HTML was rendered in Chromium, not in real mail clients.
  Subjects, the "QueryTree" From name and the account emails don't use `SystemName` (unchanged).
