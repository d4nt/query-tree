# The factory

`factory/` holds the project's plan, kept as plain files so people and agents work from the same
state: **tasks** (work to do), **decisions** (choices made or still open), the **scripts** that
check and summarise them. The `/software-factory` skill
(`.claude/skills/software-factory/`) reads this state and GitHub, and moves the project one step
forward each time it runs.

```
factory/
  README.md        # this file
  tasks/           # one <slug>.md per piece of work
  decisions/       # one <slug>.md per decision
  scripts/
    lint.py        # check every task/decision file (CI runs this)
    summarize.py   # what's in flight, open decisions, the ready queue
    next.py        # the state machine: factory + GitHub + git -> the ONE next action
    new.py         # create a task or decision from the template
    factory_lib.py # shared loader / front-matter parser (standard library only)
```

Run the scripts with Python 3.10+ from the repository root:

```sh
python factory/scripts/summarize.py          # overview (--all, --json, --initiative X)
python factory/scripts/next.py               # what /software-factory would do next (--json, --offline)
python factory/scripts/lint.py               # validate (--strict fails on warnings too)
python factory/scripts/new.py task "Title" --initiative engine-review --priority p2
python factory/scripts/new.py decision "Title" --task some-task
```

## Tasks — `factory/tasks/<slug>.md`

The file name is the task's id: lower-case words joined by hyphens.

```markdown
---
title: Fix FilterOperator.Next24Hours generating Last90Days SQL
status: todo                 # todo | in-progress | in-review | blocked | done | wontfix
priority: p1                 # p1 (do first) | p2 | p3
initiative: engine-review    # grouping slug, see below
phase: 4                     # optional: roadmap phase
use_case: Connect a database # optional: user-facing flow it serves
tags: [engine, bug]          # optional
depends_on: [other-task]     # optional: tasks that must be done first
decisions: [some-decision]   # optional: decisions this task needs / carries out
github_issue: [42]           # optional: issue number(s) or URLs it came from
branch: task/fix-next-24-hours-filter   # set when work starts
pr: 57                       # set when the PR is opened (required for in-review)
created: 2026-11-30
updated: 2026-12-02          # optional: last status change
---

## Context
Why it matters, what we know, links.

## Acceptance criteria
- [ ] Checkable outcomes. The review checks the PR against these.

## Notes
- 2026-11-30: created. (Append a dated line for each status change, finding or hand-off.)
```

**Status lifecycle:** `todo` → `in-progress` (branch created) → `in-review` (PR open) → `done`
(PR merged). `blocked` needs a reason (`depends_on`, `decisions` or a `## Blocked` section);
`wontfix` keeps the reasoning on record. Finished tasks stay in the folder as history.

A task is **ready** when it's `todo`, everything in `depends_on` is done, and none of its
`decisions` is still open. The ready queue is ordered by priority, then phase, then slug.

**Initiatives** in use: `api`, `engine-review` (Phase 4), `release` (Phase 5: ops, docs, 1.0).
Add a new one by using a new slug; mention it here.

A task should fit one focused PR. If it doesn't, split it into several tasks linked with `depends_on`.

## Decisions — `factory/decisions/<slug>.md`

```markdown
---
title: How to version saved query definitions
status: open                 # open | decided | implemented | superseded
initiative: engine-review    # optional
tasks: [versioned-query-schema]   # tasks that need or carry out this decision
github_issue: [12]           # optional
supersedes: [old-decision]   # optional
superseded_by: [new-decision]     # required when status is superseded
created: 2026-11-30
decided: 2026-12-01          # set when it becomes decided
---

## Context
## Options          (required while open)
## Recommendation   (the agent's suggestion, if any)
## Decision         (required once decided: what was chosen, by whom, why)
## Consequences     (optional)
```

**Status lifecycle:** `open` (a human must choose) → `decided` (chosen, not yet in the code) →
`implemented` (the tasks carrying it out are done, or nothing needed changing). Linked tasks list
the decision in `decisions`, and the decision lists them in `tasks`; lint warns when one side is missing.

Decisions are the maintainer's call. An agent may write up the options and a recommendation, and
records the answer once a human gives it, but never marks a decision `decided` on its own.

## How work flows through GitHub

- **One task, one branch, one PR**: branch `task/<slug>`, PR body contains `Task: factory/tasks/<slug>.md`
  (and `Closes #N` for linked issues). The PR branch sets the task to `in-review` with its `pr` number.
- **Review and test evidence** are PR comments with a machine-readable marker naming the commit they cover:

  ```
  <!-- factory:review result=passed sha=<head sha> -->           (or result=changes-requested)
  <!-- factory:test result=passed sha=<head sha> -->             (or result=failed)
  ```

  A marker counts while its sha is the PR head, or when everything pushed since only touches
  `factory/` files. Pushing code invalidates it, so the PR is reviewed / tested again.
  A human "Request changes" review also blocks merging until it's addressed and re-reviewed.
- **Merge** needs: green CI, no conflicts, current review `passed`, current test evidence `passed`.
  PRs that only touch `factory/` (bookkeeping) need only green CI.
- **Bookkeeping** (status updates after a merge, new task files from issues, recorded decisions)
  touches only `factory/`. It is committed straight to the default branch, or, if that branch is
  protected, through a small factory-only PR.

## The `/software-factory` loop

Each run of `/software-factory` runs `next.py`, carries out the one action it picks, updates the
files, and reports what it did. Priorities, highest first ("pull from the right": finish work in
flight before starting new work):

| # | Action | When |
|---|--------|------|
| 1 | `fix-factory` | lint errors in factory files |
| 2 | `reconcile` | a task's PR was merged/closed but its file wasn't updated; a decision's tasks are all done |
| 3 | `merge` | a PR is green, reviewed and tested |
| 4 | `fix` | a PR has failing CI, conflicts, requested changes or failed tests |
| 5 | `test` | a PR is reviewed but has no current test evidence |
| 6 | `review` | a PR has no current review |
| 7 | `finish` | a draft PR, an in-progress task, or a branch with commits but no PR |
| 8 | `wait-ci` | a PR's only missing piece is CI still running |
| 9 | `triage-issue` | an open GitHub issue isn't linked from any task or decision |
| 10 | `action-decision` | a decided decision has no task carrying it out |
| 11 | `ask-decision` | an open decision blocks work at least as important as the best ready task |
| 12 | `start-task` | the top of the ready queue |
| 13 | `idle` | nothing to do |

The rules live in `scripts/next.py` (its docstring is the reference). If you change them, update this table.
