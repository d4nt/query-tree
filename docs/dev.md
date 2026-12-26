# Development Guide

How to build, run, and test QueryTree locally.

## Prerequisites

- **.NET SDK 10 (LTS)** — the solution targets `net10.0`. (Phase 1 decision; see `factory/decisions/dotnet-10-lts.md`.)
- **Node.js 22.18+ / 24** — for the React frontend in `Web/Client` (Vite + TypeScript).
- Docker (optional) for the full dev environment with databases and a mail server.

## How the pieces fit

| Path | What it is | Served at |
|---|---|---|
| `Web/Client/` | React SPA (Vite, TypeScript, TanStack Query, React Router, React Flow, Apache ECharts) | `/` and every client route (`/databases/…`, `/reports/…`, `/team`, …) |
| `Web/Controllers/Api/` | JSON API the SPA uses (`docs/api.md`) | `/api/v1/…` |

In production the SPA's build output lives in `Web/wwwroot/` (`index.html` + hashed
`assets/`) and ASP.NET Core serves it, falling back to `index.html` for client routes.
There are no server-rendered pages: the old jQuery/Razor UI (and its `/legacy/…` and
`/Account/…` pages) has been removed. Signed-out visitors land on the SPA's `/login`.

## Quick start (from source)

Two terminals:

```sh
# 1) backend — http://localhost:54182
dotnet run --project ./Web

# 2) frontend — http://localhost:5173 (hot reload; proxies /api to :54182)
cd Web/Client
npm install
npm run dev
```

Open http://localhost:5173 and create an account. Point the dev server at another
backend with `QUERYTREE_BACKEND=http://host:port npm run dev`.

To serve the SPA from the backend instead (production layout):

```sh
cd Web/Client && npm run build:deploy   # vite build + copy dist/ into Web/wwwroot/
dotnet run --project ./Web               # now http://localhost:54182 serves the SPA
```

The visual node builder is behind `Customization:AllowAdvancedQuery` (default `true`);
see *Local settings overrides* below to switch it off.

## Tests

```sh
# Engine unit tests (no database needed)
dotnet test ./Tests/Tests.csproj

# API integration tests (WebApplicationFactory + temp SQLite, self-contained)
dotnet test ./ApiTests/ApiTests.csproj

# Frontend: type-check + unit tests for the Engine-contract model (src/lib/graph.ts)
cd Web/Client
npm run typecheck
npm test

# End-to-end (Playwright): register → connect DB → wizard + builder reports → schedule
docker compose up -d postgres        # seeded sample schema, see below
npm run e2e:install                  # once: downloads Chromium
npm run e2e                          # starts its own backend (temp DB) + Vite on 54190/5190

# Real databases (SQL Server, PostgreSQL, MySQL from docker-compose.yml), see below
docker/live-db-tests.sh
docker/live-db-tests.sh snowflake    # a real Snowflake account, see below
```

Coverage: add `--collect:"XPlat Code Coverage"` to the `dotnet test` commands
(→ `*/TestResults/**/coverage.cobertura.xml`).

## Full dev environment (Docker Compose)

`docker-compose.yml` brings up QueryTree plus test databases and a mail server:

```sh
docker compose up -d --build
```

| Service      | Address            | Credentials (default)     |
|--------------|--------------------|---------------------------|
| QueryTree    | http://localhost:54182 | —                   |
| MailHog UI   | http://localhost:8025  | — (SMTP: `localhost:1025`) |
| SQL Server   | localhost:1433   | `sa` / `QueryTree!dev`    |
| PostgreSQL   | localhost:5432   | `querytree` / `querytree` (database `querytree`) |
| MySQL        | localhost:3306   | `querytree` / `querytree` (database `querytree`) |
| QueryTree in a sub-folder behind nginx (`--profile proxy`) | http://localhost:8088/reports/ | — (own accounts) |

Each database gets the same small **sample sales schema** (`customers`, `products`,
`orders`, `order_items` with foreign keys and deterministic data) from `docker/seed/`.
It's what the E2E tests build reports on and a quick way to try the builders.
`docker/seed/snowflake/` has it for a [Snowflake account](#snowflake-real-account).

- PostgreSQL (`docker/seed/postgres/`) and MySQL (`docker/seed/mysql/`) load it on first
  start, only when their data volume is created — `docker compose down -v` to re-seed.
  `docker/live-db-tests.sh` also applies it when the tables are missing (a volume made
  before the seed existed).
- SQL Server has no init-script hook: run the seed once the server is up (it creates the
  `querytree` database; safe to re-run). `docker/live-db-tests.sh` does this for you.

  ```sh
  docker compose exec mssql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa \
    -P 'QueryTree!dev' -b -i /seed/01-sample-sales.sql
  ```

### Real-database tests

`ApiTests/RealDatabaseMatrixApiTests.cs` runs through the real `/api/v1` API against each
of the three databases: the connection test (right and wrong password) and status, table
introspection with primary and foreign keys (including a table in a second schema on
SQL Server and PostgreSQL), join + filter + summarise reports (saved and previewed) and every
node type (`RealDatabaseMatrixApiTests.Nodes.cs`),
whose rows are checked against values computed from the seed. PostgreSQL and MySQL are
also reached through the [SSH bastion](#ssh-bastion-testing-ssh-tunnels), once with a
password and once with a key file uploaded through `/api/v1/ssh-keys` (the same tests, plus
a wrong SSH password / an SSH user the key isn't authorised for, and the host key trusted on
first use, then refused once the connection trusts a different one). They are **skipped**
unless `QUERYTREE_LIVE_DB_TESTS` is set, so a plain `dotnet test` needs no database.

```sh
docker/live-db-tests.sh                  # start + seed the databases and the bastion, run everything
docker/live-db-tests.sh direct           # the three databases, no SSH
docker/live-db-tests.sh mysql,postgresql-ssh # only some (see targets below)
docker/live-db-tests.sh all --down       # remove the containers afterwards

# or by hand, with the databases (and bastion + key, for SSH targets) already up and seeded
QUERYTREE_LIVE_DB_TESTS=1 dotnet test ./ApiTests/ApiTests.csproj --filter Category=LiveDatabase
```

In CI, run **Actions > Real-database matrix > Run workflow** (`.github/workflows/live-db-matrix.yml`, manual
only so pushes stay fast). It runs the same script (the `targets` input takes the same list, default `all`: the
plain and SSH matrices), uploads the container logs as an artifact when it fails and always removes the containers.

Targets (a comma list, for the script or `QUERYTREE_LIVE_DB_TESTS`): `all` (or `1`),
`direct`, `ssh`, a database (`sqlserver`, `postgresql`, `mysql`: direct connection),
`postgresql-ssh` / `mysql-ssh` (both SSH auths), or a single `<database>-ssh-password` /
`<database>-ssh-key`, or [`snowflake`](#snowflake-real-account) (also in `all`, but only when its
account is configured). The script starts the bastion and runs `gen-keys.sh` when SSH targets
are selected.

`ApiTests/LegacySqlServerUpgradeApiTests.cs` (target `sqlserver-legacy`, also run by `all`
and `sqlserver`) checks [upgrading a legacy install](upgrading.md#sql-server-data-store) on the
SQL Server data store: each test creates a database on the same SQL Server (once with the
server's default collation, once with `Latin1_General_CS_AS`), loads
`ApiTests/Fixtures/legacy-sqlserver.sql` (the legacy schema and Hangfire 1.7 tables with the
rows of `legacy-sqlite.sql`), starts the app on it with `Customization:DataStore=MSSqlServer`
and drops the database afterwards. It needs only the `mssql` service, not the seed:

```sh
docker compose up -d mssql
QUERYTREE_LIVE_DB_TESTS=sqlserver-legacy dotnet test ./ApiTests/ApiTests.csproj --filter Category=LiveDatabase
```

`ApiTests/SqlServerDataStoreApiTests.cs` (target `sqlserver-datastore`, also run by `all` and
`sqlserver`) checks a **new install** on the SQL Server data store: each test creates an empty
database (default and case-sensitive collation again), starts the app on it, checks the schema's
column types, then registers, connects the seeded `querytree` sample database, saves and runs a
report, schedules it and starts the app again on the same database. It needs the `mssql`
service and its seed (`docker/live-db-tests.sh sqlserver-datastore` does both).

`QUERYTREE_LIVE_DB_HOST` (default `localhost`) and `QUERYTREE_LIVE_MSSQL_PORT` /
`QUERYTREE_LIVE_POSTGRES_PORT` / `QUERYTREE_LIVE_MYSQL_PORT` point the tests at other
servers with the same credentials and seed; `QUERYTREE_LIVE_SSH_HOST` / `QUERYTREE_LIVE_SSH_PORT`
(default `localhost:2222`) and `QUERYTREE_LIVE_SSH_KEY` (default
`docker/ssh-bastion/keys/bastion_test_key`) do the same for the bastion. Over SSH the
database host is the compose service name (`postgres:5432`, `mysql:3306`), as the bastion
sees it. CI does not run them (yet).

#### Snowflake (real account)

There is no Snowflake container, so the `snowflake` target runs on a real account (a
[trial](https://signup.snowflake.com/) will do). It is **skipped**, with the missing variables in
the skip message, unless both the target is selected and the account is configured.

1. **Seed** the account once, with a role that may create databases: run
   `docker/seed/snowflake/01-sample-sales.sql` in a Snowsight SQL file, or with the Snowflake CLI
   (`snow sql -f docker/seed/snowflake/01-sample-sales.sql`). It creates the database `QUERYTREE`: the sample
   tables in `PUBLIC`, and two views in `SALES_EXTRA` (timestamps, dates around today) that only
   these tests use. It is safe to run again.
2. **Create a read-only user**, as ACCOUNTADMIN, with a [key pair](snowflake.md#key-pair-sign-in):

   ```sql
   CREATE ROLE IF NOT EXISTS QUERYTREE_REPORTER;
   GRANT USAGE ON WAREHOUSE COMPUTE_WH TO ROLE QUERYTREE_REPORTER;
   GRANT USAGE ON DATABASE QUERYTREE TO ROLE QUERYTREE_REPORTER;
   GRANT USAGE ON ALL SCHEMAS IN DATABASE QUERYTREE TO ROLE QUERYTREE_REPORTER;
   GRANT SELECT ON ALL TABLES IN DATABASE QUERYTREE TO ROLE QUERYTREE_REPORTER;
   GRANT SELECT ON ALL VIEWS IN DATABASE QUERYTREE TO ROLE QUERYTREE_REPORTER;
   CREATE USER IF NOT EXISTS QUERYTREE_TEST TYPE = SERVICE
     DEFAULT_ROLE = QUERYTREE_REPORTER DEFAULT_WAREHOUSE = COMPUTE_WH RSA_PUBLIC_KEY = 'MIIBIjANBgkqh...';
   GRANT ROLE QUERYTREE_REPORTER TO USER QUERYTREE_TEST;
   ```

3. **Set the variables** and run the tests:

   ```sh
   export QUERYTREE_SNOWFLAKE_ACCOUNT=myorg-myaccount
   export QUERYTREE_SNOWFLAKE_USER=QUERYTREE_TEST
   export QUERYTREE_SNOWFLAKE_WAREHOUSE=COMPUTE_WH
   export QUERYTREE_SNOWFLAKE_DATABASE=QUERYTREE
   export QUERYTREE_SNOWFLAKE_PRIVATE_KEY=$HOME/rsa_key.p8
   export QUERYTREE_SNOWFLAKE_PRIVATE_KEY_PASSPHRASE='...'
   docker/live-db-tests.sh snowflake     # starts no containers
   ```

| Variable (`QUERYTREE_SNOWFLAKE_…`) | |
|---|---|
| `ACCOUNT`, `USER`, `WAREHOUSE`, `DATABASE` | required |
| `PASSWORD` | the user's password; this or `PRIVATE_KEY` is required |
| `PRIVATE_KEY` | the private key file's path, or its PEM text |
| `PRIVATE_KEY_PASSPHRASE` | the key's passphrase, if it has one |
| `SCHEMA` | default `PUBLIC` |
| `ROLE` | default: the user's default role |

With both a password and a key, the matrix signs in with the password and the key pair tests run
too. With only a key, everything uses the key and the "right password" check is not made; with only
a password, the key pair tests are skipped. The key pair tests send the one key both unencrypted and
encrypted, so either form will do. To check password sign-in, use a user that may sign in with
just a password (Snowflake requires MFA of most people's users). Each run makes one
sign-in with a wrong password, which counts towards Snowflake's temporary lock after repeated failures.

Beyond the matrix's own tests, `RealDatabaseMatrixApiTests.Snowflake.cs` checks key pair sign-in, the
declared column order, tables in a second schema, every relative date filter, timestamps with and
without a time zone (Summarize by year and month, Extract) and case-sensitive filters. The tests
expect the account's default date and timestamp output formats.

In CI, add the variables as repository secrets of the same names (`PRIVATE_KEY` as PEM text): the
*Real-database matrix* workflow passes them on.

Check MailHog for invitation, password-reset and scheduled-report emails
(the report page's "Send test email to me" sends one immediately).

### SSH bastion (testing SSH tunnels)

The bastion is opt-in (compose profile `ssh`): a plain `docker compose up` doesn't start it.
`docker compose up -d ssh-bastion` starts a throwaway sshd on `localhost:2222` (this machine
only) that forwards to the `postgres`, `mysql` and `mssql` services on the compose network, and
nowhere else: it only forwards ports (use `ssh -N`), with no shell, command or sftp access.
**Test fixture only: it has a well-known password and a throwaway key. Never use
it, or the keys, in production.**

- Password user: `tunnelpw` / `tunnelpw`.
- Key user: `tunnelkey`. Run `docker/ssh-bastion/gen-keys.sh` first; it creates
  `docker/ssh-bastion/keys/bastion_test_key` (private, git-ignored) and the `.pub` the container
  installs. If the service is already running, `docker compose restart ssh-bastion` afterwards.
- The host key changes when the image is rebuilt; if `ssh` then refuses to connect, run
  `ssh-keygen -R '[localhost]:2222'`. QueryTree connections to it then refuse it the same way:
  use **Reset trusted key** on the database's Details tab (each test run creates fresh
  connections, so the live tests aren't affected).

Check the tunnel (database host/port are the compose service names, as seen from the bastion):

```sh
ssh -p 2222 -i docker/ssh-bastion/keys/bastion_test_key -N -L 15432:postgres:5432 tunnelkey@localhost &
psql -h localhost -p 15432 -U querytree querytree -c 'select 1'   # password: querytree
# password user (prompts for tunnelpw; run it in a second terminal)
ssh -p 2222 -N -L 13306:mysql:3306 tunnelpw@localhost
```

Stop and remove it with `docker compose rm -sf ssh-bastion`; to include it when tearing
everything down, use `docker compose --profile ssh down`.

## Local settings overrides

Put local overrides in `Web/usersettings.json` (git-ignored). It's read after
`appsettings*.json`, so it only needs the settings you change; environment
variables (`__` between levels) and command-line arguments still win over it.
Useful development tweaks (MailHog from `docker compose`):

```json
{
  "Email": {
    "SmtpHost": "localhost", "SmtpPort": 1025, "SenderAddress": "querytree@localhost",
    "UseSSL": false, "UseAuthentication": false
  }
}
```

The Hangfire server that sends scheduled reports runs by default; set
`"RunHangfire": "false"` to keep a dev instance from processing jobs (for
example when it shares a database with another instance). There is no
`/hangfire` dashboard: a schedule's next run, last run and last result are on
the report's page (`GET /api/v1/queries/{id}/schedule`).

## Database migrations (app data store)

QueryTree's own database is SQLite or SQL Server (`Customization:DataStore`, see
[customizing](customizing.md)), and EF Core migrations made for one provider don't run on the
other, so there are two sets (EF Core's "multiple context types" approach):

| Data store | Context | Migrations |
|---|---|---|
| SQLite (default) | `ApplicationDbContext` | `Web/Migrations` |
| SQL Server | `SqlServerApplicationDbContext` (same model, registered as `ApplicationDbContext`) | `Web/Migrations/SqlServer` |

A model change needs a migration in **both**, with the same name, generated with the EF tools
(`dotnet tool install --global dotnet-ef`), from `Web/`:

```sh
dotnet ef migrations add <Name> --context ApplicationDbContext
dotnet ef migrations add <Name> --context SqlServerApplicationDbContext \
  --output-dir Migrations/SqlServer --namespace QueryTree.Migrations.SqlServer
```

Then give the SQL Server one the SQLite one's id (rename its two files and the `[Migration("...")]`
attribute to the same timestamp): both sets keep the same ids, because a SQL Server database
upgraded from the legacy QueryTree before the sets were split recorded the SQLite ids
(`Web/Models/LegacySchemaUpgrade.cs`). If `--namespace` puts the model snapshot under
`Web/QueryTree/Migrations/SqlServer/`, move it into `Web/Migrations/SqlServer/`. The tools
build each context from `Web/Models/DesignTimeDbContextFactories.cs` (no connection is opened
to add a migration); always pass `--context`.
`ApiTests/DataStoreMigrationsTests.cs` fails when either set is missing a migration
(`HasPendingModelChanges`), when the ids differ, or when the SQL Server script names a SQLite
type; `docker/live-db-tests.sh sqlserver-datastore` runs them on a real, empty SQL Server.

## CI

GitHub Actions (`.github/workflows/ci.yml`):

- `build` — restore + build `Web/QueryTree.csproj`
- `test` — Engine + API test suites with coverage artifact
- `dependency-scan` — `dotnet list package --vulnerable --include-transitive --format json` (checked by `.github/scripts/check-nuget-vulns.sh`) and `npm audit`; fails on High/Critical advisories. Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm, Actions and Docker
- `client` — SPA type-check, unit tests, production build
- `e2e` — Playwright critical flows against a seeded PostgreSQL service
- `docker` — image build on pushes to the default branch (the Dockerfile builds the SPA in a Node stage)

Tag releases: see *Releasing* below.

## Dependency licences

QueryTree is LGPL-3.0-or-later. [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) lists every
third-party package it ships, with copyright lines and licence texts. `dotnet publish` puts it,
`LICENSE` and `COPYING` in the root of the output (so also in the release zip and the Docker image)
and copies the licence and notice files that the shipped NuGet packages carry to
`licenses/<package>/` (`PublishPackageLicences` in `Web/QueryTree.csproj`).

When you add, remove or upgrade a package, check the whole resolved graph, not only the direct references:

- **NuGet:** publish the app; every `package` in `dist/QueryTree.deps.json` with a `runtime`, `native`,
  `runtimeTargets` or `resources` entry is shipped. Read `<license>` in its nuspec
  (`https://api.nuget.org/v3-flatcontainer/<id>/<version>/<id>.nuspec`). If that names a file or a URL,
  read the file: the package may not be open source.
- **npm:** every entry in `Web/Client/package-lock.json` without `dev` or `devOptional`; its `license` is there too.

Then update the tables, and the notices and licence texts if a new licence or `NOTICE` file comes in
(packages without a licence file have it in their repository).

GPL-only, AGPL, SSPL and proprietary licences are not acceptable. There are two reasoned exceptions:

- **Microsoft.Data.SqlClient.SNI.runtime** (Microsoft Software License Terms, proprietary) comes with
  `Microsoft.Data.SqlClient`, Microsoft's SQL Server driver, which uses it by default on
  Windows. Its terms allow the unmodified DLLs to be distributed as part of an application. They are
  separate files, called only by Microsoft's driver, and QueryTree's LGPL doesn't apply to them. Ship
  them unmodified, together with their licence.
- **MySql.Data** (GPL-2.0-only with the Universal FOSS Exception) may be used and distributed with
  software under any OSI-approved or FSF-free licence with complete source, as long as only
  interfaces are copied between the two. So call its public API only, and never copy its code into QueryTree.

Whether the MySql.Data exception still holds in a build that also contains the SNI DLLs, which aren't
FOSS, is open: `factory/tasks/confirm-mysql-data-licence.md`.

## Releasing

`.github/workflows/release.yml` runs when a `v*` tag is pushed (`git tag v1.2.3 && git push origin v1.2.3`; a
suffix such as `v1.2.3-rc.1` makes a pre-release). It:

1. runs all of CI (`ci.yml` is reusable): build, factory lint, both .NET suites, dependency scan, SPA, e2e;
2. publishes the app (`dotnet publish` with the SPA built in) as `QueryTree-<version>.zip`;
3. builds and pushes the multi-arch (amd64, arm64) image `thompdaniel/query-tree:<version>`, and `:latest` for stable tags only;
4. creates the GitHub release with generated notes, a link to `docs/upgrading.md` and the zip attached.

One-off setup: repository secrets `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN` (a Docker Hub access token that can push to `thompdaniel/query-tree`).

Dry run: Actions > Release > *Run workflow* (a manual run never publishes, even with a tag selected; it takes the version from the tag) runs the same tests and builds the zip and the image but pushes
nothing and creates no release. To rehearse the real thing, push a pre-release tag such as `v0.0.1-rc.1`, check the
image and release, then delete the tag, the release and the image tag.

## Roadmap

See `factory/README.md` for the remaining work and decisions, and `AGENTS.md` for an
overview of the codebase.
