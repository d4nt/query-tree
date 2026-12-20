---
title: "Style select dropdowns consistently with text inputs (Safari)"
status: todo
priority: p3
initiative: spa-polish
created: 2026-12-20
---

## Context

Reported while testing in Safari: the dropdowns in the filter rows of the guided wizard and the
visual builder look like native controls and are thinner than the text box beside them. No GitHub
issue or earlier task covers it.

Cause (from reading the code; not yet reproduced in Safari): every dropdown is `Select` in
`Web/Client/src/components/ui.tsx`, which applies the shared `.input` class
(`select.input` in `src/styles/base.css`). That sets border, radius, padding, font size and
`width: 100%` but no `appearance: none`, no `height` / `min-height` and no custom arrow. Chrome and
Firefox honour the padding, so a select matches an input. Safari's native `menulist` rendering
sets its own height, inner padding and chevron, so the select no longer lines up with the input.
The filter rows are `.cond-row` (`src/styles/app.css`, grid `1fr 190px 1fr auto`; wizard
`WizardPage.tsx`) and the builder inspector (`Inspector.tsx`). `.perm-select` (team page) and the
page-size select in `ResultsGrid.tsx` are native in the same way.

## Acceptance criteria

- [ ] Reproduce in Safari (wizard filter row, builder inspector) and note what differs from the text input
- [ ] `select.input` uses `appearance: none` (+ `-webkit-appearance`), a custom chevron and right padding for it
- [ ] `.input` and `select.input` share a `min-height`, so a select and a text input in one row are the same height; `min-width: 0` so long option text cannot stretch grid columns
- [ ] Checked in Safari, Chrome and Firefox; also the page-size and team access selects
- [ ] Retake `docs/images/` screenshots that show a dropdown

## Notes

- 2026-12-20: created.
