---
title: PRs carry their own factory file updates
status: implemented
initiative: release
tags: [process, factory]
tasks: []
created: 2026-12-02
decided: 2026-12-02
updated: 2026-12-02
---

## Context

After PR #4 merged, its task file still said `in-review`, so the next `/software-factory` run had
to reconcile it with a separate bookkeeping commit. The default branch is now protected
("changes must be made through a pull request", 5 required checks), so that push was rejected and
the one-line status change needed its own PR (#8) and a full CI cycle. Every merged task would cost
an extra PR like that.

## Options

1. **Keep post-merge bookkeeping**, always through a factory-only PR.
2. **The PR carries its factory files**: the PR that carries out a task or decision also contains
   the updates to those files, in their after-merge state, and the review checks them.

## Decision

**Option 2**, chosen by the maintainer on 2026-12-02: any PR that implements a decision or a task
file includes the updates to those files; keeping `factory/` up to date is part of the PR process,
and the PR reviews check it.

As implemented in `.claude/skills/software-factory/SKILL.md` and `factory/README.md`:

- The PR sets its task to `done` with its `pr` number, ticks the acceptance criteria and adds notes;
  sets every decision it completes to `implemented`; and records follow-up tasks and links. The
  task file on the branch describes the state after merge.
- The Prosecution keeps these files current every turn; the Defence checks them in every review
  (a "Factory files" line in each verdict) and won't merge while they're wrong or missing.
- Bookkeeping PRs remain only for changes no PR carries (closed PRs, triage, recorded decisions,
  splits, lint fixes, legacy PRs). Because the default branch is protected, they always go through
  a `factory/bookkeeping-<date>` PR.

## Consequences

- Merging a task PR leaves `factory/` correct; `reconcile` becomes a fallback for PRs that didn't
  carry their files.
- On the default branch a task goes from `todo` straight to `done`; `in-review` is seen only for
  PRs opened outside the factory.
- If a PR is closed unmerged, the default branch still has the task as it was, so nothing needs
  undoing.
