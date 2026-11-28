# Development Guide

How to build, run, and test QueryTree locally.

## Prerequisites

- **.NET SDK 6.0 or newer**. The solution currently targets `net6.0` (Phase 0 stopgap); each project sets `RollForward=Major`, so it builds and runs fine on a .NET 8/9/10 SDK. Phase 1 retargets the solution to **.NET 10 (LTS)** — that is the decided target.
- Docker (optional) for the full dev environment with databases and a mail server.

## Quick start (from source)

```sh
# Run the web app (listens on http://localhost:54182 by default)
dotnet run --project ./Web

# Run the test suite
dotnet test ./Tests/Tests.csproj

# Test suite with coverage (coverlet)
dotnet test ./Tests/Tests.csproj --collect:"XPlat Code Coverage"
# -> Tests/TestResults/**/coverage.cobertura.xml

# Publish a release build
dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist
```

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
| PostgreSQL   | localhost:5432   | `querytree` / `querytree` |
| MySQL        | localhost:3306   | `querytree` / `querytree` |

Use these servers in the "Connect Database" page to exercise all three
dialects, and check MailHog for outgoing report emails.

## Local settings overrides

Copy `Web/appsettings.json` to `Web/usersettings.json` and change what you
need — `usersettings.json` overrides `appsettings.json` and is git-ignored.
Useful development tweaks:

```json
{
  "Customization": { "AllowAdvancedQuery": true },
  "Email": { "SmtpHost": "localhost", "SmtpPort": 1025, "UseSSL": false, "UseAuthentication": false }
}
```

## Test baseline (Phase 0)

- 17 xUnit tests in `Tests/` (Engine only — the Web project has no tests yet).
- Baseline Engine line coverage: **~44.7%** (cobertura, `coverlet.collector`).
- Coverage is collected in CI and uploaded as a `coverage` artifact
  (`.github/workflows/ci.yml`).

## CI

GitHub Actions (`.github/workflows/ci.yml`) replaces the retired CircleCI config:

- `build` — restore + build `Web/QueryTree.csproj`
- `test` — `dotnet test` with coverage artifact
- `docker` — image build on pushes to the default branch (not pushed to a registry yet)

## Roadmap

See `factory/tasks.md` for the full revival plan and `AGENTS.md` for an
overview of the codebase.
