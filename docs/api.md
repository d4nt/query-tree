# QueryTree API

A versioned JSON API (`/api/v1`) covering the same domain the web app exposes:
connections, queries, schedules, organisations and invitations. It is designed to
power a modern SPA frontend, but any HTTP client can use it.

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

  `details` is only present for validation errors.

### Error codes

| code             | status | meaning                                                        |
| ---------------- | ------ | -------------------------------------------------------------- |
| `unauthorized`   | 401    | Not signed in                                                  |
| `validation`     | 400    | Malformed body or invalid values (see `details`)               |
| `not_found`      | 404    | Resource doesn't exist **or** caller has no access to it       |
| `upstream_error` | 502    | The query failed against the target database                   |
| `internal`       | 500    | Unexpected server error (details logged server-side only)      |

The 404-for-no-access behaviour matches the existing web app: it deliberately does
not reveal whether a resource exists.

## Authentication

The API uses the same ASP.NET Identity cookie as the web app.

1. Sign in (as the web app does): `POST /Account/Login` with
   `Email` + `Password` and the anti-forgery form token.
2. The `.AspNetCore.Identity.Cookie` session cookie authenticates subsequent
   `/api/v1` requests — no `Authorization` header needed for a same-origin client.

### Anti-forgery on mutations

All mutating endpoints (POST/PUT/DELETE) are anti-forgery protected.

1. `GET /api/v1/antiforgery` → returns `{ "token": "..." }` **and** sets an
   `HttpOnly` `XSRF-TOKEN` cookie.
2. Send the token in the **`X-XSRF-TOKEN`** header on every mutating request.

Tokens are bound to the signed-in identity, so fetch a fresh one **after** signing
in if you are about to mutate.

> There is no CORS configuration — the API is intended for a same-origin SPA. If a
> truly cross-origin client is needed, add a CORS policy in Phase 3.

## Endpoints

### Session

| Method | Path               | Description                        |
| ------ | ------------------ | ---------------------------------- |
| GET    | `/session`         | Current user, org, permissions     |
| GET    | `/antiforgery`     | Returns a token + sets the cookie  |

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
| GET    | `/connections/{id}/tables` | List tables in the database               |

`POST /connections/test` takes a connection body (as above, without `name`) and
returns `{ "ok": true | false, "error": null | "..." }`.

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
  "sshServer": null, "sshPort": null, "sshUsername": null, "sshKeyId": null
}
```

`type` ∈ `sqlserver` | `postgresql` | `mysql` | `ssh`. On responses the password is
**never** returned; a `passwordConfigured` boolean indicates whether one is set.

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
| GET    | `/queries/{id}/columns`       | Column metadata                |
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

On a query failure: `502` with `error.code = "upstream_error"` and `message` carrying
the database error text.

### Schedule

A query has at most one schedule (a Hangfire recurring job).

| Method | Path                     | Description                  |
| ------ | ------------------------ | ---------------------------- |
| GET    | `/queries/{id}/schedule` | Current schedule (or 404)    |
| PUT    | `/queries/{id}/schedule` | Create or replace            |

Schedule body:

```json
{
  "frequency": "daily",
  "time": "08:30",
  "recipients": ["reports@example.com"]
}
```

`frequency` ∈ `daily` | `weekly` | `monthly`. `time` is `HH:mm` (24h).

### Organisation & team

| Method | Path                                  | Description                     |
| ------ | ------------------------------------- | ------------------------------- |
| GET    | `/organisation`                       | Org detail                      |
| GET    | `/organisation/members`               | List members                    |
| POST   | `/organisation/invites`               | Invite a user by email          |
| PUT    | `/organisation/members/{email}`       | Change a member's permissions   |
| DELETE | `/organisation/members/{email}`       | Remove a member (by email)      |
| GET    | `/invitations`                        | Invites this user has received  |

## Example (curl)

```bash
BASE=http://localhost:54182

# 1) sign in (token from the login form)
LOGIN_TOKEN=$(curl -s $BASE/api/v1/antiforgery | jq -r .token)
curl -s -c cookies.txt -X POST $BASE/Account/Login \
  -H "X-XSRF-TOKEN: $LOGIN_TOKEN" \
  --data-urlencode "Email=admin@example.com" \
  --data-urlencode "Password=..."

# 2) get a token bound to the session
AF=$(curl -s -b cookies.txt $BASE/api/v1/antiforgery | jq -r .token)

# 3) create a connection
curl -s -b cookies.txt -X POST $BASE/api/v1/connections \
  -H "X-XSRF-TOKEN: $AF" -H "Content-Type: application/json" \
  -d '{"name":"Sales","type":"postgresql","server":"db","port":5432,
       "username":"u","databaseName":"sales","password":"p","useSsh":false}'
```

## Testing

The API is covered by the `ApiTests` project (integration tests against a real
`WebApplicationFactory` with a temporary SQLite database). Run:

```
dotnet test ApiTests
```
