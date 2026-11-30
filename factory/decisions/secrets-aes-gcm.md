---
title: Store secrets with AES-GCM, keep reading legacy AES-CBC
status: implemented
initiative: foundations
created: 2026-11-28
decided: 2026-11-28
---

## Context

`Managers/PasswordManager.cs` used AES-CBC with a random IV and a 128-bit key file: unauthenticated,
so ciphertexts were malleable.

## Decision

**AES-GCM (AEAD)** with a 4-byte version tag (v1: `00 00 00 01 || nonce(12) || ciphertext || tag(16)`).
New key files are 256-bit; existing 128-bit key files keep working (no key migration). Legacy CBC
blobs still decrypt, and any secret saved again is upgraded to v1.

## Consequences

Upgrading installs need their existing keyfile (covered by the `migration-guide` task).
