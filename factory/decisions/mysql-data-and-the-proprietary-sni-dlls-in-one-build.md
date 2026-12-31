---
title: "MySql.Data and the proprietary SNI DLLs in one build"
status: implemented
tasks: [confirm-mysql-data-licence]
supersedes: [keep-mysql-data]
created: 2026-12-29
decided: 2026-12-29
---

## Context

Oracle's Universal FOSS Exception covers QueryTree itself (LGPL-3.0, public source; settled in
`license-compliance`). It grants nothing for distribution "in conjunction with software other than
Other FOSS". Every build also ships `Microsoft.Data.SqlClient.SNI.runtime`: three native Windows DLLs
under Microsoft's proprietary licence. MySql.Data and those DLLs never call each other, so this may be
"mere aggregation" (GPL v2 section 2), but both load into one application on Windows. This is a legal
judgement for the maintainer; the code can't settle it. See `THIRD-PARTY-NOTICES.md`.

## Options

1. **Accept as aggregation and record why.** No code change, no risk to Windows authentication.
   Leaves a residual legal question (not legal advice).
2. **Leave the SNI DLLs out of builds.** Docker (Linux) loses nothing. Windows SqlClient needs
   `Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows`, to be tested with Windows
   authentication. Removes the question, costs a build change and test effort.
3. **Replace MySql.Data with MIT-licensed MySqlConnector** (supersedes `keep-mysql-data`). Removes the
   GPL/exception question entirely. Costs driver migration and re-running the MySQL live matrix.

## Recommendation

Option 3 if you want the question gone for good (the code already uses ADO.NET abstractions, so the
change should be small); otherwise option 1 with the reasoning recorded. Option 2 is the weakest: it
adds Windows risk to avoid a question option 3 removes more cleanly.

## Decision

**Option 3: replace MySql.Data with the MIT-licensed MySqlConnector.** Chosen by the maintainer on
2026-12-29, following the recommendation: it removes the GPL and FOSS exception question from future
builds instead of relying on a legal judgement.

## Consequences

Supersedes `keep-mysql-data`. Builds keep shipping MySql.Data until `confirm-mysql-data-licence`, now the
driver switch, is done. The two drivers can differ in defaults, error messages and the .NET types they
return, so the MySQL part of the live database matrix must pass, direct and through SSH. Versions already
released are unchanged.

Implemented on 2026-12-31 by `confirm-mysql-data-licence`.
