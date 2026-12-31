---
title: "Replace MySql.Data with MySqlConnector"
status: done
pr: 119
priority: p3
initiative: release
tags: [legal, database]
decisions: [mysql-data-and-the-proprietary-sni-dlls-in-one-build]
branch: task/confirm-mysql-data-licence
created: 2026-12-25
updated: 2026-12-31
---

## Context

Found by `license-compliance`, which settled the first question: Oracle's Universal FOSS Exception
covers QueryTree itself. LGPL-3.0 is OSI-approved and FSF-free, the complete source is public, and
only the driver's interfaces are used (`THIRD-PARTY-NOTICES.md`, *Packages with special terms*).

What is left: the exception grants nothing "for use or distribution of the Software in conjunction
with software other than Other FOSS". Every build also contains
`Microsoft.Data.SqlClient.SNI.runtime`, three native Windows DLLs under the proprietary Microsoft
Software License Terms. MySql.Data and those DLLs never call each other, so shipping both may be
"mere aggregation" under GPL v2 section 2, but both are loaded by the same application on Windows.
This is a legal judgement for the maintainer, not something the code can settle.

The maintainer chose to replace MySql.Data with the MIT-licensed MySqlConnector (`mysql-data-and-the-proprietary-sni-dlls-in-one-build`).
This task does that. MySql.Data is used in `Web/Managers/DbManager.cs` (connection, connection string,
`MySqlException`), `Web/Managers/SSHProxyCredentials.cs` (a `using`), `ApiTests/SqlInjectionApiTests.cs` and
`ApiTests/RealDatabaseMatrixApiTests.Nodes.cs`.

## Acceptance criteria

- [x] `Web/QueryTree.csproj` references MySqlConnector, and no code or published build contains MySql.Data
- [x] Existing MySQL connections keep working without being edited: same TLS behaviour (`SslMode` Preferred),
      timeouts, and useful **Test connection** errors
- [x] The MySQL part of the live database matrix passes, direct and through the SSH bastion (password and key)
- [x] Differences in returned types are checked (booleans, dates and times, zero dates, GUIDs, decimals,
      unsigned numbers) in results, Excel export and scheduled email; any visible change is in `docs/upgrading.md`
- [x] `THIRD-PARTY-NOTICES.md`, `licenses/`, `docs/dev.md` (*Dependency licences*) and `AGENTS.md` describe the
      new driver, and no longer say the MySql.Data question is under review

## Notes

- 2026-12-25: created, to find out whether the FOSS exception covers LGPL-3.0.
- 2026-12-26: that is answered (it does; done in `license-compliance`, PR #97). Rewritten to the remaining question.
- 2026-12-29: needs the maintainer's legal call; opened decision `mysql-data-and-the-proprietary-sni-dlls-in-one-build` with a recommendation. Task stays todo.
- 2026-12-29: `mysql-data-and-the-proprietary-sni-dlls-in-one-build` decided (option 3: switch to
  MySqlConnector; supersedes `keep-mysql-data`). Rewritten as the driver switch. Ready to start.
- 2026-12-31: started.
- 2026-12-31: done with MySqlConnector 3.1.0. Both drivers were run side by side on MySQL 8.4. Differences found:
  - By default one CHAR(36) value that isn't a GUID, or one date like `2024-00-00`, fails the whole report:
    CHAR(36) is now read as text, and dates as `MySqlDateTime`, converted in `DbManager.ResultValue`.
  - The driver ignores the server's NO_BACKSLASH_ESCAPES, so a filter value with a backslash matched nothing (no
    injection: quotes are doubled). QueryTree removes that mode from its own session when it connects.
  - `TIMESTAMP` loses its `Z`, `YEAR` is typed as YEAR: `docs/upgrading.md`. Booleans, decimals, unsigned numbers,
    BIT, TIME and binary are the same.
  - Live matrix: MySQL 8.4 direct and through SSH (password and key) passed, and direct on a server with no TLS and
    NO_BACKSLASH_ESCAPES. The bastion ran from an equivalent Ubuntu image, as Alpine's package site was blocked.
    MariaDB 11 fails only the box plot test, as it did with MySql.Data (`1.00` for `1`).
  - Not tested: MySQL 5.7, servers limited to TLS 1.0/1.1, an actual scheduled email from MySQL (it attaches the same
    Excel file, which was tested).
