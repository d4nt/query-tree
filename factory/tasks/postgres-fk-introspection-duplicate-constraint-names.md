---
title: "PostgreSQL foreign key introspection mixes up same-named constraints on different tables"
status: todo
priority: p3
initiative: engine-review
use_case: "Connect a database"
created: 2026-12-08
---

## Context

Found in review of PR #43 (`real-database-matrix-plain`). The PostgreSQL branch of `SetDbForeignKeys`
(`Web/Managers/DbManager.cs`) joins `information_schema.REFERENTIAL_CONSTRAINTS` to
`KEY_COLUMN_USAGE` on constraint schema + constraint name only. PostgreSQL constraint names are unique
per table, not per schema, so two foreign keys with the same explicit name on different tables in one
schema cross-join, and a column can be attached to the wrong parent table/column. Same class of bug as
the primary-key lookup fixed in that PR.

## Acceptance criteria

- [ ] Foreign key introspection on PostgreSQL is correct when two tables in one schema have foreign keys with the same constraint name (a fix likely needs `pg_constraint` / `pg_attribute`)
- [ ] A live-database test (`RealDatabaseMatrixApiTests`) reproduces it and passes after the fix
- [ ] MSSQL and MySQL are checked for the same pattern

## Notes

- 2026-12-08: created from the Defence's review of PR #43 (D2).
