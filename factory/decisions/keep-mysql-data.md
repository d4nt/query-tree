---
title: Keep MySql.Data rather than switching to MySqlConnector
status: implemented
initiative: foundations
created: 2026-11-28
decided: 2026-11-28
---

## Context

MySqlConnector is a lighter, MIT-licensed alternative to Oracle's MySql.Data driver.

## Decision

**Keep MySql.Data** (upgraded to 26.10.0). No API churn: `DbManager` already uses the ADO.NET
abstractions both drivers implement.

## Consequences

Revisit if the real-database test matrix (`real-database-test-matrix`) shows driver problems.
