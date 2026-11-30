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

As environment variables (for example in [Docker](docker.md)), the same settings are
`Email__SmtpHost`, `Email__SmtpPort` and so on. Keep the password out of `appsettings.json` and
pass it this way.

To check it works, open any report, click **Schedule & email**, then **Send test email to me**.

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
