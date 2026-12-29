---
title: "Decide whether MySql.Data can ship in the same build as Microsoft's proprietary SNI DLLs"
status: todo
priority: p3
initiative: release
tags: [legal]
decisions: [mysql-data-and-the-proprietary-sni-dlls-in-one-build]
created: 2026-12-25
updated: 2026-12-29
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

Options:

- Accept it as aggregation and record why.
- Leave the SNI DLLs out of builds. Linux and macOS don't use them, so the Docker image loses nothing.
  On Windows, SqlClient would need its managed networking switch
  (`Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows`), to be tested with Windows authentication.
- Replace MySql.Data with the MIT-licensed MySqlConnector (supersedes `keep-mysql-data`).

## Acceptance criteria

- [ ] The maintainer's choice is recorded as a decision in `factory/decisions/` (superseding `keep-mysql-data` if the driver changes)
- [ ] `THIRD-PARTY-NOTICES.md` and `docs/dev.md` (*Dependency licences*) state the outcome
- [ ] If the choice needs a code or build change: a task for it exists

## Notes

- 2026-12-25: created, to find out whether the FOSS exception covers LGPL-3.0.
- 2026-12-26: that is answered (it does; done in `license-compliance`, PR #97). Rewritten to the remaining question.
- 2026-12-29: needs the maintainer's legal call; opened decision `mysql-data-and-the-proprietary-sni-dlls-in-one-build` with a recommendation. Task stays todo.
