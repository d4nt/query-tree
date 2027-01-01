# AGENTS.md

## Overview

QueryTree is an open-source (LGPLv3) ad-hoc reporting web application built by D4 Software. It lets users query Microsoft SQL Server, PostgreSQL, or MySQL databases, build reports via a visual node-based query builder or a guided wizard, and schedule those reports for email distribution — all without writing code. The UI is a React SPA (`Web/Client`) on top of a versioned JSON API (`/api/v1`).

## Repository Structure

```
QueryTree.sln          # Visual Studio solution (4 C# projects)
Engine/                # Pure query-execution engine (no web dependencies)
  Query.cs             # Builds a node graph from JSON and executes it
  NodeBase.cs          # Base class for all query nodes
  DataSourceNode.cs    # Base for data-producing nodes
  DataProcessorNode.cs # Base for nodes that transform input (Join/Filter/...)
  DatabaseTableNode.cs # Table source node
  JoinNode.cs, FilterNode.cs, SelectNode.cs, SortNode.cs,
  SummarizeNode.cs, ExtractNode.cs, AppendNode.cs,
  GraphNode.cs         # charts of the input's own columns; BoxPlotNode.cs calculates its quartiles in SQL
  EngineJson.cs        # System.Text.Json helpers (enum-as-number-string format)
  SqlDialect.cs        # per-dialect identifier quoting, display literals, bind-parameter collection
                       #   (@qtpN placeholders; Snowflake :N)
  QueryDefinitionValidator.cs # node id rules (identifier-safe, unique ignoring case)
  QuerySchema.cs       # saved-definition SchemaVersion + ordered upgrade-on-read steps
  Interfaces/          # ITableInfo, IColumnInfo, ICollapsibleQueryNode, IRequireConfiguration
Tests/                 # xUnit unit tests for the Engine (no DB needed)
  *Tests.cs, MockTableInfo.cs  # SnowflakeSqlTests: every node type on the Snowflake dialect
ApiTests/              # xUnit integration tests for the JSON API
                       # (WebApplicationFactory + real login + temp SQLite)
  QueryTreeFactory.cs  # Test factory: temp DB, real /api/v1/auth/login, token helpers
  *ApiTests.cs         # session, connections, queries, schedules, org, conventions,
                       #   SQL injection (SqlInjectionApiTests: SQLite stands in for the user DB),
                       #   host config defaults (HostConfigurationApiTests), data protection keys
                       #   shared between two instances (DataProtectionApiTests),
                       #   anti-forgery on every mutating route (AntiforgeryApiTests) and the
                       #   endpoint x persona authorisation matrix (AuthorisationMatrixApiTests;
                       #   personas + route discovery in SecurityHarness.cs), no stored secret in any
                       #   response or log (SecretsApiTests), auth rate limits (RateLimitApiTests), what log out and
                       #   "sign out everywhere" end (SignOutApiTests),
                       #   live MSSQL/PostgreSQL/MySQL matrix, direct and PostgreSQL/MySQL through the
                       #   SSH bastion with password + uploaded key (RealDatabaseMatrixApiTests; skipped
                       #   unless QUERYTREE_LIVE_DB_TESTS is set, see docs/dev.md; every node type in .Nodes.cs;
                       #   the `snowflake` target, .Snowflake.cs, needs a real account in QUERYTREE_SNOWFLAKE_*), upgrading a legacy
                       #   install (LegacyUpgradeApiTests on Fixtures/legacy-sqlite.sql; on SQL Server,
                       #   live like the matrix: LegacySqlServerUpgradeApiTests on Fixtures/legacy-sqlserver.sql),
                       #   a new install on an empty SQL Server data store (SqlServerDataStoreApiTests, live),
                       #   both migration sets in step (DataStoreMigrationsTests),
                       #   what QueryTree asks of the MySQL driver (MySqlDriverTests), Snowflake connection fields, password/key pair sign-in (the driver signs its
                       #   login JWT offline), driver plumbing and introspection without an
                       #   account (SnowflakeConnectionApiTests), implied keys and the
                       #   schema cache key (DbModelIntrospectionTests), email templates (EmailTemplateTests), the mail server's certificate check and required STARTTLS (EmailCertificateTests), the OpenAPI document against the mapped
                       #   routes and the matrix's statuses (OpenApiDocumentApiTests)
Web/                   # The ASP.NET Core web app ("QueryTree" project)
  Program.cs           # App entry point / DI setup (Identity, Hangfire, DbContext)
  Api/                 # API conventions: error envelope, exception handler,
                       #   validation filter, DTOs, shared controller base
                       #   (ApiV1Controller: `Me`, LoadConnection/LoadQuery with a
                       #   DatabaseAccess level, error-result helpers);
                       #   HostConfiguration (usersettings.json, RunHangfire default,
                       #   data protection keys folder + application name);
                       #   ApiOpenApi (OpenAPI document at /api/v1/openapi.json: conventions added
                       #   by transformers, [ApiErrors]/[ApiEnum]/[ApiFileUpload] doc attributes)
  Controllers/
    Api/               # JSON API v1 controllers (/api/v1/...; the only controllers, no MVC pages)
      ApiV1SessionController.cs      # GET /session, GET /antiforgery
      ApiV1ConnectionsController.cs  # CRUD + test + status + tables
      ApiV1QueriesController.cs      # CRUD + results + export
      ApiV1ScheduleController.cs     # GET/PUT /queries/{id}/schedule
      ApiV1OrganisationController.cs # org (+rename), members, invites
      ApiV1InvitationsController.cs  # invitations received: list, accept, decline
      ApiV1AuthController.cs         # JSON login/logout/register/forgot/reset/confirm-email
      ApiV1AccountController.cs      # own profile, change password, confirmation email
      ApiV1ConnectionUsersController.cs # per-connection access (Users tab)
      ApiV1PreviewController.cs      # run an unsaved node graph (builder live preview, SQL)
      ApiV1SettingsController.cs     # anonymous branding/feature flags
      ApiV1SshKeyController.cs       # SSH key file upload/list
  Client/              # React SPA (Vite + TypeScript) — the UI. See docs/dev.md
    src/App.tsx        # client routes (keep in step with Web/Api/SpaLinks.cs)
    src/lib/api.ts     # typed /api/v1 client (CSRF token handling)
    src/lib/graph.ts   # client model of the Engine node JSON (column flow, validation,
                       #   multi-condition filters <-> engine filter chains, pure graph
                       #   edits: connect/disconnect/removeNode/insertRelated, AGG/GROUP_BY codes)
    src/lib/chartData.ts # results rows -> scatter chart series (colour categories, "Other") and box plot boxes, drawn by
                       #   components/results/ChartView.tsx
    src/lib/connectionForm.ts # connection form state, validation and request body (all types,
                       #   Snowflake account fields + password / key pair sign-in)
    src/lib/queries.ts # TanStack Query keys (qk), shared query hooks, cache updates after
                       #   changes (reportSaved, reportDeleted, connectionChanged, accessChanged)
    src/pages/reports/reportEditor.tsx # shared by builder + wizard: route loader, role gate, save
    src/pages/         # auth, home, connections, reports, builder (React Flow), wizard, team, account
    tests/unit/        # node:test unit tests for lib/graph.ts, lib/sql.ts, lib/connectionForm.ts, …
    e2e/               # Playwright critical-flow tests
  Managers/            # Business logic: DbManager (SQL generation & execution),
                       #   SSHProxy (SSH tunneling; host key trust on first use via SshHostKeyTrust), PasswordManager (AES-GCM),
                       #   ScheduledEmailManager, ScheduleManager (Hangfire jobs),
                       #   OrganisationInviteManager (invite emails),
                       #   DatabaseAccessManager (invite, grant/revoke, member access, remove),
                       #   InvitationManager (invitations received: list, accept, decline, claim),
                       #   AccountEmails (confirmation / password-reset emails),
                       #   EmailTemplateRenderer (fills EmailTemplates/, embeds the logo as a CID image),
                       #   Excel/ConvertManager (exports), PermissionMgr
  Models/              # EF Core entities: ApplicationDbContext (+ SqlServerApplicationDbContext), DatabaseConnection,
                       #   Query, ScheduledReport, UserDatabaseConnection, Organisation, ...;
                       #   LegacySchemaUpgrade (startup bridge for pre-2026 databases, docs/upgrading.md);
                       #   plus DbModel/DbTable/DbColumn (introspected schema) and QueryResponse
  Migrations/          # EF Core migrations for the SQLite data store (Initial, then additive ones such as
                       #   SshHostKeyFingerprint); SqlServer/ holds the same migrations (same ids) for the
                       #   SQL Server data store (SqlServerApplicationDbContext). Add each to both: docs/dev.md
  Services/            # Email sending (MailKit) services
  wwwroot/             # favicon.ico + images/querytree_logo.png (default SystemLogo); the SPA
                       #   build (index.html + assets/) is copied here by `npm run build:deploy`
                       #   / the Dockerfile (git-ignored)
  EmailTemplates/      # .html + .txt templates for scheduled report and invitation emails
  appsettings.json     # Default config (Email, ConnectionStrings, Passwords, Customization)
factory/               # Software factory: tasks/, decisions/, scripts/ (see factory/README.md)
docs/                  # Guides (index: docs/readme.md): reports, builder (advanced.md), autojoin,
                       #   snowflake, scheduling, sharing, teams, mail, customizing, docker, upgrading, password-manager, security,
                       #   dev, api; screenshots in docs/images/
THIRD-PARTY-NOTICES.md # Every shipped package, its licence and attribution; published with LICENSE, COPYING and
                       #   licenses/<package>/ in each build. Update it with the dependencies (docs/dev.md)
SECURITY.md            # How to report a vulnerability privately (supported versions, scope)
Dockerfile             # Multi-stage build: node:26-alpine (SPA) -> dotnet/sdk:10.0 -> dotnet/aspnet:10.0;
                       #   runs as non-root uid 1654, data volume /var/lib/querytree, HEALTHCHECK.
                       #   .NET image tags must match TargetFramework (Dependabot skips their majors)
docker-compose.yml     # QueryTree + MSSQL + PostgreSQL + MySQL + MailHog; `proxy` profile: a second
                       #   QueryTree under /reports (Customization:BaseUri) behind nginx on :8088
docker/healthcheck.sh  # the image's HEALTHCHECK (bash /dev/tcp GET /api/v1/settings; no curl in the image)
docker/proxy/          # nginx.conf for the compose `proxy` profile (sub-folder reverse-proxy example)
docker/seed/           # sample sales schema for the compose PostgreSQL (E2E + demos), MySQL and
                       #   SQL Server (mssql/ applied by docker/live-db-tests.sh); snowflake/ is run by hand on
                       #   an account (docs/dev.md)
docker/ssh-bastion/    # throwaway sshd (compose `ssh-bastion`) for testing SSH tunnels; docs/dev.md
docker/live-db-tests.sh # real-database matrix: seeds the 3 compose DBs (+ starts the SSH bastion), runs
                       #   RealDatabaseMatrixApiTests, LegacySqlServerUpgradeApiTests and SqlServerDataStoreApiTests
.github/workflows/ci.yml  # CI: build, test (Tests + ApiTests), dependency scan, docker image
.github/workflows/live-db-matrix.yml # manual: runs docker/live-db-tests.sh in CI (logs uploaded on failure)
.github/workflows/release.yml # `v*` tag: CI suites, zip, multi-arch image, GitHub release (docs/dev.md, Releasing)
.github/dependabot.yml    # weekly updates: NuGet, npm, Actions, Docker
```

## Technologies

- **Language / runtime**: C# on .NET 10.0 (LTS). ASP.NET Core MVC for the web app.
- **Web stack**: ASP.NET Core 10, ASP.NET Identity (cookie auth, EF stores) and a versioned JSON API (`/api/v1`). No server-rendered pages: the React SPA is the only UI.
- **Frontend**: React 19 + TypeScript 7, Vite 8, React Router 7 (data router), TanStack Query 5, React Flow 13 (visual builder), Apache ECharts 6 (charts). Plain CSS with design tokens as custom properties (`src/styles/base.css` + `app.css`).
- **Data access**: Entity Framework Core 10 with interchangeable backends — SQLite (default, `querytree.db`) or Microsoft SQL Server — selected via `Customization:DataStore` in appsettings.
- **Database drivers** (for user-connected databases): `Microsoft.Data.SqlClient` (MSSQL), `Npgsql` (PostgreSQL), `MySqlConnector` (MySQL; dates arrive as `MySqlDateTime` and are converted in `DbManager.ResultValue`, `CHAR(36)` stays text), `Snowflake.Data` (Snowflake: account identifier + warehouse/schema/role instead of host/port, no SSH; sign-in by password, passed as a `SecureString`, or key pair (`DatabaseConnection.AuthMethod`; the RSA private key and passphrase are `IPasswordManager` secrets, `Web/Managers/SnowflakeKeyPair.cs`, handed to the driver's `snowflake_jwt` authenticator in the connection string), and Engine bind names `:N` become driver parameters `N` in `DbManager.CreateCommand`).
- **SSH tunneling**: `SSH.NET` for connecting to databases over SSH (password or key file).
- **Job scheduling / emails**: Hangfire 1.8 (with Hangfire.SQLite) + MailKit 5 for scheduled report distribution.
- **Exports**: DocumentFormat.OpenXml for Excel export (EPPlus was removed).
- **Crypto**: AES-GCM-encrypted passwords stored in the app database (4-byte version tag; legacy AES-CBC blobs still readable); key file (`querytree.key`) can be user-supplied for load-balanced deployments.
- **Serialization**: System.Text.Json throughout (Newtonsoft.Json was removed; `Engine/EngineJson.cs` keeps the engine's enum-as-numeric-string JSON shape).
- **Testing**: xUnit — `Tests/` (engine unit tests) and `ApiTests/` (API integration tests via `Microsoft.AspNetCore.Mvc.Testing`); SPA unit tests with `node:test`; Playwright E2E (`Web/Client/e2e`).
- **CI/CD**: GitHub Actions (build, both .NET test suites with coverage, SPA type-check/unit/build, Playwright E2E against a seeded PostgreSQL, Docker image to `thompdaniel/query-tree`).

## Key Architectural Concepts

- **Engine is framework-free**: `Engine/` turns a list of JSON node definitions (types: "Data Table", "Join", "Filter", "Sort", "Select", "Summarize", "Extract", "Append") into a typed node graph that generates/executes SQL. It knows about `DatabaseType` (MSSQL/Postgres/MySQL, plus Snowflake = 4: Engine dialect, `Web/Enums/DatabaseType` value, driver, introspection, API fields and the SPA connection form) but not about the web app. Snowflake folds unquoted identifiers to UPPER: the Engine's own aliases (`node_<id>`, `table_<id>`, `Column_n`) stay unquoted everywhere so definitions and references fold alike, and schema names are always quoted as introspected. `Tests/` covers it with mock table info.
- **Web layer** (`Web/`) handles auth, user/connection management, and exposes the engine via `Managers/DbManager` (introspects user databases, builds the query JSON context) plus Hangfire-backed report scheduling (`Managers/ScheduleManager`).
- **JSON API**: `/api/v1` controllers (in `Web/Controllers/Api/`, attribute-routed, `MapControllers`) wrap the managers. Conventions in `Web/Api/`: camelCase, ISO dates, a single error envelope `{ "error": { code, message, details? } }` (emitted by the exception handler, the 401 middleware, `ApiBehaviorOptions.InvalidModelStateResponseFactory`, and the controller helpers), cookie auth via the Identity sign-in, and anti-forgery on mutations (`GET /api/v1/antiforgery` + `X-XSRF-TOKEN` header). See `docs/api.md`. An OpenAPI 3.1 document generated from the controllers (`Microsoft.AspNetCore.OpenApi`, `Web/Api/ApiOpenApi.cs`) is served at `/api/v1/openapi.json` in Development (`OpenApi:Enabled` elsewhere); it is authoritative for shapes, `docs/api.md` for flows.
- **Configuration**: `Web/appsettings.json` (+ `appsettings.{Environment}.json`), then an optional git-ignored `usersettings.json` in the content root (`Web/` from source), then environment variables (`__` between levels), then the command line (`Web/Api/HostConfiguration.cs`). The Hangfire server that sends scheduled emails runs unless `RunHangfire=false` (the ApiTests factory sets it to false), with one worker on the SQLite data store (Hangfire.SQLite gives a job to every idle worker, which hid failed sends); there is no `/hangfire` dashboard (install-wide, and there is no install-wide admin). Sections: `Email`, `ConnectionStrings:DefaultConnection`, `Passwords:Keyfile`, `DataProtection:KeysFolder` (ASP.NET Core data protection keys for cookies/tokens, `PersistKeysToFileSystem` + fixed application name `QueryTree`, `HostConfiguration.AddQueryTreeDataProtection`; unset = framework default, the Docker image and the ApiTests factory set it), `Customization` (SystemName, logo, extra CSS, privacy link (`Web/Api/PrivacyLink.cs`), `AllowAdvancedQuery`, `DataStore`), `RateLimiting` (per-IP limits on login/register/forgot/reset password, `Web/Api/AuthRateLimiting.cs`; 429 `rate_limited`; the ApiTests factory sets `RateLimiting:Enabled=false`, `RateLimitApiTests` turns it back on).
- **Pluggable password manager**: implement the .NET interface and register in config (see `docs/password-manager.md`).

## Build / Run / Test

Requires the .NET 10.0 SDK and Node.js 22.18+ (24 recommended).

```sh
# Run the backend, then the SPA dev server (http://localhost:5173, proxies to :54182)
dotnet run --project ./Web
cd Web/Client && npm install && npm run dev

# Or serve the built SPA from the backend
cd Web/Client && npm run build:deploy && cd ../.. && dotnet run --project ./Web

# Build a release binary
dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist
# Run it from the publish folder (templates and the SPA are found relative to it): cd dist && dotnet QueryTree.dll

# Run the test suites
dotnet test ./Tests/Tests.csproj      # engine unit tests
dotnet test ./ApiTests/ApiTests.csproj  # API integration tests (self-contained, temp SQLite)
cd Web/Client && npm run typecheck && npm test   # SPA type-check + unit tests
cd Web/Client && npm run e2e            # Playwright (needs `docker compose up -d postgres`)

# Docker (see docs/docker.md)
docker build -t querytree .
docker compose up                      # app + MSSQL + PostgreSQL + MySQL + MailHog
```

CI (`.github/workflows/ci.yml`) builds the web project, runs both test suites with
coverage, and builds the Docker image on pushes to the default branch.

## Notes for Contributors

- The default data store is a SQLite file `querytree.db` in the working directory; the Hangfire connection string must retain its trailing `;` (see comment in `appsettings.json`).
- Local settings overrides go in `Web/usersettings.json` (git-ignored) or environment variables.
- README and `docs/` screenshots live in `docs/images/` (taken from the running SPA against the seeded compose PostgreSQL); retake them when a pictured page changes.
- `EmailTemplates/` ships with `dotnet publish` (a `Content` item in `QueryTree.csproj`) and is expected at the app root at runtime. Render templates through `EmailTemplateRenderer` (it HTML-encodes values and adds `{systemname}` / `{logo}`; placeholders in docs/mail.md), keep each `.html` and `.txt` in step, and never write an image or link address into a template (`ApiTests/EmailTemplateTests.cs`).
- Keep `Engine/` free of ASP.NET / EF dependencies — it is consumed standalone by `Tests/`.
- The React SPA is the only UI. The old jQuery/Razor UI (`/legacy/...`, `/Account/...`, the pre-v1 `/api/...` endpoints) has been removed; every controller action is an `/api/v1` route (`ApiPlumbingTests.EveryControllerAction_IsAnApiV1Route`). Identity's cookie redirects point at SPA routes (`/login?returnUrl=`, `/`).
- Saved report definitions are the Engine's node JSON. Reports saved by the old jQuery builder must keep loading, so the SPA keeps its shape: canvas positions use the old `Top`/`Left`/`Name` keys, a multi-condition Filter is stored as a chain of single-condition engine Filters (`Group` key), and wizard reports add top-level `Builder: "wizard"` + `Wizard: {...}` (ignored by the Engine). Definitions carry a top-level `SchemaVersion` (missing = 1; `Engine/QuerySchema.cs`): when an engine change alters saved settings, append an upgrade step there with fixtures of real reports (`Tests/QuerySchemaTests.cs`) and bump `SCHEMA_VERSION` in `src/lib/graph.ts`; the API serves and saves the current version (docs/api.md, *Query definition*).
- Node ids end up in **unquoted** SQL aliases (`node_<id>`, `table_<id>`; the Engine only replaces `-`). Ids must be identifier-safe and unique ignoring case (PostgreSQL folds unquoted identifiers to lower case, Snowflake to upper): `Engine/QueryDefinitionValidator.cs` is the rule (letters, digits, `-`, `_`, max 40), enforced by the Engine's `Query` constructor and checked by the API on save and preview. New nodes use 6-char base58 ids (`newId` in `src/lib/graph.ts`); legacy GUID ids remain valid.
- Engine SQL safety (`Engine/SqlDialect.cs`): never concatenate user text into SQL. Names go through `QuoteName` / `SqlDialect.QuoteIdentifier` / `QuoteTableName` (closing quote escaped per dialect); user-typed values go through `NodeBase.ValueSql` (a bind parameter in `Query.GetCommand`, an escaped literal only in the displayed `Query.GetSql`); numbers are parsed and re-rendered. Data Table nodes must name a table from the introspected schema. `DbManager` runs `GetCommand`/`GetRowCountCommand`, never `GetSql`.
- Compile the user's intent to the platform's own commands (Engine): a node says what the user wants, and where a platform has a command for that, generate that command (`PERCENTILE_CONT`, Snowflake's `MEDIAN`), so the database can optimise it. Fall back to generic SQL (window functions, …) only on the platforms that don't have one, or where the command measures clearly slower. As this means more than one code path, test that every platform gives the same results from the same data: per-dialect SQL in `Tests/`, and expected rows worked out from the seed in `ApiTests/RealDatabaseMatrixApiTests.Nodes.cs`. Examples: Median in `SummarizeNode`, the quartiles in `BoxPlotNode`.
- Sort order (Engine): the only final `ORDER BY` is on the outermost query, from `NodeBase.GetRowOrder()`, which row-preserving nodes carry forward. A sort column a Select leaves out travels as a hidden `SortKey_n` column (`SortKey.Hidden`): in the node's SQL, not in `GetColumns()`. A node that lists its columns explicitly must also return its hidden keys (see Select, Join).
- Paging (Engine): results are paged in SQL (`NodeBase.GetFetchDataQuery`), `ROW_NUMBER()` on SQL Server / PostgreSQL and `LIMIT` on MySQL / Snowflake. A page's ORDER BY is the sort keys, then every other output column as a tie-breaker, or tied rows repeat or go missing between pages; unpaged queries keep only the sort keys. `NodeBase.GetTieBreak` decides per column: types not known to be orderable (`OrderableTypes`; e.g. SQL Server `text`, PostgreSQL `json`) are left out, and MySQL text is compared by its first 100 characters (whole long values overflow its sort buffer, error 1038), for at most 10 such columns (`MaxPrefixTieBreakers`: more overflow it too). Extract's own column is never one: computing it for every row fails the page when a row lacks the end text. A new node type that doesn't pass its first input's columns through must override it. Don't swap PostgreSQL's `ROW_NUMBER()` for `LIMIT`/`OFFSET`: rows that differ only in a left-out column still tie.
- Schema introspection (`DbManager.GetDbModel`) is cached for an hour under `DbModelCacheKey`: a new connection setting that decides which schema is seen must be added to that key. Read PostgreSQL / SQL Server foreign keys from the system catalogs, not `INFORMATION_SCHEMA` (slow, and ambiguous on PostgreSQL).
- Node settings that reference columns by index (`FilterColumnIndex`, `IncludedColumnIndexes`, …) use the column order of `GET /connections/{id}/tables` — don't re-sort columns there.
- New `/api/v1` actions: use `Me` (never null on signed-in actions), load records with `LoadConnection(id, DatabaseAccess.X)` / `LoadQuery(...)` and answer null with `ResourceNotFound()`, and build errors with the base helpers (`Validation`, `Upstream`, `ServerError`, …). Secret names come from `SecretKeys`, email checks from `Emails`. Declare each action's success responses with `[ProducesResponseType<Dto>(...)]` (DTO records in `ApiDtos.cs`, not anonymous objects) and any error status beyond 400/401/404/429/500 with `[ApiErrors(...)]`, so the OpenAPI document stays complete (`OpenApiDocumentApiTests`). Every new route needs a row in `AuthorisationMatrixApiTests.Matrix` (expected status per persona; the test fails for an undeclared route) and is anti-forgery checked automatically. Access and invitation rules belong in `DatabaseAccessManager` / `InvitationManager`, not in controllers; look accounts up by email with `DatabaseAccessManager.FindUserByEmail` / `UserManager.FindByEmailAsync` (indexed, any case).
- SPA data: use the keys and hooks in `src/lib/queries.ts` (never a literal `queryKey`, except for editor-local preview caches) and refresh caches with its helpers after a change, so every page invalidates the same things. Graph edits belong in `src/lib/graph.ts` as pure functions with unit tests; use the `AGG` / `GROUP_BY` constants, not raw `'1'`–`'5'`.
- Links in emails point at SPA routes via `Web/Api/SpaLinks.cs`; keep them in step with `Web/Client/src/App.tsx`.
- Sub-folder hosting (`Customization:BaseUri`): the server writes `<base href>` into the SPA's index.html (`Web/Api/SpaIndex.cs`). In the SPA, anything that leaves the router (fetch, downloads, configured asset URLs) must go through `appUrl()` (`src/lib/basePath.ts`).
- Planned work and decisions live in `factory/tasks/` and `factory/decisions/` (one Markdown file each, with front matter; see `factory/README.md`). Update a task's front matter as its status changes, and run `python factory/scripts/lint.py` before committing factory files. `/software-factory` advances the project one step at a time, working only from those files; `/issue-bot` triages GitHub issues into them (reproduces reports locally, comments and labels, never changes code).
- License: LGPLv3 (see `LICENSE`).
