---
title: "Escape the pie chart tooltip text in ChartView"
status: in-progress
branch: task/escape-the-pie-chart-tooltip-text-in-chartview
priority: p2
initiative: release
phase: 6
created: 2026-12-28
---

## Context

Found by reading code during `more-chart-types` (not reproduced): the pie chart tooltip formatter in `Web/Client/src/components/results/ChartView.tsx` puts the slice name into HTML without escaping it, so text from a user database could inject markup into the report page. The new scatter tooltip escapes; reuse that helper.

## Acceptance criteria

- [ ] Reproduce with a slice name such as `<img src=x onerror=alert(1)>`
- [ ] Pie (and any other) tooltip escapes all database-derived text; unit or e2e test covers it

## Notes

- 2026-12-28: created.
