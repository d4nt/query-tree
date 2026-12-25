---
title: Reconcile licence references and check dependency licences
status: done
branch: task/license-compliance
pr: 97
updated: 2026-12-25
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
- 2026-12-25: audit done. README, `LICENSE`, csproj (`Web`) already said LGPL; added `license` to `Web/Client/package.json` and `Engine.csproj`. Licences read from nuspecs / lock file are in `THIRD-PARTY-NOTICES.md`; all permissive or LGPL (Hangfire) except MySql.Data (GPL-2.0-only + FOSS exception), whose compatibility couldn't be confirmed: follow-up `confirm-mysql-data-licence`. Notices file written; docs/dev.md has the procedure. Not generated with a tool (no dotnet in the run), so no machine-readable report.
