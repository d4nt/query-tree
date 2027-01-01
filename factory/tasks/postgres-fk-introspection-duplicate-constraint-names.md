---
title: "PostgreSQL foreign key introspection mixes up same-named constraints on different tables"
status: done
priority: p3
initiative: engine-review
use_case: "Connect a database"
created: 2026-12-08
updated: 2027-01-01
---

## Context

Found in review of PR #43 (`real-database-matrix-plain`). The PostgreSQL branch of `SetDbForeignKeys`
(`Web/Managers/DbManager.cs`) joins `information_schema.REFERENTIAL_CONSTRAINTS` to
`KEY_COLUMN_USAGE` on constraint schema + constraint name only. PostgreSQL constraint names are unique
per table, not per schema, so two foreign keys with the same explicit name on different tables in one
schema cross-join, and a column can be attached to the wrong parent table/column. Same class of bug as
the primary-key lookup fixed in that PR.

## Acceptance criteria

- [x] Foreign key introspection on PostgreSQL is correct when two tables in one schema have foreign keys with the same constraint name (a fix likely needs `pg_constraint` / `pg_attribute`)
- [x] A live-database test (`RealDatabaseMatrixApiTests`) reproduces it and passes after the fix
- [x] MSSQL and MySQL are checked for the same pattern

## Notes

- 2026-12-08: created from the Defence's review of PR #43 (D2).
- 2027-01-01: found already delivered by PR #90 (`DbManager.PostgreSqlForeignKeysSql` reads `pg_constraint`/`pg_attribute`; SQL Server reads `sys.foreign_key_columns`; the MySQL query joins on table name too, so same-named keys on different tables don't cross). `RealDatabaseMatrixApiTests.Tables_ForeignKeys_ResolveToTheDeclaredTable` reproduces the same-name case on PostgreSQL and SQL Server. Closed as bookkeeping.
