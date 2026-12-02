---
title: Prosecution / Defence turns for factory PRs
status: implemented
initiative: release
tags: [process, factory]
tasks: []
created: 2026-12-02
decided: 2026-12-02
updated: 2026-12-02
---

## Context

PR #4 (`sql-generation-safety-review`) took twelve `/software-factory` runs over about 28 hours.
It was mergeable after the fifth run and is still open. The process had four causes:

- **Reviews started from zero every time.** The review at `a65052e` raised two issues in code that
  the review at `67866cc` had passed. Nothing compared one review with the last, so the list of
  what was needed to merge kept changing.
- **The author's own tests counted for nothing.** `start-task` and `fix` ran the suites, but the
  skill forbade posting evidence on your own PR. A separate `test` run repeated the same commands,
  so every fix cost at least three runs (fix, test, review).
- **Any push invalidated everything.** A docs-only commit, or a merge from `master` that brought no
  code changes, needed the same full re-test and re-review as a code change. Only changes to
  `factory/` files were exempt. A merge from `master` is what turned a mergeable PR back into a
  test-and-review cycle.
- **Fixes were half-batches.** A fix changed behaviour but not the PR description or the docs,
  which gave the next review something new to ask for.

## Options

1. **Keep the separate fix / test / review loop**, and tune the staleness rules.
2. **Prosecution / Defence turns.** The side that wants the change (the Prosecution) brings
   everything in one turn: code, docs and evidence. The side that guards against risk (the Defence)
   reviews the code and the evidence, asks for everything it still needs in one list, keeps its own
   record across turns, and alone merges.

## Recommendation

Option 2.

## Decision

**Option 2**, chosen by the maintainer on 2026-12-02. Their reasons: each review should check
whether its earlier asks were resolved rather than start again; the Defence should ask for the full
set of what it needs at once; the Prosecution should provide all of it in its next turn.

The rules, as implemented in `factory/README.md`, `factory/scripts/next.py` and
`.claude/skills/software-factory/SKILL.md`:

- **Turns.** Whoever spoke last, the other side moves. `start-task`, `finish` and `fix` are the
  Prosecution; `review` and `merge` are the Defence. The separate `test` action is gone.
- **Prosecution turns end with evidence.** The run posts a `factory:evidence` marker for the head
  commit, with suites and counts, manual checks, what wasn't tested, and an answer to each Defence
  ask. Old `factory:test` markers count as evidence.
- **Defence verdicts are complete and stateful.** Its asks are numbered `D1`, `D2`, …. Later reviews
  check the earlier asks and review only the delta since the last reviewed commit.
- **The ratchet.** A new ask after the first review must be about something the delta introduced,
  or be a serious problem (security, data loss, wrong results) marked **late**.
- **Commits after a passed verdict** give the Defence a turn to judge the delta, instead of
  invalidating everything.
- **No merging from the default branch** unless it conflicts or CI needs it.
- From the third round of changes, the run's report flags the PR to the maintainer.

## Consequences

- With this process, a PR like #4 takes about four runs: the Prosecution opens it with evidence,
  the Defence posts its asks, the Prosecution answers them with fresh evidence, and the Defence
  checks the answers and the delta, then merges.
- The Prosecution now grades its own evidence. CI is the independent check on the suites, and the
  Defence judges the evidence and can ask for more, including independent runs.
