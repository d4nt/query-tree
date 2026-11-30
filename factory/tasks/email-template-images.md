---
title: "Replace the dead image links in the email templates"
status: todo
priority: p3
initiative: release
phase: 5
created: 2026-11-30
tags: [email]
---

## Context

The HTML email templates in `Web/EmailTemplates/` load their images from the old hosted service
(`https://app.querytreeapp.com/Content/...` and `https://s3-eu-west-1.amazonaws.com/querytree.email/...`).
Those no longer load, so scheduled-report and invitation emails show broken images (seen in
MailHog while refreshing the docs). The templates are also old Mailchimp exports (~700 lines each).

## Acceptance criteria

- [ ] No email template references querytreeapp.com or the old S3 bucket
- [ ] Images are either embedded (inline CID attachments or data URIs) or dropped in favour of a simpler template that respects `Customization:SystemName`/`SystemLogo`
- [ ] Scheduled-report and invitation emails checked in MailHog

## Notes

- 2026-11-30: created from findings while refreshing the docs (`docs-refresh`).
