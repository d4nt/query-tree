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

### Signing out

**Log out** deletes the cookie in that browser. It doesn't invalidate a copy of the cookie held
elsewhere; that copy keeps working until it expires, the password changes or the account is signed
out everywhere.

**Sign out everywhere**, on the **Profile & security** page, ends every session of the account. Use
it after losing a device, or if someone may have copied the cookie. It updates the security stamp, so:

- this browser is signed out straight away
- every other session, copied cookies included, stops working at its next check, within 5 minutes
- unused password-reset and email-confirmation links sent earlier stop working (a password change or
  reset cancels them too). Ask for a new one if you still need it.

It asks for confirmation but not for the password, and the password stays the same. If someone else
may know the password, change it instead: that also signs out the other sessions.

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

QueryTree stores the passwords of the databases you connect, SSH passwords, uploaded SSH private
keys and the private keys (and passphrases) of Snowflake connections that sign in with a key pair. The built-in password manager encrypts each one with AES-GCM and keeps it in the `Secrets`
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
  it blank keeps the stored one. Uploaded SSH keys are listed by file name only; a Snowflake
  private key isn't listed at all (the connection only says it signs in with a key pair).
- **Logs never include a secret.** Connection errors are logged and shown with the database
  driver's message, which names the user but not the password.

The ApiTests check the last two points: `ApiTests/SecretsApiTests.cs` stores a password, an SSH
password, an SSH key and a Snowflake private key and passphrase, calls every API endpoint, and fails if any of them (or the key file, the
encrypted values, a password hash or a security stamp) appears in a response or in the log.

## SSH host keys

When a database is reached through an SSH tunnel, QueryTree checks the SSH server's host key, so
that someone who can intercept the traffic to it can't pose as the server, collect the SSH password
and read the database traffic. It works like `ssh`'s *trust on first use*:

- **Test connection** on the connection form shows the fingerprint (`SHA256:...`, as
  `ssh-keygen -lf` prints it) of the host key the SSH server presented. Compare it with the
  server's own key and choose **Trust this key**: saving the connection then stores that key, and
  QueryTree accepts no other, even on the very first connection.
- Without a confirmed key, the first time a connection's tunnel opens QueryTree records the
  server's host key fingerprint on the connection. Connections that used SSH before this check
  existed are pinned the same way on their next successful connection.
- From then on, a server presenting a different key is refused before QueryTree signs in to it,
  and the error names both fingerprints. Reports on that database fail until it's resolved.
- The fingerprint is shown on the database's **Details** tab (and in the API as
  `sshHostKeyFingerprint`). Compare it with the server's own key, e.g.
  `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` on the SSH server.
- If the server's key really changed (a rebuilt or replaced server), **Test connection** while
  editing the connection reports the change with both fingerprints; a database admin who expected
  it chooses **Trust the new key** and saves, which replaces the trusted key. Or they use
  **Reset trusted key** on the Details tab (`DELETE /api/v1/connections/{id}/ssh-host-key`); the
  next connection then trusts the key the server presents. Pointing a connection at another SSH
  server or port also forgets the old key.

If nobody confirms the key during the test, the very first connection is not protected: make it
from a network you trust, or check the recorded fingerprint against the server's afterwards.

## SSH tunnel local ports

A tunnel is a port on `127.0.0.1` (10102-11102) that forwards to the database through the SSH
server. The database's own login still applies, but the port itself needs no QueryTree
credentials, so any process on the QueryTree host can connect to it while it is open. To limit that
window, QueryTree closes a tunnel 30-35 seconds after the last request on it started, or within
about 5 seconds of that request finishing if it ran longer, and opens a new one for the next
request. A connection in steady use keeps its port open the whole time. A tunnel with no new
request for 10 minutes is closed even if a query is still running. The port listens on loopback
only, never on the network. The remaining risk: a hostile local process can use the tunnel for as
long as it is open, so don't run untrusted code on the host, and give QueryTree a database user
with only the access its reports need.

## ASP.NET Core data protection keys

The sign-in cookie, anti-forgery tokens and the links in password-reset and email-confirmation
emails are protected with ASP.NET Core's data protection keys, which are separate from
`querytree.key`. Set **`DataProtection:KeysFolder`** to the folder QueryTree keeps them in (a
relative path is resolved against the app folder). If the keys are lost, everyone is signed out and
open reset and confirmation links stop working; stored database passwords aren't affected.

- **Unset** (the default when running from source or a published build): ASP.NET Core's default
  place, on Linux `~/.aspnet/DataProtection-Keys` of the account QueryTree runs as. That survives
  restarts on one server.
- **The Docker image** sets it to `/var/lib/querytree/dataprotection-keys`, on the data volume, so
  recreating the container keeps everyone signed in (see [Docker](docker.md)).
- **Several servers behind a load balancer** must share one keys folder (a network share or
  volume every server can write), as well as the database and `querytree.key`. QueryTree uses a
  fixed data protection application name (`QueryTree`), so servers sharing the folder accept each
  other's cookies and links wherever the app is installed on each. `ApiTests/DataProtectionApiTests.cs`
  checks that a cookie and anti-forgery token issued by one instance, and a reset token, are
  accepted by a second instance sharing the folder, and that the cookie is rejected by one with its
  own keys.

The keys rotate every 90 days; ASP.NET Core adds new key files to the folder and keeps the old ones
to read what they protected.

**Permissions.** If the folder doesn't exist, QueryTree creates it readable, writable and listable
by its owner only (mode `0700` on Linux and macOS), like the key file. An existing folder is left
as it is; if other users can read or write it, QueryTree logs a warning at start-up. Fix that with
`chmod 700` on the folder. On Windows the folder takes the permissions of its parent, so put it
where only the QueryTree account and administrators can read.

**Not encrypted at rest.** The key files are plain XML. QueryTree doesn't encrypt them, so
ASP.NET Core logs the warning *No XML encryptor configured* when it creates a key; that is
expected. Encrypting them with a key derived from `querytree.key` would add little: both normally
sit on the same volume, so anyone who can read the keys folder can read the key file too. The
folder's permissions are the protection; treat it, and backups of it, like the key file. Anyone
with these keys can forge a sign-in cookie for any account.

Upgrading from a version without this setting signs everyone out once (the keys move, and the
application name changes).
