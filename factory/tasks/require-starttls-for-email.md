---
title: "Add a setting to require STARTTLS for email"
status: todo
priority: p3
initiative: release
phase: 5
tags: [email, security]
depends_on: [verify-smtp-server-certificate]
created: 2026-12-29
---

## Context

With `Email:UseSSL=false` (the default), `EmailSender.SendMail` (`Web/Services/MessageServices.cs`) uses
TLS only if the mail server offers STARTTLS (MailKit's `StartTlsWhenAvailable`). Someone able to intercept
the connection can remove the offer; QueryTree then sends the SMTP user name, password and message in clear,
and the certificate check from `verify-smtp-server-certificate` never runs. Confirmed in the review of
PR #114 with a test server that offers sign-in but not STARTTLS. `docs/mail.md` warns about it and
recommends `UseSSL=true` (port 465), but some servers only offer STARTTLS on port 587.

Servers without TLS (MailHog, a local relay) must keep working when the setting is off.

## Acceptance criteria

- [ ] A setting makes QueryTree refuse to sign in or send when the server doesn't offer STARTTLS (MailKit's
  `SecureSocketOptions.StartTls`); off by default, so existing installs keep sending
- [ ] Tests with a server that doesn't offer STARTTLS: with the setting, an error and no `AUTH` or `MAIL`;
  without it, delivered as now
- [ ] `docs/mail.md` describes the setting, and how it combines with `UseSSL` and `AllowInvalidCertificate`

## Notes

- 2026-12-29: created. Follow-up from the review of PR #114.
