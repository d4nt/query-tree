# Third-party notices

QueryTree is licensed under the LGPL v3 or later ([LICENSE](LICENSE)). It uses the packages below,
each under its own licence. Licences were read from each package's nuspec / `package.json`
(audit of 2026-12-25; repeat it when dependencies change: `docs/dev.md`, *Dependency licences*).

## NuGet (server)

| Package | Licence |
| --- | --- |
| Hangfire (Core, SqlServer, AspNetCore) 1.8 | LGPL-3.0 (Hangfire OÜ) |
| Hangfire.SQLite 1.4 | Apache-2.0 |
| Dapper 2.1 | Apache-2.0 |
| Snowflake.Data 6.6 and its Apache-2.0 dependencies (AWSSDK.S3, AWSSDK.Core, Apache.Arrow, Google.Cloud.Storage.V1, Google.Apis.*) | Apache-2.0 |
| Azure.Storage.Blobs / .Common, Azure.Core, BouncyCastle.Cryptography, Mono.Unix, Newtonsoft.Json, System.IdentityModel.Tokens.Jwt, TimeZoneConverter | MIT |
| Tomlyn.Signed | BSD-2-Clause |
| MailKit 5.1, SSH.NET 2026.0, DocumentFormat.OpenXml 3.5, Microsoft.Data.SqlClient 8.0 | MIT |
| Microsoft.* (ASP.NET Core, EF Core, Identity, OpenApi, Bcl.Cryptography) | MIT |
| Npgsql 11.0 | PostgreSQL licence (permissive) |
| MySql.Data 26.10 | GPL-2.0-only WITH Universal-FOSS-exception-1.0 (Oracle) |

Apache-2.0 packages are redistributed unmodified; their licence texts and any `NOTICE` files
ship inside the packages (the `.nupkg` files, restored by `dotnet restore`). Test-only packages
(xunit, coverlet, Microsoft.NET.Test.Sdk) are not distributed.

## npm (browser app, bundled into `wwwroot`)

Runtime dependencies end up in the built SPA: React, React DOM, React Router, TanStack Query
and React Flow (`@xyflow/react`) (MIT); Apache ECharts (Apache-2.0), with its dependency
zrender (BSD-3-Clause); d3-ease (BSD-3-Clause); tslib (0BSD).

The full lock file resolves to MIT (51), Apache-2.0 (26, TypeScript native previews, Playwright,
ECharts), ISC (9), BSD-3-Clause (3), MPL-2.0 (12, `lightningcss`, a build-time tool only; not
distributed) and 0BSD (1). No GPL-only or proprietary packages. Build tools (Vite, TypeScript,
Playwright) are not distributed.

## Open point

MySql.Data is GPL-2.0-only with Oracle's Universal FOSS exception. Whether LGPL-3.0 is one of
the licences that exception covers could not be confirmed from this audit environment; see
`factory/tasks/confirm-mysql-data-licence.md`.
