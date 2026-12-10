---
title: "Replace Hangfire.SQLite storage (every worker gets each job)"
status: todo
priority: p3
initiative: release
phase: 5
created: 2026-12-10
---

## Context

Found by `migration-guide`: Hangfire.SQLite 1.4.2 hands each job to every one of the 20 workers. Emails are now protected by a singleton duplicate guard, but other jobs still run once per worker.

## Acceptance criteria

- [ ] A recurring job runs once per fire with the chosen storage (test)
- [ ] Existing installs' stored Hangfire jobs keep working (see `migration-guide`)

## Notes

- 2026-12-10: created.
