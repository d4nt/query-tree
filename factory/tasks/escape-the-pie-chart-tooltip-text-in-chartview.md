---
title: "Escape the pie chart tooltip text in ChartView"
status: done
pr: 106
branch: task/escape-the-pie-chart-tooltip-text-in-chartview
priority: p2
initiative: release
phase: 6
created: 2026-12-28
updated: 2026-12-28
---

## Context

Found by reading code during `more-chart-types` (not reproduced): the pie chart tooltip formatter in `Web/Client/src/components/results/ChartView.tsx` puts the slice name into HTML without escaping it, so text from a user database could inject markup into the report page. The new scatter tooltip escapes; reuse that helper.

## Acceptance criteria

- [x] Reproduce with a slice name such as `<img src=x onerror=alert(1)>` (reproduced in Chromium by the Defence's review, see the 2026-12-28 note)
- [x] Pie (and any other) tooltip escapes all database-derived text; unit or e2e test covers it

## Notes

- 2026-12-28: created.
- 2026-12-28: PR #106 opens `pieTooltipHtml`/`escapeHtml` in `chartData.ts`; bar/line use ECharts' escaping default formatter, scatter already escaped. Unit test added.
- 2026-12-28: D1 answered: the Defence's review reproduced it in a real browser. The real `ChartView` in Chromium with `<img src=x onerror=…>` as names: on master the pie tooltip creates the `<img>` and runs `onerror`; on this PR the pie, bar, line, area and scatter tooltips render the name as escaped text and nothing runs. Criterion wording restored.
