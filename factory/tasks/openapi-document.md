---
title: Publish an OpenAPI document for /api/v1
status: in-progress
priority: p3
initiative: api
phase: 2
tags: [api, docs]
branch: task/openapi-document
created: 2026-11-30
updated: 2026-12-19
---

## Context

Left over from Phase 2. `docs/api.md` is the current, hand-written description of `/api/v1`.
An OpenAPI document (generated at build time, e.g. `Microsoft.AspNetCore.OpenApi` on .NET 10,
or Swashbuckle) would let people generate clients and would catch drift between the docs and
the controllers. The API conventions (error envelope, camelCase, enum names only, anti-forgery
header) must be described in it, not just the happy-path shapes.

## Acceptance criteria

- [ ] An OpenAPI 3 document is served in Development (and optionally written at build time)
- [ ] Every `/api/v1` action appears with request/response schemas and the error envelope
- [ ] The `X-XSRF-TOKEN` requirement on mutations is documented in the spec
- [ ] An ApiTest asserts the document is served and lists every v1 controller route
- [ ] `docs/api.md` links to it (and says which one is authoritative)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 2, deferred items).
- 2026-12-19: started on branch `task/openapi-document`.
