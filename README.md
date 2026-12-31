[![CI](https://github.com/d4nt/query-tree/actions/workflows/ci.yml/badge.svg)](https://github.com/d4nt/query-tree/actions/workflows/ci.yml)
[![License: LGPL v3](https://img.shields.io/badge/license-LGPL%20v3-blue.svg)](LICENSE)

# QueryTree

QueryTree is an open-source, ad-hoc reporting tool for Microsoft SQL Server, PostgreSQL,
MySQL and Snowflake databases. People who don't write SQL can explore a database, build reports and charts,
and have those reports emailed to a distribution list on a schedule.

![A QueryTree report with a bar chart of monthly revenue](docs/images/report-chart.png)

## Features

- **Two ways to build a report.** A step-by-step **guided wizard** (table → columns → filter,
  summarise and sort → review) with live row counts at every step, and a **visual node builder**
  for joins, appends, multi-step filters and charts.
- **Charts.** Bar, line, area, scatter and pie charts and box plots, shown on the report page and in the builder preview.
- **Scheduled emails.** Daily, weekly or monthly, with the full results attached as an Excel file.
- **Excel export** of any report's results.
- **Teams and per-database access.** Each organisation has its members and databases. Every
  database has its own access list, with three roles: Viewer, Builder and Admin.
- **Related tables found for you.** Foreign keys (and `<table>_id` naming) are used to suggest
  joins, in both directions.
- **Snowflake.** Connect by account identifier with a password or a key pair
  ([Connecting Snowflake](docs/snowflake.md)).
- **SSH tunnels.** Connect to databases over SSH with a password or a key file.
- **Encrypted credentials.** Database and SSH passwords are stored AES-GCM encrypted in
  QueryTree's own database, with a key file you can supply yourself (for load-balanced setups).
- **Your own branding.** Change the system name and logo, and add your own CSS.
- **SQLite or SQL Server** for QueryTree's own data (users, connections, reports). Use SQL Server
  for production and enterprise installs, and choose it from the start; see
  [Customizing](docs/customizing.md#the-customization-section).

## Quick start

### Try it with Docker Compose

The compose file starts QueryTree with a sample PostgreSQL database (customers, products,
orders), plus MySQL, SQL Server and MailHog to catch outgoing email:

```sh
git clone https://github.com/d4nt/query-tree.git
cd query-tree
docker compose up -d --build
```

Then open <http://localhost:54182>, create an account and connect a database:
host `postgres`, port `5432`, database, user and password all `querytree`.
Sent emails show up in MailHog at <http://localhost:8025>.

### Run from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and
[Node.js](https://nodejs.org/) 22.18 or later (24 recommended).

```sh
cd Web/Client && npm install && npm run build:deploy && cd ../..
dotnet run --project ./Web
```

Open the URL it prints (<http://localhost:54182> by default). For day-to-day development (the
Vite dev server with hot reload, tests, the compose environment), see the
[development guide](docs/dev.md).

### Build a release

```sh
cd Web/Client && npm ci && npm run build:deploy && cd ../..
dotnet publish -c Release ./Web/QueryTree.csproj -o ./dist
cd dist && dotnet QueryTree.dll     # run from the publish folder; needs the ASP.NET Core 10 runtime
```

In production, run QueryTree behind a reverse proxy such as
[nginx](https://learn.microsoft.com/aspnet/core/host-and-deploy/linux-nginx) or
[IIS](https://learn.microsoft.com/aspnet/core/host-and-deploy/iis/). For scheduled emails,
configure a mail server (see [Scheduling reports](docs/scheduling.md)).
To run it in a container, see [Docker](docs/docker.md).
Upgrading an install of the older QueryTree (the jQuery UI on .NET Core / .NET 6)? See
[Upgrading](docs/upgrading.md): your database upgrades itself, but keep your key file.

## A quick tour

**1. Create an account.** Signing up creates an organisation (your team's workspace). People
you invite later join it.

![The sign-up page](docs/images/register.png)

**2. Connect a database.** A new workspace has no databases yet. Connect one yourself, or invite
a colleague who knows the connection details.

![My databases, before any database is connected](docs/images/home-empty.png)

Choose SQL Server, PostgreSQL, MySQL or Snowflake. For the first three, enter the server details (or
route the connection through an SSH server) and click **Test connection** before saving. Over
SSH, the test shows the server's host key fingerprint: check it and choose **Trust this key**, so
QueryTree accepts no other ([SSH host keys](docs/security.md#ssh-host-keys)). For
Snowflake, enter the account identifier, warehouse, database and schema, and sign in with a
password or a key pair ([Connecting Snowflake](docs/snowflake.md)). Use a read-only database login: QueryTree only ever reads.

![The new database connection form, after a successful connection test](docs/images/new-connection.png)

**3. Build a report with the guided wizard.** Pick a starting table, and QueryTree offers the
related tables it can join. Then choose the columns.

![Wizard step 1: choose a starting table and related tables](docs/images/wizard-table.png)

Add filters, group and total the rows, and sort them. The row count at the top updates as you go.

![Wizard step 3: a filter, a summary by country and a sort](docs/images/wizard-filter-summarise.png)

**4. Or use the visual builder** for anything more involved: drag tables, joins, filters,
summaries and charts onto the canvas and connect them. Every node shows its own settings and the
SQL it generates, and you can preview the results of any node.

![The visual node builder with a join, filter, summary and bar chart](docs/images/builder.png)

**5. Schedule it.** Any report can be emailed daily, weekly or monthly to a list of people, with
the results attached as an Excel file.

![The schedule and email dialog](docs/images/schedule.png)

**6. Share it.** Each database has its own list of people and their roles. Invite colleagues by
email from the database's **Users** tab or from **My team**.

![The Users tab of a database connection](docs/images/connection-users.png)

## Guides

- [Building reports](docs/reports.md): the guided wizard, the report page and Excel export
- [The visual node builder](docs/advanced.md)
- [Auto-join and the database model](docs/autojoin.md)
- [Connecting Snowflake](docs/snowflake.md)
- [Scheduling reports](docs/scheduling.md)
- [Sharing databases and reports](docs/sharing.md)
- [Team management](docs/teams.md)
- [Configuring email](docs/mail.md)
- [Customizing QueryTree](docs/customizing.md)
- [Running with Docker](docs/docker.md)
- [Upgrading from an older QueryTree](docs/upgrading.md)
- [Building a password manager](docs/password-manager.md)
- [Development guide](docs/dev.md) and [JSON API](docs/api.md)
- [Contributing](CONTRIBUTING.md) and [security policy](SECURITY.md)

## License

Copyright (C) 2012-2019 D4 Software Ltd  
Copyright (C) 2020-2026 Daniel Thompson  
and other QueryTree contributors

QueryTree is free software: you can redistribute it and/or modify it under the terms of the
GNU Lesser General Public License as published by the Free Software Foundation, either version 3
of the License, or (at your option) any later version. See [LICENSE](LICENSE), and [COPYING](COPYING)
for the GNU General Public License version 3 that it builds on.

QueryTree is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without
even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU
Lesser General Public License for more details.

Third-party packages keep their own licenses (see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)). The Snowflake driver,
[Snowflake.Data](https://github.com/snowflakedb/snowflake-connector-net), is licensed under
Apache-2.0, which allows it to be distributed with QueryTree.
