# Security settings

This page lists how QueryTree signs people in and keeps the secrets it stores, and what to do when
you deploy it. To report a vulnerability, see [SECURITY.md](../SECURITY.md).

The values below are set in `Web/Program.cs` and `Web/Managers/PasswordManager.cs`. Apart from the
[rate limits](#rate-limits), they aren't configurable settings; change the code if you need
different ones.

## Accounts and passwords

QueryTree uses ASP.NET Core Identity with its own accounts (email and password).

| Setting | Value |
|---|---|
| Minimum password length | 8 characters |
| Required characters | at least one upper-case letter, one lower-case letter, one digit and one symbol (Identity's defaults) |
| Unique email address | required |
| Email confirmation | sent on registration, but not required to sign in |
| Password storage | Identity's password hasher (PBKDF2 with a per-password salt) |
| Password reset and email confirmation links | valid for 1 day (Identity's default), and a reset link works once |

The forgot-password form always answers the same way, whether or not an account exists for the
address.

## Lockout

Wrong passwords count towards a lockout: after **10 wrong passwords in a row** the account is locked
for **30 minutes**, even if the right password is then given. A successful sign-in resets the
count. Locked accounts can still reset their password by email; the lock lifts at the end of the 30
minutes.

Lockout limits guessing against one account. It doesn't limit how fast someone can try many
accounts, and it means anyone who knows an address can keep that account locked. The
[rate limits](#rate-limits) below cover that.

## Rate limits

The anonymous sign-in endpoints limit how many requests one client IP address can make in a fixed
window. Each endpoint has its own count. Over the limit, the request is refused with HTTP `429`, a
`Retry-After` header (seconds until the window resets) and the API error envelope with
`error.code = "rate_limited"`. Requests count whether or not they succeed. IPv6 clients are
counted per /64 prefix (one network), so changing address within it doesn't reset the count.

| Endpoint | Setting | Default |
|---|---|---|
| `POST /api/v1/auth/login` | `RateLimiting:Auth:Login` | 10 requests per 60 seconds |
| `POST /api/v1/auth/register` | `RateLimiting:Auth:Register` | 5 requests per 600 seconds |
| `POST /api/v1/auth/forgot-password` | `RateLimiting:Auth:ForgotPassword` | 5 requests per 600 seconds |
| `POST /api/v1/auth/reset-password` | `RateLimiting:Auth:ResetPassword` | 10 requests per 600 seconds |

Each setting has a `PermitLimit` (requests per window; `0` turns that limit off) and a
`WindowSeconds`. `RateLimiting:Enabled: false` turns all of them off. For example, in
`usersettings.json` (see [Customizing QueryTree](customizing.md#where-settings-live)):

```json
"RateLimiting": {
  "Auth": {
    "Login": { "PermitLimit": 20, "WindowSeconds": 60 }
  }
}
```

or, as an environment variable, `RateLimiting__Auth__Login__PermitLimit=20`.

- The counts are kept in memory by each running instance, so with several instances behind a load
  balancer a client can make up to the limit on each one. They reset when the app restarts.
- Behind a reverse proxy, every request comes from the proxy's address unless the app is told to
  read `X-Forwarded-For`; set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (see [HTTPS](#https)), or
  all your users share one count.
- People signing in from behind one shared address (an office network) share a count too. Raise
  the limits if that's your setup.

## Sign-in cookie

Signing in sets one cookie, `.AspNetCore.Identity.Application`, which holds the encrypted sign-in
ticket. QueryTree has no other authentication scheme.

| Flag | Value | Why |
|---|---|---|
| `HttpOnly` | on | scripts on the page can't read it |
| `SameSite` | `Lax` | other sites can't send it with their forms or background requests; following a link to QueryTree still works |
| `Secure` | when the request is HTTPS | see [HTTPS](#https) below |
| Lifetime | 14 days, sliding | the expiry moves forward while the cookie is in use |
| Remember me | persistent cookie | without it the browser drops the cookie when it closes (the 14-day limit still applies) |

Changing or resetting a password updates the account's security stamp. Every 5 minutes a signed-in
cookie is checked against that stamp, so the account's other sessions are signed out within 5
minutes of a password change.

Signing out deletes the cookie in that browser. It doesn't invalidate a copy of the cookie held
elsewhere; that copy keeps working until it expires or the password changes.

### Anti-forgery

Requests that change data need an anti-forgery token as well as the cookie: the SPA gets one from
`GET /api/v1/antiforgery` and sends it in the `X-XSRF-TOKEN` header. Its cookie, `XSRF-TOKEN`, is
also `HttpOnly`. See [JSON API](api.md).

## HTTPS

Run QueryTree behind HTTPS in production. The app turns on HSTS outside the Development
environment, and redirects HTTP to HTTPS when it serves HTTPS itself.

The sign-in and anti-forgery cookies are marked `Secure` when the request reached the app over
HTTPS. If a reverse proxy or load balancer handles TLS and forwards plain HTTP to QueryTree, tell
the app the original scheme, or the cookies aren't marked `Secure`:

```sh
ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
```

With this set, the app reads `X-Forwarded-For` and `X-Forwarded-Proto` from any proxy, so only
use it when QueryTree is reachable through the proxy alone.

## Stored secrets

QueryTree stores the passwords of the databases you connect, SSH passwords and uploaded SSH private
keys. The built-in password manager encrypts each one with AES-GCM and keeps it in the `Secrets`
table; see [Building a password manager](password-manager.md) for the format and for storing them
elsewhere.

- **The key file** (`Passwords:Keyfile`, default `querytree.key`) is created the first time a
  secret is saved. On Linux and macOS it's created readable and writable by its owner only (mode
  `0600`). If an existing key file can be read by other users, QueryTree logs a warning (once,
  the first time it reads the file) but leaves the file alone (it may be shared on purpose); fix it with
  `chmod 600 querytree.key`. On Windows the file takes the permissions of its folder, so keep it
  in a folder only the QueryTree account and administrators can read.
- **Anyone with both the key file and the database can read the stored passwords.** Protect
  backups that hold both as you would the passwords themselves.
- **The API never returns a stored secret.** Connection responses include the server, user name
  and SSH settings, but never a password or key. To change a password you type a new one; leaving
  it blank keeps the stored one. Uploaded SSH keys are listed by file name only.
- **Logs never include a secret.** Connection errors are logged and shown with the database
  driver's message, which names the user but not the password.

The ApiTests check the last two points: `ApiTests/SecretsApiTests.cs` stores a password, an SSH
password and an SSH key, calls every API endpoint, and fails if any of them (or the key file, the
encrypted values, a password hash or a security stamp) appears in a response or in the log.

## SSH host keys

When a database is reached through an SSH tunnel, QueryTree checks the SSH server's host key, so
that someone who can intercept the traffic to it can't pose as the server, collect the SSH password
and read the database traffic. It works like `ssh`'s *trust on first use*:

- The first time a connection's tunnel opens, QueryTree records the server's host key fingerprint
  (`SHA256:...`, as `ssh-keygen -lf` prints it) on the connection. Connections that used SSH before
  this check existed are pinned the same way on their next successful connection.
- From then on, a server presenting a different key is refused before QueryTree signs in to it,
  and the error names both fingerprints. Reports on that database fail until it's resolved.
- The fingerprint is shown on the database's **Details** tab (and in the API as
  `sshHostKeyFingerprint`). Compare it with the server's own key, e.g.
  `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` on the SSH server.
- If the server's key really changed (a rebuilt or replaced server), a database admin uses
  **Reset trusted key** on the Details tab (`DELETE /api/v1/connections/{id}/ssh-host-key`); the
  next connection trusts the key the server then presents. Pointing a connection at another SSH
  server or port also forgets the old key.

The very first connection is not protected: make it from a network you trust, or check the recorded
fingerprint against the server's afterwards.

## ASP.NET Core data protection keys

The sign-in cookie, anti-forgery tokens and password reset links are protected with ASP.NET Core's
data protection keys, which are separate from `querytree.key`. QueryTree doesn't configure where
they're kept, so ASP.NET Core uses its default (on Linux, `~/.aspnet/DataProtection-Keys` of the
account QueryTree runs as). In a container without a volume for that folder, or on several
servers behind a load balancer, the keys aren't shared or don't survive a restart: everyone is
signed out and open reset links stop working. Keeping these keys is tracked in
`factory/tasks/persist-data-protection-keys.md`.
