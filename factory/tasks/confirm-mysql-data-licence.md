---
title: "Replace MySql.Data with MySqlConnector"
status: in-progress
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

- [ ] `Web/QueryTree.csproj` references MySqlConnector, and no code or published build contains MySql.Data
- [ ] Existing MySQL connections keep working without being edited: same TLS behaviour (`SslMode` Preferred),
      timeouts, and useful **Test connection** errors
- [ ] The MySQL part of the live database matrix passes, direct and through the SSH bastion (password and key)
- [ ] Differences in returned types are checked (booleans, dates and times, zero dates, GUIDs, decimals,
      unsigned numbers) in results, Excel export and scheduled email; any visible change is in `docs/upgrading.md`
- [ ] `THIRD-PARTY-NOTICES.md`, `licenses/`, `docs/dev.md` (*Dependency licences*) and `AGENTS.md` describe the
      new driver, and no longer say the MySql.Data question is under review

## Notes

- 2026-12-25: created, to find out whether the FOSS exception covers LGPL-3.0.
- 2026-12-26: that is answered (it does; done in `license-compliance`, PR #97). Rewritten to the remaining question.
- 2026-12-29: needs the maintainer's legal call; opened decision `mysql-data-and-the-proprietary-sni-dlls-in-one-build` with a recommendation. Task stays todo.
- 2026-12-29: `mysql-data-and-the-proprietary-sni-dlls-in-one-build` decided (option 3: switch to
  MySqlConnector; supersedes `keep-mysql-data`). Rewritten as the driver switch. Ready to start.
- 2026-12-31: started.
