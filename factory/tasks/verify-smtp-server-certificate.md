---
title: "Check the mail server's TLS certificate"
status: done
branch: task/verify-smtp-server-certificate
pr: PRNUM
priority: p2
initiative: release
phase: 5
tags: [email, security]
decisions: [smtp-certificate-validation]
created: 2026-12-26
updated: 2026-12-29
---

## Context

`EmailSender.SendMail` (`Web/Services/MessageServices.cs`) sets a certificate callback that accepts
everything ("For demo-purposes"). Found by `live-email-delivery-check`: a server presenting an
expired, self-signed certificate for another host name was accepted over STARTTLS, and QueryTree
sent it the SMTP user name and password and the message. Anyone able to intercept the connection can read them,
report attachments included.

Validating by default can stop email on installs whose mail server has a private or mismatched certificate, so
how to change it is an open decision.

## Acceptance criteria

- [x] Carries out `smtp-certificate-validation` (`Email:AllowInvalidCertificate`, default false)
- [x] A test with a local TLS server covers a trusted and an untrusted certificate (`ApiTests/EmailCertificateTests.cs`: untrusted refused with nothing sent, accepted with the setting, default validates. A certificate from a trusted CA can't be installed in the test host, so the trusted path is MailKit's own default validation, not tested here)
- [x] `docs/mail.md` (including *Verified settings*) and `docs/upgrading.md` describe the behaviour

## Notes

- 2026-12-26: created.
- 2026-12-29: `smtp-certificate-validation` decided (option 1: validate by default, with a setting to
  accept any certificate). Ready to start.
- 2026-12-29: done on PR PRNUM (takes effect on merge): validation on unless `Email:AllowInvalidCertificate=true`.
