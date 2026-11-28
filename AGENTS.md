# AGENTS.md

## Overview

QueryTree is an open-source (LGPLv3) ad-hoc reporting web application built by D4 Software. It lets users query Microsoft SQL Server, PostgreSQL, or MySQL databases, build reports via a visual node-based query builder, and schedule those reports for email distribution — all without writing code.

## Repository Structure

```
QueryTree.sln          # Visual Studio solution (3 C# projects)
Engine/                # Pure query-execution engine (no web dependencies)
  Query.cs             # Builds a node graph from JSON and executes it
  NodeBase.cs          # Base class for all query nodes
  DataSourceNode.cs    # Base for data-producing nodes
  DataProcessorNode.cs # Base for nodes that transform input (Join/Filter/...)
  DatabaseTableNode.cs # Table source node
  JoinNode.cs, FilterNode.cs, SelectNode.cs, SortNode.cs,
  SummarizeNode.cs, ExtractNode.cs, AppendNode.cs
  Interfaces/          # ITableInfo, IColumnInfo, ICollapsibleQueryNode, IRequireConfiguration
Tests/                 # xUnit tests for the Engine (unit tests, no DB needed)
  *Tests.cs, MockTableInfo.cs
Web/                   # The ASP.NET Core web app ("QueryTree" project)
  Program.cs           # App entry point / DI setup (Identity, Hangfire, DbContext)
  Controllers/         # MVC controllers (Account, Queries, Manage, Team, Invitations, ...)
  Managers/            # Business logic: DbManager (SQL generation & execution),
                       #   SSHProxy (SSH tunneling), PasswordManager (AES encryption),
                       #   ScheduledEmailManager, Excel/ConvertManager (exports),
                       #   HangfireAuthorizationFilter, PermissionMgr
  Models/              # EF Core entities: ApplicationDbContext, DatabaseConnection,
                       #   Query, ScheduleReport, UserDatabaseConnection, Organisation, ...
  Migrations/          # EF Core migrations for the app's own database
  Services/            # Email sending (MailKit) services
  Views/               # Razor views (MVC)
  Scripts/             # Client-side JS (node graph UI: nodes.js, main.js, views.js, ...)
  Styles/              # LESS/CSS sources
  wwwroot/             # Static assets (css, images, fonts, partials)
  EmailTemplates/      # HTML templates for scheduled report emails
  appsettings.json     # Default config (Email, ConnectionStrings, Passwords, Customization)
docs/                  # User guides (docker, scheduling, mail, password-manager, ...)
Dockerfile             # Multi-stage build: dotnet/sdk:6.0 -> dotnet/aspnet:6.0
.circleci/config.yml   # CI: build, test, docker-publish
```

## Technologies

- **Language / runtime**: C# on .NET 6.0 (LTS). ASP.NET Core MVC for the web app.
- **Web stack**: ASP.NET Core 6, ASP.NET Identity (cookie auth, EF stores), Razor views, plain jQuery-style client JS (no SPA framework).
- **Data access**: Entity Framework Core 6 with interchangeable backends — SQLite (default, `querytree.db`) or Microsoft SQL Server — selected via `Customization:DataStore` in appsettings.
- **Database drivers** (for user-connected databases): `System.Data.SqlClient` (MSSQL), `Npgsql` (PostgreSQL), `MySql.Data` (MySQL).
- **SSH tunneling**: `SSH.NET` for connecting to databases over SSH (password or key file).
- **Job scheduling / emails**: Hangfire (with Hangfire.SQLite) + MailKit for scheduled report distribution.
- **Exports**: EPPlus / OpenXml for Excel export.
- **Crypto**: AES-encrypted passwords stored in the app database; key file (`querytree.key`) can be user-supplied for load-balanced deployments.
- **Testing**: xUnit + Microsoft.NET.Test.Sdk, tests live in `Tests/` and target only the `Engine` project.
- **Serialization**: Newtonsoft.Json (the Engine's node-graph JSON uses it directly).
- **CI/CD**: CircleCI (build, test, Docker image push to `d4software/querytree`).

## Key Architectural Concepts

- **Engine is framework-free**: `Engine/` turns a list of JSON node definitions (types: "Data Table", "Join", "Filter", "Sort", "Select", "Summarize", "Extract", "Append") into a typed node graph that generates/executes SQL. It knows about `DatabaseType` (MSSQL/Postgres/MySQL) but not about the web app. `Tests/` covers it with mock table info.
- **Web layer** (`Web/`) handles auth, user/connection management, and exposes the engine via `Managers/DbManager` (introspects user databases, builds the query JSON context) plus Hangfire-backed report scheduling.
- **Configuration**: `Web/appsettings.json`; local overrides via a git-ignored `Web/usersettings.json`. Sections: `Email`, `ConnectionStrings:DefaultConnection`, `Passwords:Keyfile`, `Customization` (SystemName, logo, extra CSS, `AllowAdvancedQuery`, `DataStore`).
- **Pluggable password manager**: implement the .NET interface and register in config (see `docs/password-manager.md`).

## Build / Run / Test

Requires the .NET 6.0 SDK.

```sh
# Run the web app from source (from the Web/ folder)
dotnet run --project ./Web

# Build a release binary
dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist
# Run it: dotnet dist/QueryTree.dll

# Run the test suite
dotnet test ./Tests/Tests.csproj

# Docker (see docs/docker.md)
docker build -t querytree .
```

CI runs `dotnet build ./Web/QueryTree.csproj` and `dotnet test ./Tests/Tests.csproj` in a `mcr.microsoft.com/dotnet/sdk:6.0` container (`.circleci/config.yml`).

## Notes for Contributors

- The default data store is a SQLite file `querytree.db` in the working directory; the Hangfire connection string must retain its trailing `;` (see comment in `appsettings.json`).
- `Web/usersettings.json` is the mechanism for local, non-committed settings overrides.
- `EmailTemplates/` is copied separately in the Docker image and is expected at the app root at runtime.
- Keep `Engine/` free of ASP.NET / EF dependencies — it is consumed standalone by `Tests/`.
- License: LGPLv3 (see `LICENSE`).
