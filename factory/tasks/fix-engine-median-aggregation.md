---
title: "Fix Engine Median aggregation"
status: todo
priority: p2
initiative: engine-review
phase: 4
decisions: [what-should-the-median-aggregation-do]
created: 2026-12-06
---

## Context

Split from `fix-engine-sql-problems-found-by-the-coverage-tests`. "Median" is computed as `AVG`
(`Engine/SummarizeNode.cs` `GetAggStr`). What to do instead is the open decision
`what-should-the-median-aggregation-do`.

## Acceptance criteria

- [ ] Median no longer computed as `AVG` (removed, renamed or really computed, per the decision), with tests
- [ ] SPA (`Web/Client/src/lib/graph.ts` and the Summarize UI) matches the engine

## Notes

- 2026-12-06: created by splitting the engine SQL problems task.
