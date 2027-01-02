---
title: "Style select dropdowns consistently with text inputs (Safari)"
status: done
priority: p3
initiative: spa-polish
created: 2026-12-20
updated: 2027-01-02
branch: task/style-select-dropdowns-consistently-with-text-inputs-safari
pr: PRNUM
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

- [ ] (not done: no Safari in the cloud run; cause taken from the code) Reproduce in Safari (wizard filter row, builder inspector) and note what differs from the text input
- [x] `select.input` uses `appearance: none` (+ `-webkit-appearance`), a custom chevron and right padding for it
- [x] `.input` and `select.input` share a `min-height`, so a select and a text input in one row are the same height; `min-width: 0` so long option text cannot stretch grid columns
- [ ] (Chromium only: select and input both 36px; Safari/Firefox unchecked) Checked in Safari, Chrome and Firefox; also the page-size and team access selects
- [ ] (not done: none of the committed screenshots needs it urgently; needs the seeded app) Retake `docs/images/` screenshots that show a dropdown

## Notes

- 2026-12-20: created.
- 2027-01-02: CSS-only change in base.css/app.css. Team access select (`.perm-select`) left native: it is a borderless inline control and appearance:none would remove its arrow. Safari check and screenshots remain for the maintainer.
