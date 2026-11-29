# QueryTree Revival — Task List

Goal: revive this stale open-source ad-hoc reporting app. Update all dependencies to current LTS versions, modernize the stack, and replace the jQuery-based UI with a React frontend.

Current state (updated as phases complete): **Phase 2 done** — .NET 10 (LTS), EF Core 10.0.15, current ASP.NET Identity, Hangfire 1.8.25, Microsoft.Data.SqlClient 8.0.0, Npgsql 11, MySql.Data 26.10.0, SSH.NET 2026.0.1, MailKit 5, System.Text.Json everywhere, Dapper 2.1.100 pinned, zero vulnerable packages, AES-GCM secret storage, GitHub Actions CI, Docker on dotnet:10.0 images. New versioned JSON API at `/api/v1` (sessions, connections, queries, schedules, orgs) with standardized error envelope, anti-forgery, 26 integration tests in `ApiTests/`, and `docs/api.md`. jQuery MVC views still in place (Phase 3).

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
- Signup / password-change / email-confirmation endpoints (today the SPA can reuse the
  existing `/Account/*` MVC endpoints or we add API wrappers)
- SSH key file upload/list endpoints
- Email template preview endpoint
- OpenAPI/Swagger document (Swashbuckle) for API-first development
- Rate limiting and CORS policy (only needed once the SPA is cross-origin in dev)

## Phase 3 — New React Frontend

- [ ] Choose and scaffold tooling (recommend: Vite + React + TypeScript, or Next.js if SSR is wanted — decide deliberately; keep it a separate `Web/Client/` or new repo folder)
- [ ] Decide UI component library (e.g. shadcn/ui, Mantine, or MUI) and a charting library (Recharts/Chart.js/visx)
- [ ] State/data layer: TanStack Query for server state; React Router for navigation
- [ ] **Port feature by feature** (each with manual test against the old UI):
  - [ ] Auth pages: login, signup, password reset, profile management
  - [ ] Database connections: create/edit/test connection, SSH tunnel fields, key file upload
  - [ ] **Report builder** (the core piece — highest effort):
    - [ ] Table picker + auto-join suggestions UI
    - [ ] Visual node-graph editor (Join/Filter/Sort/Select/Summarize/Extract/Append nodes) — decide: keep the node-graph paradigm and pick a graph-editor lib (React Flow), or simplify to a step wizard; both frontend and `Engine/` JSON contract must stay compatible
    - [ ] Advanced/raw SQL mode (gated by `AllowAdvancedQuery`)
    - [ ] Live results grid with pagination/virtualization for large result sets
    - [ ] Summarize panel (aggregates, grouping)
    - [ ] Chart builder + chart display
  - [ ] Reports list + sharing (invitations) + scheduling UI (cron-like or friendly scheduler, distribution lists)
  - [ ] Teams/organization management + invitations
  - [ ] Customization (logo, system name, extra CSS) admin UI
  - [ ] Report execution history / email preview
- [ ] Accessibility pass (keyboard navigation, ARIA) and basic responsive layout
- [ ] i18n decision: keep English-only for v1 (recommend) or add resource pipeline
- [ ] E2E tests for the critical flows (Playwright): login → connect DB → build report → schedule
- [ ] Serve the built SPA from ASP.NET Core (`wwwroot`) in production; dev via Vite proxy

## Phase 4 — Engine Review (while we have the tests)

- [ ] Ensure `Tests/` still pass after the .NET/JSON upgrades; expand coverage for the node types
- [ ] Test matrix against real databases: MSSQL, PostgreSQL, MySQL × (plain + SSH tunnel)
- [ ] Review SQL generation for correctness + injection safety (parameterization, identifier quoting) across all three dialects
- [ ] Performance: review large-table introspection and query preview paging in `Managers/DbManager.cs`
- [ ] Consider a versioned query JSON schema so old saved reports keep working after engine changes

## Phase 5 — Ops, Packaging & Release

- [ ] Update `Dockerfile` to current base images; re-test volume/`/var/lib/querytree` layout, keyfile, and email template copying
- [ ] Update `docs/docker.md` and all `docs/*` guides to match the new UI/stack
- [ ] Add GitHub Actions release workflow: tag → publish → Docker image → GitHub release notes
- [ ] Migration guide: how existing users upgrade (SQLite db migrations, saved queries, Hangfire jobs, keyfile)
- [ ] LICENSE/COMPLIANCE: re-verify EPPlus license decision; refresh LICENSE text references (LGPLv3 header says GPLv3 in places — reconcile)
- [ ] Add `CONTRIBUTING.md`, update code of conduct if desired, refresh badges in README
- [ ] Security review before 1.0: auth defaults, CSRF, CORS, secrets handling, dependency scan in CI

## Open Decisions (resolve before or during Phase 1/2)

1. ~~Target .NET version~~ **Decided: .NET 10 LTS** (Phase 0).
2. Keep ASP.NET Identity (upgraded) or replace?
3. Cookie-based same-origin auth for the SPA, or token-based API?
4. Excel lib: EPPlus licensing vs ClosedXML?
5. Node-graph editor (React Flow) vs simplified wizard for the report builder?
6. One repo (mono) or split `factory/web-client` into its own repo?
