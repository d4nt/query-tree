---
title: "Check the mail server's TLS certificate"
status: done
branch: task/verify-smtp-server-certificate
pr: 114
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
- [x] A test with a local TLS server covers a trusted and an untrusted certificate
  (`ApiTests/EmailCertificateTests.cs`, with TLS from the start and with STARTTLS: a certificate from a
  trusted test CA is accepted for the right host name and refused for another one or when expired; a
  self-signed one is refused before any sign-in or email, and accepted with the setting)
- [x] `docs/mail.md` (including *Verified settings*) and `docs/upgrading.md` describe the behaviour

## Notes

- 2026-12-26: created.
- 2026-12-29: `smtp-certificate-validation` decided (option 1: validate by default, with a setting to
  accept any certificate). Ready to start.
- 2026-12-29: done on PR #114 (takes effect on merge): validation on unless `Email:AllowInvalidCertificate=true`.
- 2026-12-29: review of PR #114. MailKit's revocation check refused certificates from a trusted private CA
  (no revocation list to read), so it is now off. The trusted case had been ticked as impossible to test;
  that was wrong: the tests now add a CA to the current user's root store and remove it afterwards
  (Linux only, skipped elsewhere). Added host name, expiry and STARTTLS cases. With `UseSSL=false` a hidden
  STARTTLS offer still means everything is sent in clear: documented, follow-up `require-starttls-for-email`.
