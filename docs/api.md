# QueryTree API

A versioned JSON API (`/api/v1`) covering the same domain the web app exposes:
connections, queries, schedules, organisations and invitations. It is designed to
power a modern SPA frontend, but any HTTP client can use it.

## OpenAPI document

An [OpenAPI 3.1](https://spec.openapis.org/oas/v3.1.0) document describing every `/api/v1`
endpoint is served at **`/api/v1/openapi.json`** (under the sub-folder too, if
`Customization:BaseUri` is set). Point a client generator or an API explorer at it.

- It is generated from the controllers at runtime (`Microsoft.AspNetCore.OpenApi`,
  `Web/Api/ApiOpenApi.cs`). Routes and request shapes come from the code itself; success shapes
  and extra error statuses come from each action's `[ProducesResponseType]` / `[ApiErrors]`,
  which `OpenApiDocumentApiTests` checks against the routes and the authorisation matrix. It also describes the conventions below: the error envelope on every error
  status, camelCase JSON, the accepted names of enumeration fields, the sign-in cookie, and the
  `X-XSRF-TOKEN` header that every POST, PUT and DELETE needs (the `cookie` and `antiforgery`
  security schemes).
- It is served in the **Development** environment only, unless you set `OpenApi:Enabled` to
  `true` (or `false` to turn it off in Development); like `/settings` it needs no sign-in.
- **Which is authoritative**: the OpenAPI document, for what exists and its shapes (paths,
  methods, fields, status codes). This page explains how to use them: sign-in and anti-forgery
  flows, access rules, the query definition and examples. If the two disagree about a shape,
  the document is right and this page needs fixing.

`ApiTests/OpenApiDocumentApiTests.cs` checks that the document lists every controller route, that
each operation carries the conventions, and that every status the authorisation matrix observes
is documented.

## Conventions

- **Base URL**: `/api/v1`
- **Content type**: `application/json` for requests and responses
- **Naming**: camelCase property names
- **Dates/times**: ISO-8601 (e.g. `2026-11-29T13:39:47Z`)
- **Enums**: strings (e.g. `"postgresql"`, `"daily"`, `"canModifyQuery"` as booleans)
- **Errors**: every error — 400, 401, 404, 500, 502 — uses the same shape:

  ```json
  {
    "error": {
      "code": "not_found",
      "message": "The requested resource was not found.",
      "details": { "field": ["one or more reasons"] }
    }
  }
  ```

  `details` is only set for validation errors (otherwise it is absent or `null`).

### Error codes

| code             | status | meaning                                                        |
| ---------------- | ------ | -------------------------------------------------------------- |
| `unauthorized`   | 401    | Not signed in                                                  |
| `validation`     | 400    | Malformed body or invalid values (see `details`)               |
| `antiforgery`    | 400    | Mutation without a valid `X-XSRF-TOKEN` header (fetch a new token and retry) |
| `rate_limited`   | 429    | Too many sign-in attempts from this address; retry after the `Retry-After` header's seconds (see below) |
| `not_found`      | 404    | Resource doesn't exist **or** caller has no access to it       |
| `upstream_error` | 502    | The query failed against the target database                   |
| `invalid_definition` | 422 | A saved report's definition is missing or unreadable (re-save it in a builder) |
| `internal`       | 500    | Unexpected server error (details logged server-side only)      |

The 404-for-no-access behaviour matches the existing web app: it deliberately does
not reveal whether a resource exists.

Enumeration inputs (`type`, `frequency`, `dayOfWeek`, `accessType`, …) accept member
**names only**, case-insensitively: numbers such as `"1"` and comma lists are a `400`.
Email addresses match case-insensitively everywhere; invitation emails are stored lower case.

## Authentication

The API uses the same ASP.NET Identity cookie as the web app.

1. Sign in: `POST /api/v1/auth/login` with `{ "email", "password", "rememberMe" }`
   (JSON, anti-forgery token required — see below).
2. The Identity session cookie authenticates subsequent `/api/v1` requests — no
   `Authorization` header needed for a same-origin client.

Unauthenticated requests to `/api` get a `401` JSON error. Endpoints marked anonymous
(`/antiforgery`, `/settings`, `/auth/*`) are exempt.

### Anti-forgery on mutations

All mutating endpoints (POST/PUT/DELETE) are anti-forgery protected.

1. `GET /api/v1/antiforgery` → returns `{ "token": "..." }` **and** sets an
   `HttpOnly` `XSRF-TOKEN` cookie.
2. Send the token in the **`X-XSRF-TOKEN`** header on every mutating request.

Tokens are bound to the signed-in identity, so fetch a fresh one **after** signing
in if you are about to mutate. A missing, malformed or someone else's token is a `400`
with `error.code = "antiforgery"`. No mutating route is exempt (not even `auth/login`);
`ApiTests/AntiforgeryApiTests.cs` checks every route the app maps.

> There is no CORS configuration, by design: the React SPA is served by the same app in
> production, and in development the Vite dev server proxies `/api` (see `docs/dev.md`),
> so the browser always talks to one origin. Add a CORS policy only for a truly
> cross-origin client.

## Endpoints

### Session & settings

| Method | Path               | Description                        |
| ------ | ------------------ | ---------------------------------- |
| GET    | `/session`         | Current user, org, permissions     |
| GET    | `/antiforgery`     | Returns a token + sets the cookie (anonymous) |
| GET    | `/settings`        | Branding + feature flags (anonymous): `systemName`, `systemLogo`, `extraCss`, `allowAdvancedQuery`, `privacyLinkUrl`, `privacyLinkText` (both null when no privacy/terms link is configured) |
| GET    | `/openapi.json`    | The [OpenAPI document](#openapi-document) (anonymous; Development only unless `OpenApi:Enabled`) |

### Auth (anonymous)

All are `POST`, take JSON, need the anti-forgery token, and return `204` on success or a
`400` validation error. Fetch a **new** anti-forgery token after `login`/`register`
(tokens are bound to the identity).

| Path | Body | Notes |
| ---- | ---- | ----- |
| `/auth/login` | `email, password, rememberMe` | Sets the session cookie |
| `/auth/logout` | — | Clears it in this browser only; see also `/account/sign-out-everywhere` |
| `/auth/register` | `firstName, lastName, organisationName, email, password` | Creates the user and a new organisation, claims pending database invitations for that email, signs in, and sends an email-confirmation link (best effort). `details` names each invalid field |
| `/auth/forgot-password` | `email` | Always `204` (never reveals whether the account exists); emails a link to the SPA's `/reset-password` |
| `/auth/reset-password` | `email, code, password` | `code` from the emailed link |
| `/auth/confirm-email` | `userId, code` | From the emailed link (`/confirm-email` in the SPA) |

`login`, `register`, `forgot-password` and `reset-password` are rate limited per client IP
address (IPv6 clients per /64; by default 10 logins a minute; 5 registrations, 5 forgot-password and
10 reset-password requests per 10 minutes). Over the limit they return `429` with `error.code = "rate_limited"` and
a `Retry-After` header in seconds. The limits are configurable: see
[Security settings](security.md#rate-limits).

### Account (signed-in user)

| Method | Path | Description |
| ------ | ---- | ----------- |
| GET    | `/account` | Profile: names, email, `emailConfirmed`, `createdOn`, organisation, `otherDatabases` (databases shared from other organisations, with `accessType`) |
| PUT    | `/account` | `{ firstName, lastName }` |
| POST   | `/account/password` | `{ currentPassword, newPassword }`; keeps this session signed in. A wrong current password is a `400` with `details.currentPassword` |
| POST   | `/account/sign-out-everywhere` | No body. Ends every session of the account: clears this browser's cookie (fetch a new anti-forgery token) and refuses other copies within 5 minutes. Also cancels unused password-reset and email-confirmation links. See [Security settings](security.md#signing-out) |
| POST   | `/account/confirmation-email` | (Re)send the email-confirmation link |

`GET /session` →

```json
{
  "user": { "id": "…", "firstName": "Test", "lastName": "User", "email": "test@example.com" },
  "organisation": { "id": 1, "name": "Example Org" }
}
```

### Connections

| Method | Path                    | Description                                  |
| ------ | ----------------------- | -------------------------------------------- |
| GET    | `/connections`          | List connections the user can access         |
| POST   | `/connections`          | Create                                       |
| GET    | `/connections/{id}`     | Detail (+ permissions)                       |
| PUT    | `/connections/{id}`     | Update                                       |
| DELETE | `/connections/{id}`     | Delete                                       |
| POST   | `/connections/test`     | Validate a (not yet saved) connection body   |
| GET    | `/connections/{id}/status` | Ping the database                         |
| DELETE | `/connections/{id}/ssh-host-key` | Forget the trusted SSH host key (admins); returns the connection |
| GET    | `/connections/{id}/tables` | Tables, their columns and foreign keys (`502 upstream_error` if the database can't be reached) |
| GET    | `/connections/{id}/users` | People with access (Users tab)          |
| PUT    | `/connections/{id}/users` | Grant or change a person's role         |
| DELETE | `/connections/{id}/users/{email}` | Remove their access               |
| POST   | `/connections/{id}/preview` | Run an unsaved node graph (builders)   |

`POST /connections/test` takes a connection body (as below, without `name`) and
returns `{ "ok": true | false, "error": null | "...", "sshHostKeyFingerprint": null | "SHA256:...",
"sshHostKeyStatus": null | "new" | "trusted" | "changed" }` (the host key fields are described
under *SSH host keys* below; both are `null` without an SSH tunnel). When testing edits to a saved
connection, also send `"connectionId"`: omitted passwords then fall back to the stored
ones, and that connection's SSH key may be used. Otherwise `sshKeyId` must be one of the
caller's own uploaded keys.

`GET /connections/{id}/tables` returns columns **in the order the engine addresses them**
(node settings such as `FilterColumnIndex` are positions in this list). Foreign keys
carry `referencesTable` / `referencesColumn`:

```json
[{ "name": "orders", "displayName": "orders", "columns": [
  { "name": "customer_id", "dataType": "integer", "isPrimaryKey": false,
    "referencesTable": "customers", "referencesColumn": "customer_id" } ] }]
```

For Snowflake the tables come from `INFORMATION_SCHEMA.COLUMNS` of the connection's database
(every schema but `INFORMATION_SCHEMA`), ordered by schema, table and the columns' declared
order (`ORDINAL_POSITION`, so adding a column doesn't move the others). Tables in the connection's
`schema` are named alone (`ORDERS`), others as `SCHEMA.TABLE`, in the case Snowflake reports.
Primary keys and declared foreign keys come from `SHOW PRIMARY KEYS` / `SHOW IMPORTED KEYS`
(informational in Snowflake); if the role can't read them the tables are still listed, and
foreign keys are guessed by name (`<table>_id`) as for the other databases.

SSH tunnels are honoured for PostgreSQL and MySQL connections only (ignored for SQL Server; a
Snowflake body with `"useSsh": true` is a `400 validation` error on create, update and test).

**SSH host keys (trust on first use).** A connection's responses carry
`sshHostKeyFingerprint`: the SSH server's host key that the connection trusts, as
`"SHA256:<unpadded base64>"` (what `ssh-keygen -lf` prints), or `null` when SSH is off or no
key is trusted yet. The first tunnel that connects records the key the server presented; after
that a server presenting another key is refused, and the request fails with an error naming both
fingerprints (`status` answers `"error"`, `tables` and report results a `502 upstream_error`,
`POST /connections/test` `ok: false`). `DELETE /connections/{id}/ssh-host-key` (requires the
*modify database* permission) clears it, so the next tunnel trusts whatever key the server then
presents; it returns the connection. Changing a connection's SSH server or port, or turning SSH
off, also clears it.

**Confirming the host key during a test.** Over SSH, once the key exchange got that far (also
when the test then fails, e.g. on the SSH password), `POST /connections/test` returns the
host key the SSH server presented as `sshHostKeyFingerprint`, and `sshHostKeyStatus` says how
it relates to the trusted key: `new` (nothing trusted: show it to the user to confirm),
`trusted` (it matches) or `changed` (another key: the tunnel was refused, `ok` is `false` and
`error` names both fingerprints). A test records nothing. The key a test holds the server to is
the `sshHostKeyFingerprint` sent in the body, else (with a `connectionId`, SSH server and port
unchanged) the saved connection's trusted key, else none (any key is accepted).

The connection body (create, update and test) takes an optional `sshHostKeyFingerprint`: a
fingerprint the user confirmed, in the form above (`SHA256:` and 43 base64 characters, else
`400 validation` naming the field). On create and update it becomes the connection's trusted key,
replacing any other (so confirming the new key after a `changed` test and saving is the reset),
and from then on only that key is accepted. Omitted or `null` keeps the trusted key (forgotten as
above when the SSH server changes; trust on first use applies when there is none). Ignored when the
connection doesn't use SSH.

#### Users (per-connection access)

`GET /connections/{id}/users` (requires the *manage access* permission) returns:

```json
[
  { "email": "owner@example.com", "name": "Priya Sharma", "role": "organisationAdmin", "status": "active" },
  { "email": "guest@example.com", "name": null, "role": "reportViewer", "status": "pending" }
]
```

`organisationAdmin` means a member of the owning organisation (implicit full access, not
editable here). Other roles: `admin`, `reportBuilder`, `reportViewer`.
`PUT` with `{ "email", "accessType" }` grants or changes a role; an unknown address gets a
pending invitation and a sign-up email. A *new* grant returns `200 { "emailSent": bool }`
(the grant stands even if the email can't be sent); a role change returns `204`.

#### Preview (unsaved graphs)

`POST /connections/{id}/preview` (requires the *build reports* permission):

```json
{ "nodes": [ { "Id": "a", "Type": "Data Table", "Table": "orders" } ],
  "nodeId": "a", "start": 0, "length": 100, "sqlOnly": false, "schemaVersion": 1 }
```

`nodes` is the Engine node list (PascalCase, as stored in `queryDefinition`), written in
definition version `schemaVersion` (optional, default 1; see *Query definition*). Returns the
results shape below plus `sql` (the generated query, without paging) and `elapsedMs`;
`length` is capped at 1000. With `"sqlOnly": true` only `sql` is computed and nothing runs.
A graph the engine can't compile is a `400`; an unreachable database or a failing query
is a `502 upstream_error`. Node ids are checked first (see *Node ids* below), and a Data
Table node that the previewed node depends on must name a table from
`GET /connections/{id}/tables`: either problem is a `400` before anything runs. An unrelated
orphan Data Table node on a dropped table doesn't matter. In `sql`, filter values are shown as escaped literals; the query that
actually runs binds them as parameters.

Connection body (create/update):

```json
{
  "name": "Sales DB",
  "type": "postgresql",
  "server": "db.example.com",
  "port": 5432,
  "username": "reportuser",
  "databaseName": "sales",
  "password": "s3cret",
  "description": "test connection",
  "useSsh": false,
  "useSshKey": false,
  "sshServer": null, "sshPort": null, "sshUsername": null, "sshKeyId": null,
  "sshHostKeyFingerprint": null
}
```

Responses add `id`, `organisationName`, `ownedByMyOrganisation`, `createdOn`, `permissions` and
`sshHostKeyFingerprint` (the trusted key; in the body it is a fingerprint the user confirmed, see
*SSH host keys* above),
and `account`, `warehouse`, `schema`, `role` (`null` except on Snowflake connections) and
`authMethod` (`password`, or `keypair` for a Snowflake connection that signs in with a key pair).

`type` ∈ `sqlserver` | `postgresql` | `mysql` | `snowflake`. On responses the password is
**never** returned (omitted on update or test: the stored one is kept / used). Secrets are
stored through the configured password manager (`docs/password-manager.md`).

**Snowflake** has no server, port or SSH tunnel; it connects by account identifier:

```json
{
  "name": "Warehouse",
  "type": "snowflake",
  "account": "myorg-myaccount",
  "warehouse": "REPORTING_WH",
  "databaseName": "SALES",
  "schema": "PUBLIC",
  "role": "REPORTER",
  "username": "report_user",
  "password": "s3cret",
  "useSsh": false
}
```

- `account`: the account identifier (`orgname-accountname`, or a legacy locator such as
  `xy12345.us-east-2.aws`), not the host name; letters, digits, `-`, `_` and `.` only.
- `username` and `account` are required, also to test; `name`, `databaseName`, `warehouse`
  and `schema` are required to save; `role` is optional (the user's default role).
- `username`, `databaseName`, `warehouse`, `schema` and `role` may not contain quotes, `;` or
  control characters (at most 255 characters). Unquoted names are folded to upper case by
  Snowflake, as in SQL.
- `server` and `port` are ignored: responses show `<account>.snowflakecomputing.com` and `443`.
- Every invalid field is listed in the error's `details`, e.g.
  `{ "error": { "code": "validation", "details": { "account": ["account is required for Snowflake."] } } }`.
- Report values are bound as numbered parameters (`:1`, `:2`, …), as for the other databases.

**Snowflake authentication** is a password (`"authMethod": "password"`, the default) or a key
pair (`"authMethod": "keypair"`), which Snowflake recommends for service users. OAuth isn't
supported. For a key pair send the private key instead of a password:

```json
{
  "name": "Warehouse",
  "type": "snowflake",
  "account": "myorg-myaccount",
  "warehouse": "REPORTING_WH",
  "databaseName": "SALES",
  "schema": "PUBLIC",
  "username": "svc_reports",
  "authMethod": "keypair",
  "privateKey": "-----BEGIN ENCRYPTED PRIVATE KEY-----\nMIIFNjBgBgkqhkiG9w0BBQ0w...\n-----END ENCRYPTED PRIVATE KEY-----\n",
  "privateKeyPassphrase": "key passphrase",
  "useSsh": false
}
```

- `privateKey` is the text of the RSA private key file whose public key is set on the Snowflake
  user (`ALTER USER … SET RSA_PUBLIC_KEY`): PEM, PKCS#8 (`.p8`, as Snowflake's key pair guide
  generates), encrypted PKCS#8 or PKCS#1, at most 16 KiB. Text around the PEM block and CRLF line
  endings are fine. `privateKeyPassphrase` is required for an encrypted key and must open it; it
  is ignored for an unencrypted one. Legacy OpenSSL-encrypted PKCS#1 keys (`Proc-Type` headers)
  are refused: convert them with `openssl pkcs8 -topk8 -v2 aes256`.
- A bad key is a `400 validation` error naming `privateKey` or `privateKeyPassphrase` in
  `details`, checked before any connection is tried (on create, update and test).
- Like the password, the key and passphrase are write-only and stored through the password
  manager. On update and test, omit `privateKey` to keep / use the stored key; a new key replaces
  the stored key **and** passphrase. `authMethod` omitted keeps the saved connection's method.
- Switching to a key pair needs a `privateKey` (and drops the stored password); switching back
  to `password` needs a `password` (and drops the stored key). Other database types accept only
  `"authMethod": "password"`.

### Queries

Queries belong to a connection.

| Method | Path                          | Description                    |
| ------ | ----------------------------- | ------------------------------ |
| GET    | `/connections/{id}/queries`  | List queries on a connection   |
| POST   | `/queries`                    | Create                         |
| GET    | `/queries/{id}`               | Detail                         |
| PUT    | `/queries/{id}`               | Update                         |
| DELETE | `/queries/{id}`               | Delete                         |
| GET    | `/queries/{id}/results`       | Run the query (paginated)      |
| GET    | `/queries/{id}/export`        | Export to `.xlsx` (binary)     |

`GET /queries/{id}/results?start=0&length=100` →

```json
{
  "status": "ok",
  "columns": ["id", "name"],
  "columnTypes": ["int4", "text"],
  "rows": [[1, "row one"], [2, "row two"]],
  "rowCount": 2
}
```

`length` defaults to 100 and is capped at 5,000 rows per request; page with `start`.
`length=0` returns just the columns, their types and `rowCount`.
On a query failure: `502` with `error.code = "upstream_error"` and `message` carrying
the database error text. A saved definition that can't be read (or has no
`Nodes` / `SelectedNodeId`) is a `422 invalid_definition` on `results` and `export`, as is one
the engine refuses (unsafe or clashing node ids, a selected node that doesn't exist, or a selected node
depending on a Data Table whose table isn't in the database; an orphan node on a dropped table runs normally).

#### Query definition

`queryDefinition` is JSON text: a wrapper object around the Engine node list.

```json
{
  "SchemaVersion": 1,
  "Builder": "wizard",
  "Wizard": { "table": "orders" },
  "Nodes": [ { "Id": "a", "Type": "Data Table", "Table": "orders", "Left": 60, "Top": 60 } ],
  "SelectedNodeId": "a"
}
```

- `SchemaVersion` is the definition format version (`QuerySchema.CurrentVersion` in
  `Engine/QuerySchema.cs`, currently `1`). A definition without it is version 1. That covers
  every report saved before versioning, including the legacy jQuery UI's reports. A bare node
  list (`[...]`) counts as the `Nodes` of a version 1 definition.
- `Nodes` and `SelectedNodeId` are what the Engine runs. Any other top-level keys are kept as
  they are and ignored by the Engine: the SPA writes `Builder` (`"visual"` or `"wizard"`) and,
  for wizard reports, `Wizard` (its step state). Canvas positions use the legacy `Name`/`Top`/`Left`
  node keys.
- **Upgrade on read.** When it reads a definition, the Engine runs ordered `vN -> vN+1` upgrade
  steps from that definition's version up to the current one, before it builds the graph. This
  happens for results, export, scheduled emails and preview. `GET /queries/{id}` and the query list
  serve the upgraded definition, so clients only ever see the current version. Text that can't be
  read is served unchanged.
- **Saves write the current version.** `POST /queries` and `PUT /queries/{id}` upgrade the posted
  definition (version 1 if it has none) and store it with the current `SchemaVersion` first.
  Stored reports are never rewritten in bulk: each is upgraded the next time it's saved.
- A `SchemaVersion` that isn't a whole number from 1 to the current version is refused with
  `400 validation` on save. A higher number means a newer QueryTree saved it, and this one can't
  read it. A stored definition with such a version is a `422 invalid_definition` on `results` and `export`.
- Preview takes an optional `schemaVersion` alongside `nodes` (default 1). The SPA sends its
  `SCHEMA_VERSION` (`src/lib/graph.ts`), which must equal `QuerySchema.CurrentVersion`. A unit test
  checks that.

#### Node ids

The Engine writes node ids into **unquoted** SQL aliases (`node_<id>`, `table_<id>`), so
`queryDefinition` (on create/update) and preview `nodes` must give every node a string `Id`
of 1–40 letters, digits, `-` or `_`, unique ignoring case and `-` vs `_` (and not ending in
`_with_row_num`). Anything else is a `400 validation`; the SPA's 6-character base58 ids and
legacy GUIDs qualify. `queryDefinition`, when sent, must be a JSON object.

### Schedule

A query has at most one schedule (a Hangfire recurring job).

| Method | Path                     | Description                  |
| ------ | ------------------------ | ---------------------------- |
| GET    | `/queries/{id}/schedule` | Current schedule (or 404)    |
| PUT    | `/queries/{id}/schedule` | Create or replace            |

Schedule body:

```json
{
  "frequency": "weekly",
  "time": "08:30",
  "dayOfWeek": "monday",
  "dayOfMonth": null,
  "recipients": "reports@example.com, finance@example.com"
}
```

`frequency` ∈ `daily` | `weekly` | `monthly` | `none` (`none` removes the schedule).
`time` is `HH:mm` (24h, **UTC**). `dayOfWeek` (lowercase English day) is required for weekly,
`dayOfMonth` (1–31) for monthly. `recipients` is a comma-separated list.

`GET` also returns the Hangfire job's `nextRun` and `lastRun` (UTC timestamps) and `lastRunStatus`
(e.g. `"Succeeded"`, `"Failed"`) when known.

`POST /queries/{id}/schedule/test` emails the report once, immediately, to the
**signed-in user only** (a preview of what recipients get). Returns `500` if mail isn't configured.
A report that fails to run sends nothing and answers like `results`: `502 upstream_error` when the
database rejects the query or can't be reached, `422 invalid_definition` when the saved definition
can't be run. A scheduled run of such a report sends nothing either: the job fails (its
`lastRunStatus` shows it once Hangfire stops retrying; an unrunnable definition isn't retried).

### Organisation & team

| Method | Path                                  | Description                     |
| ------ | ------------------------------------- | ------------------------------- |
| GET    | `/organisation`                       | Org detail                      |
| PUT    | `/organisation`                       | Rename: `{ "name" }`            |
| GET    | `/organisation/members`               | List members                    |
| POST   | `/organisation/invites`               | Invite a user by email          |
| PUT    | `/organisation/members/{email}`       | Change a member's permissions   |
| DELETE | `/organisation/members/{email}`       | Remove a member (by email, any case): a member moves to an organisation of their own; their roles and pending invitations on this organisation's databases go. 404 for someone with no link to the organisation |
| GET    | `/invitations`                        | Invites this user has received  |
| POST   | `/invitations/organisations/{id}/accept` | Join that organisation (if you're its only member, your current organisation's databases move with you) |
| POST   | `/invitations/organisations/{id}/decline` | Decline |
| POST   | `/invitations/databases/{databaseId}/accept` | Take up a pending database invitation |
| POST   | `/invitations/databases/{databaseId}/decline` | Decline it |

Members (`GET /organisation/members`) carry `status` (`active` | `pending`) and `name`;
access types are `admin` | `reportBuilder` | `reportViewer` on both input and output.
`POST /organisation/invites` returns `201 { "emailSent": bool }`: the invitation is
saved even if the email can't be sent.

`PUT /organisation/members/{email}` takes the invite body (`isOrganisationAdmin`,
`databasePermissions: [{ databaseId, accessType }]`, `accessType` may also be `none`).
It only affects **this organisation's databases**: the person must already be a member,
have access to one of its databases, or hold a pending invitation to it (otherwise `404`);
a `databaseId` from another organisation is a `400` and nothing is changed; their access
to other organisations' databases is never touched. With `isOrganisationAdmin: false` the
listed permissions replace the person's rows on this organisation's databases.

Connections (list and detail) carry `ownedByMyOrganisation`: `false` for databases shared
with you from another organisation.

## Example (curl)

```bash
BASE=http://localhost:54182

# 1) sign in (keep the XSRF cookie from the anonymous token request)
LOGIN_TOKEN=$(curl -s -c cookies.txt $BASE/api/v1/antiforgery | jq -r .token)
curl -s -b cookies.txt -c cookies.txt -X POST $BASE/api/v1/auth/login \
  -H "X-XSRF-TOKEN: $LOGIN_TOKEN" -H "Content-Type: application/json" \
  -d '{"email":"admin@example.com","password":"...","rememberMe":false}'

# 2) get a token bound to the session (tokens embed the signed-in identity)
AF=$(curl -s -b cookies.txt -c cookies.txt $BASE/api/v1/antiforgery | jq -r .token)

# 3) create a connection
curl -s -b cookies.txt -X POST $BASE/api/v1/connections \
  -H "X-XSRF-TOKEN: $AF" -H "Content-Type: application/json" \
  -d '{"name":"Sales","type":"postgresql","server":"db","port":5432,
       "username":"u","databaseName":"sales","password":"p","useSsh":false}'
```

## Testing

The API is covered by the `ApiTests` project (integration tests against a real
`WebApplicationFactory` with a temporary SQLite database, signing in through
`POST /api/v1/auth/login`). Run:

```
dotnet test ApiTests
```
