# QueryTree Revival — Task List

Goal: revive this stale open-source ad-hoc reporting app. Update all dependencies to current LTS versions, modernize the stack, and replace the jQuery-based UI with a React frontend.

Current state (updated as phases complete): **Phase 2 done** — .NET 10 (LTS), EF Core 10.0.15, current ASP.NET Identity, Hangfire 1.8.25, Microsoft.Data.SqlClient 8.0.0, Npgsql 11, MySql.Data 26.10.0, SSH.NET 2026.0.1, MailKit 5, System.Text.Json everywhere, Dapper 2.1.100 pinned, zero vulnerable packages, AES-GCM secret storage, GitHub Actions CI, Docker on dotnet:10.0 images. New versioned JSON API at `/api/v1` (sessions, connections, queries, schedules, orgs) with standardized error envelope, anti-forgery, 26 integration tests in `ApiTests/`, and `docs/api.md`. **Phase 3 done** — React SPA in `Web/Client` (Vite 8, React 19, TypeScript 7, React Router 7, TanStack Query 5, React Flow 13, Apache ECharts 6) implementing `factory/design/`, served from `wwwroot` at `/`; legacy jQuery UI kept under `/legacy` for comparison. API grew auth/account/access/preview endpoints (48 API tests), SPA unit tests + 6 Playwright E2E flows run in CI, Docker image builds the SPA.

---

## Phase 0 — Foundations & Risk Reduction (do first)

- [x] Get a reliable local dev loop working (verified build/test/run on .NET 9/10 SDKs via `RollForward=Major` in all csproj files)
- [x] Add a working CI (GitHub Actions) that builds, tests, and builds the Docker image — `.github/workflows/ci.yml` (CircleCI retired: remove `.circleci/` once GH Actions is green — done in Phase 5 or with this PR)
- [x] Get the full test suite green before making changes (17/17 passing); baseline coverage added via `coverlet.collector` — **baseline: Engine line coverage ~44.7%**
- [x] Add a local dev environment file: `docker-compose.yml` (QueryTree + MSSQL + PostgreSQL + MySQL + MailHog)
- [x] Write/update a dev README — `docs/dev.md` (run, test, coverage, compose env, settings overrides)
- [x] Decide and document the target .NET version — **Decision: .NET 10 (LTS)**. Rationale: only current LTS; .NET 8 reaches EOL Nov 2026 while .NET 10 is supported to Nov 2028. Phase 1 retargets all projects + CI images.

> Phase 0 status (2025-11): all items done on branch `phase-0-foundation`. Remaining follow-ups noted inline (CircleCI removal, EPPlus license, Identity strategy) are tracked in later phases / Open Decisions.

## Phase 1 — Dependency & Framework Updates (backend, .NET 6 → current LTS)

- [x] Upgrade `TargetFramework` to .NET 8/10 LTS in all three csproj files — done to **net10.0** (decision above); Phase 0 `RollForward` stopgap removed; Dockerfile, CI, README, docs/dev.md updated to .NET 10; build/tests/app-run verified
- [x] Upgrade EF Core (6.0.11 → current), SQLite + SQL Server providers, regenerate/update migrations — done to 10.0.15 (Sqlite, SqlServer, Identity.EFCore, Design); deleted 2017-era migrations, regenerated a single `Initial` migration; verified: fresh SQLite DB created with all Identity + domain tables on app start, login page 200, 17/17 tests pass
- [x] Migrate off legacy `Microsoft.AspNetCore.Identity 2.2.0` / `Authentication.Cookies 2.2.0` onto the current ASP.NET Core Identity packages (removed both legacy 2.2 packages — all code already used the standard ASP.NET Core Identity namespaces provided by the current `Identity.EntityFrameworkCore` package + shared framework; build/tests/login page verified)
- [x] Consider replacing ASP.NET Identity with a modern alternative — **Decision: keep ASP.NET Identity** (current packages). The 2.2 packages were redundant; no migration pain encountered, and replacing would be pure churn with no benefit.
- [x] Upgrade Hangfire (1.7 → current) + current SQLite/SQL Server storage providers; verify scheduled-report jobs survive — Hangfire 1.7.32 → 1.8.25 (Hangfire.SQLite 1.4.2 already current); build clean, dashboard serves behind auth (401 unauthenticated with `RunHangfire=true`)
- [x] Upgrade `System.Data.SqlClient` (legacy, deprecated) → `Microsoft.Data.SqlClient` — done: 4.8.6 → 8.0.0; `DbManager.cs` using updated (code already went through `DbConnection`/`DbCommand` abstractions); build + tests clean (runtime MSSQL check deferred to Phase 4 via docker-compose)
- [x] Upgrade `Npgsql`, `MySql.Data` (consider `MySqlConnector` as a lighter alternative) to current → Npgsql 6.0.7 → 11.0.0; MySql.Data 8.0.31 → 26.10.0 (vendor moved to calendar versioning after 9.7.0). **Decision: keep MySql.Data** over MySqlConnector (no API churn; same ADO.NET surface already used in DbManager). Build + tests clean
- [x] Upgrade `SSH.NET` (2020.0.2 → current) → done to 2026.0.1; build + tests clean (APIs used: `SshClient`, `PrivateKeyFile`, `Password` — all stable). Live tunnel tests (password + key auth) still pending → Phase 4 via docker-compose
- [x] Upgrade MailKit to current; review TLS/STARTTLS handling against modern mail servers — MailKit 2.1.3 → 5.0.0 (MimeKit 5 removed the 1-arg `MailboxAddress` ctor; 4 call sites updated to `(name, address)` form). Build + tests clean; live SMTP verification deferred to Phase 4 (MailHog in docker-compose)
- [x] Replace EPPlus v1/OfficeOpenXml combo with current Excel export library — **Decision: keep DocumentFormat.OpenXml (MIT), no license concerns**. Finding: the C# code never actually used EPPlus (only in a comment) — `Excel.cs`/`ConvertManager.cs` use the OpenXml SDK directly. So: removed unused `OfficeOpenXml.Core.ExcelPackage` 1.0.0, bumped `DocumentFormat.OpenXml` 2.18.0 → 3.5.1 (fixed `Close()` → `Save()+Dispose()` for 3.x). Verified with a throwaway console harness: `ConvertManager.ToExcel` produces a valid xlsx (headers, strings, ints, date serials all readable)
- [x] Upgrade Newtonsoft.Json → System.Text.Json across Engine + Web — Engine: `JsonConvert.DeserializeObject` → `EngineJson.Deserialize` (new `Engine/EngineJson.cs` helper: STJ materializes `object` as `JsonElement` unlike Newtonsoft, so `Query.cs` now normalizes values to CLR types and a `StringNumberEnumConverter` handles the enum-as-numeric-string format, e.g. "AggFunctions": ["1"]). Web: 4 `DeserializeObject<dynamic>` sites (ApiController ×3, ScheduledEmailManager) and one JArray walk in DbManager rewritten on `System.Text.Json.Nodes`. Removed Newtonsoft.Json (Engine) + Microsoft.AspNetCore.Mvc.NewtonsoftJson (Web). Verified: 17/17 Engine tests pass (they exercise all node deserializers), app boots, login 200
- [x] Audit and remove dead/unnecessary packages → removed `BuildBundlerMinifier` (+ `bundleconfig.json`; prebuilt assets are already committed under `wwwroot/`), `dotless` (no code references), `Respond` (no references; false-positive grep on "corresponding" checked), `System.Reflection` (BCL), `Microsoft.Extensions.Caching.Memory` (NU1510 prunable; `AddMemoryCache` resolves from the shared framework). `Microsoft.DotNet.UpgradeAssistant...Analyzers` kept for the Upgrade Assistant run and will be removed with that task. Verified: build + 17/17 tests, `dotnet publish` output clean
- [x] Run .NET Upgrade Assistant (`.net upgrade` CLI) to catch framework-breaking changes — `upgrade-assistant 1.0.518` (added to `dotnet-tools.json`) run via `analyze --non-interactive --targetFramework net10.0`: **0 issues / 0 incidents / 0 story points**. Removed the now-unneeded `Microsoft.DotNet.UpgradeAssistant...Analyzers` package (completes the dead-package list)
- [x] Address security advisories / run `dotnet list package --vulnerable` clean — "Project QueryTree has no vulnerable packages" (direct + transitive). One transitive chain remained: Hangfire.SQLite → Dapper 1.50.2 → System.Data.SqlClient 4.1.0 (2 advisories); pinned `Dapper 2.1.100` (API-compatible, drops the old SqlClient dep). Verified: build + 17/17 tests, Hangfire dashboard still serves behind auth
- [x] Review and modernize `Program.cs` bootstrap — **bug fixed**: `UseExceptionHandler("/Home/Error")` pointed to a non-existent action/view (production 500s became 404s); replaced with an inline handler that logs server-side and returns a generic 500. Removed unused `using System.Configuration` and redundant `AddSingleton<IConfiguration>`. Made cookie `SameSite=Lax` explicit. Antiforgery confirmed properly applied (`[ValidateAntiForgeryToken]` on MVC POSTs; default auto-validation otherwise). CORS: not needed yet (same-origin MVC) — will be addressed with the Phase 2/3 API + React work. Verified: build + 17/17 tests, app boots, login 200
- [x] Re-verify AES password storage in `Managers/PasswordManager.cs` — Finding: AES-CBC (random IV, file-based 128-bit key) but **unauthenticated** (malleable). Modernized to **AES-GCM (AEAD)** with a 4-byte version tag (v1: `00 00 00 01 || nonce(12) || ciphertext || tag(16)`); new key files are 256-bit while existing 128-bit key files remain usable (no key migration); legacy CBC blobs still decrypt (kept code path) and any secret re-saved is auto-upgraded to v1. Verified with a throwaway harness (real PasswordManager + EF/SQLite): new-format round-trip OK, v1 tag present, legacy CBC blob readable, upgrade-on-save OK, tampered blob throws CryptographicException

## Phase 2 — API Layer for the New Frontend  ✅ DONE

- [x] Audited existing `Web/Controllers/ApiController.cs` — it is the live backend of the
      jQuery UI (`Web/Scripts/backend.js`), so it stays; the new versioned API is built
      alongside it under `/api/v1` (legacy removed when the SPA ships, Phase 3).
- [x] New JSON API surface (`Web/Controllers/Api/`, base class in `Web/Api/ApiV1Controller`):
  - [x] Session bootstrap: `GET /api/v1/session`, `GET /api/v1/antiforgery`
  - [x] Connections: CRUD + `POST /api/v1/connections/test` + status + tables
  - [x] Queries: CRUD (node-graph JSON) + results (paginated) + columns + xlsx export
  - [x] Scheduling: `GET/PUT /api/v1/queries/{id}/schedule` (Hangfire via
        `Managers/ScheduleManager`, service-based `IRecurringJobManager`)
  - [x] Orgs/teams: detail, members, invites (invite email send extracted to
        `Managers/OrganisationInviteManager`, shared with the legacy TeamController)
- [x] JSON contracts: DTO records + DataAnnotations validation per endpoint (`Web/Api/ApiDtos.cs`)
- [x] Standardized error envelope `{ "error": { code, message, details? } }` on every path
      (exception handler, 401 middleware, `InvalidModelStateResponseFactory`, controller helpers)
- [x] AuthN/authZ: cookie auth (Identity) — same-origin SPA decision; anti-forgery on all
      mutations via `X-XSRF-TOKEN` header + `XSRF-TOKEN` cookie; permission checks per endpoint
      (404 for no-access, matching the legacy UI's behaviour)
- [x] Fixed a legacy bug along the way: `UseExceptionHandler("/Home/Error")` pointed at a
      non-existent route — replaced with an inline handler
- [x] API integration tests: new `ApiTests/` project (WebApplicationFactory, real login
      flow, temp SQLite) — 26 tests covering sessions, connections, queries, schedules,
      organisations, error/validation conventions
- [x] API documented: `docs/api.md`
- [x] CI updated to build + run both test suites with coverage

Deferred to Phase 3 (needed by the SPA, added as v1 grows):
- [x] Signup / password-change / email-confirmation endpoints → `/api/v1/auth/*`, `/api/v1/account/*` (JSON; the SPA no longer scrapes MVC forms)
- [x] SSH key file upload/list endpoints → `/api/v1/ssh-keys`
- [x] Email template preview endpoint → `POST /api/v1/queries/{id}/schedule/test` sends the real report email to the signed-in user
- [ ] OpenAPI/Swagger document (Swashbuckle) for API-first development — still open (docs/api.md is current)
- [x] CORS policy — not needed: same-origin in production, Vite proxy in dev (documented). Rate limiting on `/api/v1/auth/*` → Phase 5 security review

## Phase 3 — New React Frontend  ✅ DONE

- [x] Tooling: **Vite 8 + React 19 + TypeScript 7** in `Web/Client/` (no SSR needed: authenticated app, same-origin API). Deps on current majors, `npm audit` clean
- [x] UI library: **none** — the design system in `factory/design/shared.css` is ported as plain CSS (`src/styles/base.css` + `app.css`) with a small component set (`src/components/ui.tsx`); keeps the white-label CSS custom properties. Charts: **Apache ECharts 6** (palette validated for colour-vision deficiency)
- [x] State/data: **TanStack Query 5** for server state; **React Router 7** data router (enables unsaved-changes guards)
- [x] **Ported feature by feature** (each checked in a real browser against a seeded PostgreSQL; legacy UI available at `/legacy` for comparison):
  - [x] Auth pages: login, register (invite-aware), forgot / reset password, email confirmation, profile & change password
  - [x] Database connections: create/edit/test (stored secrets reused when testing edits), SSH tunnel (password or uploaded key; PostgreSQL/MySQL), hub with Reports / Details / Users / Database model tabs
  - [x] **Report builder**:
    - [x] Table picker + related-table suggestions from foreign keys (`/tables` now returns FK references); joins pre-filled from FKs
    - [x] Visual node-graph editor — **decision: both** (Open Decision 5): React Flow node builder (all 8 engine nodes + 3 chart nodes, palette drag/click, wiring with cycle checks, inspector per node, live preview drawer, per-node generated SQL) **and** a 4-step guided wizard (the default, and the only option when `AllowAdvancedQuery` is off). Both write the unchanged Engine JSON; wizard reports reopen in the wizard; legacy graphs open in the visual builder
    - [x] `AllowAdvancedQuery` gates the visual builder (there is no raw-SQL mode in the engine; "Preview SQL" shows the generated query read-only)
    - [x] Results grid: up to 2,000 rows client-side (search/sort/paginate), larger results page from the server
    - [x] Summarise (group by exact value / month / year; count, sum, average, min, max)
    - [x] Chart builder (bar/line/pie nodes) + chart display on the report page and in previews
  - [x] Reports list (search, Mine / Scheduled filters), delete, Excel export, schedule & email modal (daily/weekly/monthly, recipient chips, test email)
  - [x] Teams/organisation: member × database permission matrix (editable), invite as member or per-database role, pending invitations (resend/revoke), received invitations (accept/decline), rename organisation
  - [x] Customization (logo, system name, extra CSS): **decision — config-only for now** (Open Decision 7). Branding stays in the `Customization` section of appsettings / environment variables; the SPA applies it via `GET /api/v1/settings`. No admin UI: branding is site-wide and there is no site-admin role. Revisit if per-organisation branding or a site-admin role is wanted.
  - [x] Report execution history / email preview: schedule shows the Hangfire job's next / last run and last status; "Send test email to me" previews the actual email
- [x] Accessibility pass: labelled controls, visible focus, skip link, focus-trapped dialogs, ARIA on tabs/menus/switches/live regions, keyboard search (⌘/Ctrl-K); Lighthouse accessibility **100** on report, builder, wizard and team pages (design tokens nudged to WCAG AA contrast). Responsive down to phone width
- [x] i18n: **English-only for v1** (no resource pipeline)
- [x] E2E (Playwright, `Web/Client/e2e`, in CI): sign-in redirect → register → connect DB (bad + good password) → wizard report with filter/summary/sort → schedule (validation) → visual-builder chart report → list/filters → logout
- [x] Served from ASP.NET Core: SPA build in `wwwroot`, fallback to `index.html` for client routes, Dockerfile builds it in a Node stage; dev via Vite proxy. `dotnet publish` excludes the client sources

Backend changes made for the SPA (all covered by `ApiTests`): JSON auth/account endpoints; per-connection Users API; invitation accept/decline; builder preview (`/connections/{id}/preview`, incl. SQL-only mode); member `status`/`name`; organisation rename; schedule run history + test email; access types camelCase on output; emails link to SPA routes (`Web/Api/SpaLinks.cs`); 401 middleware honours `[AllowAnonymous]`; legacy MVC routes moved under `/legacy` (`/Account/*` kept).

Bugs found and fixed along the way:
- PostgreSQL connections always reported "unreachable": `DbManager.CheckConnection` had no PostgreSQL case
- Password-reset (and other string-body) emails were sent as `text/plain`, so mail clients showed raw `<a href>` markup
- `POST /connections/test` accepted any user's `sshKeyId`; updating a connection rejected the key another admin had configured
- Invitation endpoints returned 500 (after saving the invite) when SMTP failed; now best-effort with `emailSent`
- docker-compose MailHog had an invalid `command`, so the container exited immediately
- Query list API omitted report authors

Post-review tightening (after Phase 3 sign-off):
- Node ids: new nodes get 6-character base58 ids (unique case-insensitively within the graph, since PostgreSQL folds the unquoted `node_<id>`/`table_<id>` aliases the Engine generates); reports saved with GUID ids keep working unchanged. Generated SQL is far easier to read
- Fixed (found while doing the above): multi-condition Filter chains used `<id>~n` ids, which are not valid SQL aliases, so any Filter with 2+ conditions failed on the database; chain ids are now `<id>_cn` (E2E now covers a two-condition filter)
- Fixed engine bug: Summarise group-by month/year emitted `MONTH()`/`YEAR()`, which PostgreSQL lacks; now `EXTRACT(...)` on PostgreSQL (engine tests per dialect)
- Charts moved from Recharts to Apache ECharts 6 (Apache-2.0): animated, axis-pointer tooltips, scrollable windows for many categories, donut pie with total
- Builder ports no longer jump on hover (handle growth no longer overrides React Flow's centring transform) and have a larger hit area
- Team page badge spacing; connection cards no longer shift on hover

Code review (after Phase 3), **Batch A — correctness & security, done** (each with ApiTests):
- **Security:** `PUT /organisation/members/{email}` (and the legacy `/legacy/Team/Edit`) let any signed-in user grant any account any role on any database in the install. The rules now live in `Managers/DatabaseAccessManager` (shared by both): only people connected to the caller's organisation, only that organisation's databases, other organisations' rows untouched, everything validated before writing
- Enum inputs accept names only (`"99"`, `"1"`, `"a,b"` were stored as undefined values): `ApiConventions.TryParseApiEnum`, `ApiAccess.TryParse`
- `/queries/{id}/results` capped at 5,000 rows per request (default 100); an unreadable saved definition is `422 invalid_definition` instead of a 502/500
- Invitation emails are stored normalised (lower case) and matched case-insensitively (SQLite compared them case-sensitively): invites, member removal, registration claiming invites
- Regression fixed: `Customization:ExtraCSS` is a stylesheet URL again (the SPA had injected it as CSS text)
- `Customization:BaseUri` (sub-folder hosting) now works with the SPA: the server writes `<base href>` into index.html (`Web/Api/SpaIndex.cs`), the SPA builds with relative assets and prefixes API calls / router basename from it; the prefix may be stripped by the proxy or not; the BaseUri middleware now runs before auth so sign-in redirects carry it
- Team page decides which databases are the organisation's from a new `ownedByMyOrganisation` flag instead of comparing organisation names
- `DbManager` foreign-key heuristic: missing parentheses made the `<table>id` match ignore the schema

**Batch B — API plumbing, done:**
- `ApiV1Controller` resolves the signed-in user once before each action (`Me`, never null; a cookie for a deleted account gets the standard 401 everywhere — `Detail`/`Status`/`Tables` used to skip the check) and loads records with the access check: `LoadConnection(id, DatabaseAccess.View|BuildReports|Admin)`, `LoadQuery(...)`. Removed ~40 repeated user checks and the duplicated fetch/include blocks
- Permissions: the caller's database roles are read once per request (was ~4 queries per connection, so `GET /connections` was 4N+2); the rule lives in `PermissionMgr.Allows(role, need)`
- Error helpers on the base (`Upstream`, `ServerError`, `ValidationDetails`, `InvalidDefinition`, `NotAuthenticated` — no longer hides `ControllerBase.Unauthorized()`); `QueryDto.From` / `QueryResultsDto.From` / `PreviewResultsDto.From`
- Base constructor takes only `Db` + `Users`; controllers inject `DbManager` / `IPasswordManager` / loggers where they use them (no service locator)
- One `ConnectionRequest` + one validator for create / update / test (test now also ignores SSH for SQL Server, like create); `GET /connections/{id}/tables` is a 502 when the database can't be reached (was 404)
- `SecretKeys` for password-manager names (15 hand-built strings, legacy controllers included); `Emails.IsValid` is the one email rule (org invites used a stricter legacy regex than connection users / the SPA, schedule recipients a third)
- Bugs found: `PasswordManager.DeleteSecret` never saved, so switching a connection off SSH (or to a key) left the SSH password stored; schedule recipients had every space deleted before validation (`two words@x.com` was accepted as `twowords@x.com`)

**Batch C — business logic out of the controllers, done:**
- `DatabaseAccessManager` now owns every write to who-can-see-what: `Invite`, `GrantDatabaseAccess` / `RevokeDatabaseAccess` (connection Users tab), `SetMemberAccess`, `RemoveMember`; one private `SetRole` writes per-database rows for both the organisation invite and the Users tab (they had separate copies). Errors come back as `AccessChange` (message + field)
- `InvitationManager`: invitations received (list, accept / decline organisation and database invitations, claim on registration). `GET /invitations` filters in SQL with one join instead of loading every pending invite in the install and looking up each organisation (N+1)
- Emails: `IOrganisationInviteManager.TrySendInviteEmail` (logs and returns false; was duplicated, and the Users tab logged nothing); `AccountEmails` for confirmation and password-reset mails (was duplicated in Auth/Account, and the unused `bool` result is now what `POST /account/confirmation-email` answers on)
- Account lookups by email go through Identity's indexed normalised email (`DatabaseAccessManager.FindUserByEmail`); the legacy Team pages' three `AsEnumerable()` whole-table scans too
- Behaviour: `DELETE /organisation/members/{email}` is a 404 for a registered person with no link to the organisation (was a 204 that did nothing)
- ApiTests: the factory's per-test hook now runs after its defaults (a test can replace the mail sender); new `AccessManagementApiTests` (mail failures, any-case account matching, role changes send no invite, invitations grouped per organisation, remove-member)

**Batch D — SPA structure, done:**
- `src/pages/reports/reportEditor.tsx`: the builder and wizard share `useReportEditorData` (route → report, connection, tables), `<ReportEditorGate>` (error / loading / "you can view but not build" states, one wording) and `useSaveReport` (create-or-update, cache refresh, toast, navigation); `useDebouncedValue` (`src/lib/hooks.ts`) replaces the two hand-rolled debounces
- `src/lib/queries.ts`: query-key factory `qk`, hooks (`useConnection`, `useTables`, `useReport`, `useReports`, `useConnections`, …) and cache-update helpers. Every page now refreshes the same things: deleting a report from its own page now also refreshes the database's detail and the global search (it didn't), the search list refreshes after saves, and access changes refresh connection lists everywhere
- Graph edits are pure functions in `lib/graph.ts` with unit tests (`initialInputs`, `connect`, `disconnect`, `removeNode`, `insertRelated`): the Join placeholder slot is handled in one place, and the builder no longer parses edge ids back with a regex
- The wizard takes its output column names (for the sort step) from `computeColumns` instead of re-deriving the Engine's Summarize naming; `AGG` / `GROUP_BY` constants, `aggNeedsNumber`, `groupColumnName` / `aggColumnName` replace raw `'1'`–`'5'` codes; legacy numeric Extract values map through `EXTRACT_START` / `EXTRACT_END`
- SPA unit tests 14 → 21

**Batch E — housekeeping, done** (the review is complete):
- `errorMessage(e, fallback)` replaces the hand-rolled `e instanceof Error ? e.message : …` (and `ErrorAlert` uses it); the builder's preview drawer uses `ErrorAlert` for database errors too
- One roles table (`ROLES`, `ROLE_ORDER`, `roleMeta`, `roleFromPermissions` in `lib/util.ts`) and a `<RoleTag>` component replace `ROLE_LABELS` / `ROLE_PERM_CLASS` / `ROLE_DESCRIPTIONS`, two local role lists and hard-coded `perm-*` spans
- Dead code: 14 unused icons, `Card`, 5 unused CSS rules, `DbManager.GetTableParents`, `ApiConventions.Forbidden`; helpers used only in their own file are no longer exported; `SESSION_KEY` folded into `qk.session`. `DbType` is now used for connection types (was `string`); `DatabaseInvitation.accessType` is an `AccessType`
- API: `GET /queries/{id}/columns` removed (it ran the whole query; `results?length=0` returns the columns), `QueryDto.isSimpleQuery` removed (a legacy-UI flag nothing reads). `DbManager.GetJoinStructure` is marked legacy-only
- `MarkerType.ArrowClosed` instead of a cast; `describeNode` builds "next/last N days" directly
- ApiTests sign in through `POST /api/v1/auth/login`, so removing the legacy `/Account` pages won't break them; the docs' curl example (which never kept the XSRF cookie) now uses the JSON login and was checked against a running app
- Also: repaired `·` → `Â·` mojibake that a PowerShell edit in Batch D introduced in three SPA files

## Phase 4 — Engine Review (while we have the tests)

- [ ] Ensure `Tests/` still pass after the .NET/JSON upgrades; expand coverage for the node types
- [ ] **Engine bug found in Phase 3:** `FilterOperator.Next24Hours` generates the `Last90Days`-style SQL (`BETWEEN -90 AND -1`) for all three dialects (`Engine/FilterNode.cs`). The SPA leaves "in the next 24 hours" out of its operator list until this is fixed
- [ ] Join-type support: the SPA offers Inner/Left/Right/Full; `Cross` is left out until its semantics are verified (the engine still requires join columns for it)
- [ ] Test matrix against real databases: MSSQL, PostgreSQL, MySQL × (plain + SSH tunnel)
- [ ] Review SQL generation for correctness + injection safety (parameterization, identifier quoting) across all three dialects
- [ ] Performance: review large-table introspection and query preview paging in `Managers/DbManager.cs`
- [ ] Consider a versioned query JSON schema so old saved reports keep working after engine changes

## Phase 5 — Ops, Packaging & Release

- [ ] Update `Dockerfile` to current base images; re-test volume/`/var/lib/querytree` layout, keyfile, and email template copying
- [ ] Update `docs/docker.md` and all `docs/*` guides to match the new UI/stack (`docs/dev.md` and `docs/api.md` already updated in Phase 3)
- [ ] Remove the legacy jQuery/Razor UI (`Web/Views`, `Web/Scripts`, legacy `ApiController`, MVC page controllers, `/legacy` route) once nobody needs the side-by-side comparison
- [ ] Add GitHub Actions release workflow: tag → publish → Docker image → GitHub release notes
- [ ] Migration guide: how existing users upgrade (SQLite db migrations, saved queries, Hangfire jobs, keyfile)
- [ ] LICENSE/COMPLIANCE: re-verify EPPlus license decision; refresh LICENSE text references (LGPLv3 header says GPLv3 in places — reconcile)
- [ ] Add `CONTRIBUTING.md`, update code of conduct if desired, refresh badges in README
- [ ] Security review before 1.0: auth defaults, CSRF, CORS, secrets handling, dependency scan in CI

## Open Decisions (resolve before or during Phase 1/2)

1. ~~Target .NET version~~ **Decided: .NET 10 LTS** (Phase 0).
2. Keep ASP.NET Identity (upgraded) or replace?
3. ~~Cookie-based same-origin auth for the SPA, or token-based API?~~ **Decided: cookie, same-origin** (Phase 2/3).
4. Excel lib: EPPlus licensing vs ClosedXML?
5. ~~Node-graph editor (React Flow) vs simplified wizard for the report builder?~~ **Decided: both** — wizard by default, React Flow builder when `AllowAdvancedQuery` is on (Phase 3).
6. ~~One repo (mono) or split `factory/web-client` into its own repo?~~ **Decided: mono-repo**, SPA in `Web/Client` (Phase 3).
7. ~~Customization admin UI: config-only vs site-admin role vs per-organisation branding?~~ **Decided: config-only for now** (Phase 3).
