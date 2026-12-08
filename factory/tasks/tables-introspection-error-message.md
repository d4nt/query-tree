---
title: "Tables endpoint reports 'could not connect' when schema introspection fails"
status: todo
priority: p3
initiative: engine-review
use_case: "Connect a database"
created: 2026-12-08
---

## Context

Found while running the real-database matrix (`real-database-matrix-plain`). `DbManager.GetDbModel`
returns null for *any* exception, and `GET /api/v1/connections/{id}/tables` then answers
`502 upstream_error` with "Could not connect to the database to read its tables." When the
connection is fine but reading the schema fails (the introspection bug fixed in that task: a primary
key constraint name reused in another schema threw `ArgumentException: An item with the same key has
already been added` from `SetDbForeignKeys`), the message sends the user to check host, port and
password, while `/connections/test` and `/status` both say the connection is OK. The real cause is
only in the server log.

## Acceptance criteria

- [ ] When the connection opens but reading the schema fails, `/tables` says so ("connected, but could
      not read the database's tables: …") instead of "could not connect"; an unreachable database keeps
      today's message
- [ ] No internal exception text that could leak secrets is returned (provider error text is already
      returned by `/connections/test`, so the same level of detail is fine)
- [ ] An ApiTests case covers both messages (a `DbManager` test double can throw during introspection)

## Notes

- 2026-12-08: created from the real-database matrix run.
