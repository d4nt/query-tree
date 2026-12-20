---
title: Publish an OpenAPI document for /api/v1
status: done
priority: p3
initiative: api
phase: 2
tags: [api, docs]
branch: task/openapi-document
pr: 76
created: 2026-11-30
updated: 2026-12-20
---

## Context

Left over from Phase 2. `docs/api.md` is the current, hand-written description of `/api/v1`.
An OpenAPI document (generated at build time, e.g. `Microsoft.AspNetCore.OpenApi` on .NET 10,
or Swashbuckle) would let people generate clients and would catch drift between the docs and
the controllers. The API conventions (error envelope, camelCase, enum names only, anti-forgery
header) must be described in it, not just the happy-path shapes.

## Acceptance criteria

- [x] An OpenAPI 3 document is served in Development (and optionally written at build time)
- [x] Every `/api/v1` action appears with request/response schemas and the error envelope
- [x] The `X-XSRF-TOKEN` requirement on mutations is documented in the spec
- [x] An ApiTest asserts the document is served and lists every v1 controller route
- [x] `docs/api.md` links to it (and says which one is authoritative)

## Notes

- 2026-11-30: migrated from the old `factory/tasks.md` plan (Phase 2, deferred items).
- 2026-12-19: started on branch `task/openapi-document`.
- 2026-12-19: done. `Microsoft.AspNetCore.OpenApi` 10.0.16 generates an OpenAPI 3.1 document at
  `/api/v1/openapi.json`, mapped in Development or with `OpenApi:Enabled=true`, anonymous like
  `/settings` (new row in `AuthorisationMatrixApiTests.Matrix`). `Web/Api/ApiOpenApi.cs` adds the
  conventions with transformers: the `ErrorEnvelope`/`ErrorBody` schema on every error status
  (400/401/404/429/500 from the plumbing, others per action with `[ApiErrors]`), the `cookie` and
  `antiforgery` (`X-XSRF-TOKEN`) security schemes, JSON-only media types, accepted names for
  enumeration strings (`[ApiEnum]`), the multipart SSH key upload (`[ApiFileUpload]`), and XML doc
  comments as summaries (`GenerateDocumentationFile`). Every action declares its success shape with
  `[ProducesResponseType]`; the anonymous response objects (antiforgery token, settings, `emailSent`,
  SSH keys) became DTO records with the same JSON. Not written at build time (optional; it would run
  the app, and its migrations, during the build).
- 2026-12-19: found while checking responses against the document: errors returned by actions carry
  `"details": null`, while middleware errors omit it; the schema and docs/api.md now say "absent or
  null". `SecretsApiTests` skips the property-name check for the document (it names `password`
  fields by design) but still checks it for secret values.
- 2026-12-20: answered Defence D1: docs/api.md now says only routes and request shapes come from the code; success shapes and extra error statuses come from `[ProducesResponseType]` / `[ApiErrors]`.
