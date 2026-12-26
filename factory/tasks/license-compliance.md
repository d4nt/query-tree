---
title: Reconcile licence references and check dependency licences
status: done
branch: task/license-compliance
pr: 97
updated: 2026-12-26
priority: p3
initiative: release
phase: 5
tags: [legal]
created: 2026-11-30
---

## Context

The project is LGPLv3. The old plan noted that some headers say GPLv3. EPPlus has been
removed (Excel export uses DocumentFormat.OpenXml, which is MIT), so the EPPlus licence question
is closed; see `factory/decisions/excel-export-library.md`. npm and NuGet dependency licences
haven't been audited since the stack changed.

## Acceptance criteria

- [x] Every licence reference (README, source headers, `package.json`, csproj metadata) consistently says LGPLv3
- [x] NuGet + npm licence report generated; no licence incompatible with LGPLv3 distribution
- [x] A third-party notices file, if any dependency requires attribution in distributed builds

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 5).
- 2026-12-17: `Snowflake.Data` 6.6.0 added (Snowflake driver, `snowflake-connection-model-driver-introspection-and-api`): Apache-2.0. Its transitive packages, from their nuspecs: Apache-2.0 (AWSSDK.S3, AWSSDK.Core, Apache.Arrow, Google.Cloud.Storage.V1, Google.Apis.*), MIT (Azure.Storage.Blobs, Azure.Storage.Common, Azure.Core, BouncyCastle.Cryptography, Mono.Unix, Newtonsoft.Json, System.IdentityModel.Tokens.Jwt, TimeZoneConverter), BSD-2-Clause (Tomlyn.Signed). All permit distribution with LGPLv3 QueryTree; Apache-2.0 packages that ship a NOTICE need it in the third-party notices file (criterion 3).
- 2026-12-25: first audit. README, `LICENSE` and `Web/QueryTree.csproj` already said LGPL; added `license` to `Web/Client/package.json` and `Engine/Engine.csproj`. `THIRD-PARTY-NOTICES.md` and the procedure in `docs/dev.md` written. (Corrected 2026-12-26: this note said everything was permissive or LGPL except MySql.Data, whose compatibility couldn't be confirmed. That was wrong. The audit missed that `Microsoft.Data.SqlClient.SNI.runtime` is proprietary, left out many transitive packages, didn't read the licence text inside the MySql.Data package, and the notices file wasn't part of any build.)
- 2026-12-26: audit redone after review, on the branch merged with master, from the resolved graph: `QueryTree.deps.json` of a real `dotnet publish` (79 shipped NuGet packages) and the npm lock file (32 runtime packages). `dotnet publish` now ships `LICENSE`, `COPYING`, `THIRD-PARTY-NOTICES.md` (all packages, copyright lines, notices, licence texts) and `licenses/<package>/` with the packages' own licence files. Findings: everything is MIT, Apache-2.0, BSD, ISC, 0BSD, PostgreSQL or LGPL (Hangfire), except two, recorded as reasoned exceptions in `docs/dev.md`:
  - `Microsoft.Data.SqlClient.SNI.runtime` 8.0.0 (native Windows DLLs) is under the Microsoft Software License Terms, not MIT. They allow the object code to be distributed as part of an application.
  - `MySql.Data` 26.10.0 is GPL-2.0-only with the Universal FOSS Exception, whose text is in the package (`LICENSE`, line 418). It names no licences: it covers any "Other FOSS" (OSI-approved or FSF-free, with complete corresponding source) when only interfaces are copied. LGPL-3.0 qualifies, and QueryTree only calls the driver's API.
  - Left for the maintainer: whether that exception holds in a build that also contains the SNI DLLs, which aren't FOSS (`confirm-mysql-data-licence`, rewritten).
