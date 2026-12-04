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
| `Web/Views`, `Web/Scripts` | Legacy jQuery/Razor UI, kept for side-by-side comparison until it is removed | `/legacy/…` |
| `Web/Controllers/AccountController` | MVC sign-in form (still used by the API tests and curl examples) | `/Account/…` |

In production the SPA's build output lives in `Web/wwwroot/` (`index.html` + hashed
`assets/`) and ASP.NET Core serves it, falling back to `index.html` for client routes.
Signed-out browsers are redirected to the SPA's `/login`.

## Quick start (from source)

Two terminals:

```sh
# 1) backend — http://localhost:54182
dotnet run --project ./Web

# 2) frontend — http://localhost:5173 (hot reload; proxies /api, /Account, /legacy… to :54182)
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

The visual node builder is behind `Customization:AllowAdvancedQuery` (default `false`);
see *Local settings overrides* below to switch it on.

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
| MySQL        | localhost:3306   | `querytree` / `querytree` |

The PostgreSQL container loads a small **sample sales schema** on first start
(`docker/seed/postgres/01-sample-sales.sql`: `customers`, `products`, `orders`,
`order_items` with foreign keys and deterministic data). It's what the E2E tests
build reports on and a quick way to try the builders. The seed only runs when the
`postgres-data` volume is created — `docker compose down -v` to re-seed.

Check MailHog for invitation, password-reset and scheduled-report emails
(the report page's "Send test email to me" sends one immediately).

## Local settings overrides

Put local overrides in `Web/usersettings.json` (git-ignored). It's read after
`appsettings*.json`, so it only needs the settings you change; environment
variables (`__` between levels) and command-line arguments still win over it.
Useful development tweaks (MailHog from `docker compose`):

```json
{
  "Customization": { "AllowAdvancedQuery": true },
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

## CI

GitHub Actions (`.github/workflows/ci.yml`):

- `build` — restore + build `Web/QueryTree.csproj`
- `test` — Engine + API test suites with coverage artifact
- `dependency-scan` — `dotnet list package --vulnerable --include-transitive --format json` (checked by `.github/scripts/check-nuget-vulns.sh`) and `npm audit`; fails on High/Critical advisories. Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm, Actions and Docker
- `client` — SPA type-check, unit tests, production build
- `e2e` — Playwright critical flows against a seeded PostgreSQL service
- `docker` — image build on pushes to the default branch (the Dockerfile builds the SPA in a Node stage)

## Roadmap

See `factory/README.md` for the remaining work and decisions, and `AGENTS.md` for an
overview of the codebase.
