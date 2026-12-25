---
title: "Confirm MySql.Data licence is compatible with LGPLv3 distribution"
status: todo
priority: p3
initiative: release
created: 2026-12-25
---

## Context

MySql.Data 26.10 (Oracle) is `GPL-2.0-only WITH Universal-FOSS-exception-1.0`. GPL-2.0-only is
not compatible with LGPL-3.0 on its own; the FOSS exception permits combining with software under
the licences it lists. The exception's list of licences couldn't be fetched in the audit run (spdx.org
blocked), so whether LGPL-3.0 is on it is unconfirmed. If it isn't, the options are the MIT-licensed
MySqlConnector (see `factory/decisions/keep-mysql-data.md`) or a decision to accept the risk. Found by
`license-compliance`.

## Acceptance criteria

- [ ] Read the Universal FOSS Exception text and record whether LGPL-3.0 is covered
- [ ] If not covered: open a decision on switching to MySqlConnector (supersedes `keep-mysql-data`)
- [ ] `THIRD-PARTY-NOTICES.md` (Open point) updated with the outcome

## Notes

- 2026-12-25: created.
