---
title: "Check the mail server's TLS certificate"
status: todo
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

- [ ] Carries out `smtp-certificate-validation`
- [ ] A test with a local TLS server covers a trusted and an untrusted certificate
- [ ] `docs/mail.md` (including *Verified settings*) and `docs/upgrading.md` describe the behaviour

## Notes

- 2026-12-26: created.
- 2026-12-29: `smtp-certificate-validation` decided (option 1: validate by default, with a setting to
  accept any certificate). Ready to start.
