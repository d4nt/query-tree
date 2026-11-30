---
title: Target .NET 10 (LTS)
status: implemented
initiative: foundations
created: 2026-11-28
decided: 2026-11-28
---

## Context

The app targeted .NET 6 (end of life). Phase 0 had to choose the target framework for the revival.

## Decision

Target **.NET 10 (LTS)** in every project, the Dockerfile (`dotnet/sdk:10.0` -> `dotnet/aspnet:10.0`)
and CI. It is the only current LTS: .NET 8 reaches end of life in Nov 2026, .NET 10 is supported to
Nov 2028.

## Consequences

Implemented in Phase 1 (all csproj on `net10.0`, `RollForward` stopgap removed).
