# Configuring email

QueryTree sends email for invitations, email confirmation, password resets and
[scheduled reports](scheduling.md). Point it at any SMTP server in the `Email` section of the
configuration (see [Customizing](customizing.md) for where settings live):

```json
"Email": {
  "SmtpHost": "smtp.example.com",
  "SmtpPort": 587,
  "SmtpUser": "querytree@example.com",
  "SmtpPassword": "…",
  "SenderAddress": "reports@example.com",
  "UseSSL": false,
  "UseAuthentication": true
}
```

- **SmtpHost** / **SmtpPort**: your mail server.
- **UseSSL**: `true` for an SSL connection from the start (usually port 465). With `false`,
  QueryTree still upgrades to TLS (STARTTLS) when the server offers it (usually port 587).
- **UseAuthentication**: `true` to sign in with **SmtpUser** and **SmtpPassword**.
- **SenderAddress**: the From address. Emails are sent from "QueryTree" at this address.
- **AllowInvalidCertificate**: `false` by default. QueryTree checks the mail server's TLS certificate
  (a trusted issuer, not expired, matching **SmtpHost**) and refuses to send, or to hand over the
  user name and password, when it fails. Set `true` only for a server with a self-signed or
  private-CA certificate, or one issued for another host name, that you can't fix; the connection is
  then encrypted but the server's identity isn't proven. Better: add your CA to the system trust store.

As environment variables (for example in [Docker](docker.md)), the same settings are
`Email__SmtpHost`, `Email__SmtpPort` and so on. Keep the password out of `appsettings.json` and
pass it this way.

To check it works, open any report, click **Schedule & email**, then **Send test email to me**.

## Verified settings

Checked on 2026-12-26 with a published build, reports from PostgreSQL and a local test SMTP server
([aiosmtpd](https://aiosmtpd.aio-libs.org/)). In each mode the test email and a schedule fired by the
background job server arrived, the schedule once for both of its recipients, with the text and HTML
versions and the `.xlsx` attachment. The attachment had every row of the report.

| Mode | `UseSSL` | `UseAuthentication` | Test port | Usual port |
|---|---|---|---|---|
| STARTTLS (TLS 1.3), signed in with `AUTH PLAIN` | `false` | `true` | 5587 | 587 |
| TLS from the start (TLS 1.3), signed in with `AUTH PLAIN` | `true` | `true` | 5465 | 465 |
| No encryption, no sign-in (like MailHog) | `false` | `false` | 5025 | 1025 |

With the wrong password, or `UseSSL` the wrong way round for the port, the test email reports an error.
A scheduled report with the wrong password is retried.

**Not verified:** a real provider (Gmail, Microsoft 365, Amazon SES, …), delivery over the
internet, the standard ports themselves, TLS 1.2 or older, and OAuth sign-in, which QueryTree doesn't support.

**The mail server's certificate is checked** unless `AllowInvalidCertificate` is `true`. The checks above
ran before this, with the test server's self-signed certificate accepted. A test with a local TLS server
presenting a self-signed certificate for another host name covers the refusal (nothing is sent) and the
opt-out; a server with a certificate from a trusted public CA hasn't been tried.

## Templates

The scheduled report and invitation emails are filled in from the `EmailTemplates` folder
(`Web/EmailTemplates` in the source, the app folder of a published build). Each has an `.html` and
a `.txt` file, and both are sent, so mail clients can show either. These placeholders are replaced:

| Placeholder | Where | Value |
|---|---|---|
| `{systemname}` | every template | `Customization:SystemName` |
| `{logo}` | every `.html` template | `Customization:SystemLogo` as an image, or nothing (see below) |
| `{reportname}`, `{editurl}` | `ScheduledReport` | the report's name and the link to it |
| `{sender}`, `{url}` | `Invite…` | who sent the invitation and the link to accept it |

The logo is embedded in the message, so the emails load nothing from the network. It has to be a
PNG, JPEG or GIF file inside the app (`/images/...`, in `wwwroot`). With an SVG, or a logo on
another site, the emails show the system name alone. See [Customizing](customizing.md) for both
settings.

Email confirmation and password reset emails are short messages without a template.

## Gmail

```json
"Email": {
  "SmtpHost": "smtp.gmail.com",
  "SmtpPort": 465,
  "SmtpUser": "youremail@gmail.com",
  "SmtpPassword": "your app password",
  "SenderAddress": "youremail@gmail.com",
  "UseSSL": true,
  "UseAuthentication": true
}
```

Google needs an [app password](https://myaccount.google.com/apppasswords) for this, which needs
2-Step Verification on the account.

## Development: MailHog

The Docker Compose environment includes [MailHog](https://github.com/mailhog/MailHog), which
catches every email instead of delivering it. QueryTree in compose is already set up to use it.
Read the emails at <http://localhost:8025>. To use it from `dotnet run`, start it with
`docker compose up -d mailhog` and set `Email__SmtpHost=localhost`, `Email__SmtpPort=1025`,
`Email__UseSSL=false` and `Email__UseAuthentication=false`.
