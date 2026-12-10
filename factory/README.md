# The factory

`factory/` holds the project's plan, kept as plain files so people and agents work from the same
state: **tasks** (work to do), **decisions** (choices made or still open), the **scripts** that
check and summarise them. The `/software-factory` skill
(`.claude/skills/software-factory/`) reads this state and its PRs on GitHub, and moves the project
one step forward each time it runs. The `/issue-bot` skill (`.claude/skills/issue-bot/`) looks after
GitHub issues and turns the ones that need work into tasks here (see *GitHub issues* below).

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
    issues.py      # open GitHub issues and what /issue-bot should do about each
    factory_lib.py # shared loader / front-matter parser (standard library only)
```

Run the scripts with Python 3.10+ from the repository root:

```sh
python factory/scripts/summarize.py          # overview (--all, --json, --initiative X)
python factory/scripts/next.py               # what /software-factory would do next (--json, --offline)
python factory/scripts/lint.py               # validate (--strict fails on warnings too)
python factory/scripts/new.py task "Title" --initiative engine-review --priority p2
python factory/scripts/new.py decision "Title" --task some-task
python factory/scripts/issues.py             # issue triage state (--json, --ensure-labels)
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

**Status lifecycle:** `todo` → `in-progress` (branch created) → `done` (PR merged). The PR sets
the task to `done` itself (see *How work flows through GitHub*), so the default branch goes from
`todo` straight to `done` when it merges. `in-review` is for a PR that can't carry its own final
state (e.g. one opened outside the factory). `blocked` needs a reason (`depends_on`, `decisions` or a `## Blocked` section);
`wontfix` keeps the reasoning on record. Finished tasks stay in the folder as history.

A task is **ready** when it's `todo`, everything in `depends_on` is done, and none of its
`decisions` is still open. The ready queue is ordered by priority, then phase, then slug.

**Initiatives** in use: `api`, `engine-review` (Phase 4), `release` (Phase 5: ops, docs, 1.0),
`issues` (work from GitHub issues that fits no other initiative).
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

- **One task, one branch, one PR**: branch `task/<slug>`, PR body contains `Task: factory/tasks/<slug>.md`.
- **The PR carries its factory files.** Keeping `factory/` current is part of the PR, so merging
  it leaves the plan correct with no follow-up commit. The PR sets its task to `done` with its `pr`
  number, ticks the acceptance criteria and adds notes; sets every decision it completes to
  `implemented`; and adds any follow-up tasks or links the work produced. The task file on the
  branch describes the state *after merge*. The Prosecution keeps these files current every turn,
  and the Defence checks them in every review and won't merge while they're wrong or missing.
- **Prosecution and Defence.** Two sides take turns on every PR, and *whoever spoke last, the
  other side moves*:
  - The **Prosecution** wants the change in. In one run it does everything that takes: writes the
    code, the tests, the docs and the PR description, and posts **evidence** for the head commit.
    The evidence covers the suites it ran with their counts, what it exercised by hand and what it
    saw, what it couldn't test, and a point-by-point answer to each of the Defence's asks.
  - The **Defence** wants to keep risk out. It reviews the code *and* the evidence, then either
    merges, or posts **one complete list** of everything it still needs before it will merge: code
    changes and extra evidence alike. Only the Defence merges.
  - The Defence keeps its own record. Its first review is a full one. Later reviews read its own
    previous verdict, check each ask (numbered `D1`, `D2`, …) and review only the delta since the
    commit it last reviewed. New asks after the first review are allowed only for something the
    delta introduced, or for a serious problem (security, data loss, wrong results) labelled
    **late**. The goalposts don't move.
- **Markers.** Evidence and verdicts are PR comments that start with a machine-readable marker
  naming the commit they cover:

  ```
  <!-- factory:evidence result=passed sha=<head sha> -->          Prosecution (or result=failed)
  <!-- factory:review result=passed sha=<head sha> -->            Defence (or result=changes-requested)
  ```

  `factory:test` markers from before this process count as evidence. Turns follow the order of
  the comments: evidence posted after the Defence's latest verdict gives the Defence the next turn,
  and a `changes-requested` verdict with no evidence after it gives the Prosecution the next turn.
  Commits pushed after a `passed` verdict give the Defence another turn to judge the delta (a clean
  merge from the default branch or a docs fix needn't mean a fresh review). The Prosecution merges
  the default branch into a PR only when there is a conflict or CI needs it.
  A human "Request changes" review also blocks merging until it's addressed and re-reviewed.
- **Merge** needs: green CI, no conflicts, and a Defence verdict `passed` for the head commit (only
  `factory/` files changed since). PRs that only touch `factory/` (bookkeeping) need only green CI.
- **Bookkeeping** is for factory changes no PR carries: a PR closed unmerged, task files from
  issue triage, recorded decisions, splits, lint fixes, and merged PRs that didn't update their own
  files. It touches only `factory/`. The default branch is protected, so it goes through a small
  factory-only PR (`factory/bookkeeping-<date>`).

## The `/software-factory` loop

Each run of `/software-factory` runs `next.py`, carries out the one action it picks, updates the
files, and reports what it did. Priorities, highest first ("pull from the right": finish work in
flight before starting new work):

| # | Action | Turn | When |
|---|--------|------|------|
| 0 | `sync` | — | the working tree can't be brought to the latest default branch without moving work (uncommitted changes on another branch, local commits on the default branch, a detached HEAD with commits on no branch, a refused fast-forward). Otherwise `next.py` itself fetches, switches to the default branch and fast-forwards it before reading any factory file |
| 1 | `fix-factory` | — | lint errors in factory files |
| 2 | `reconcile` | — | a task is still `in-progress`/`in-review` on the default branch but its PR was merged or closed (a PR that didn't carry its own files); a decision's tasks are all done |
| 3 | `merge` | Defence | the Defence passed the head commit and CI is green (normally done in the passing run itself) |
| 4 | `fix` | Prosecution | failing CI, a conflict, a human change request, Defence asks with no evidence answering them, its own failed evidence, or a PR with no evidence yet |
| 5 | `review` | Defence | evidence posted since its last verdict, or commits pushed since it passed; a passing review merges in the same run |
| 6 | `finish` | Prosecution | a draft PR or an in-progress task with no PR (branches without a PR are only listed; `dependabot/*` branches are ignored) |
| 7 | `wait-ci` | — | a PR's only missing piece is CI still running |
| 8 | `action-decision` | — | a decided decision has no task carrying it out |
| 9 | `ask-decision` | — | an open decision blocks work at least as important as the best ready task |
| 10 | `start-task` | Prosecution | the top of the ready queue (the run opens the PR *and* posts its evidence) |
| 11 | `idle` | — | nothing to do |

The rules live in `scripts/next.py` (its docstring is the reference). If you change them, update this table.

## GitHub issues — `/issue-bot`

`/software-factory` takes its work only from the files above. GitHub issues are handled by
`/issue-bot`, which never changes code: it writes only `factory/tasks/` and `factory/decisions/`
files, comments on issues, and labels and closes them. Each run it runs `scripts/issues.py` to find
new issues, new comments since its last comment, and waits that have run out. It tries to
reproduce reports against a local QueryTree and moves each issue to one end state:

| End state | Label | Issue |
|---|---|---|
| Moved to backlog: reproduced or agreed, task written with expected behaviour, acceptance criteria and priority | `backlog` | stays open until the task is done, then closed with a link to the PR |
| Won't do: valid but out of scope (the maintainer's call, via a decision file or an issue comment) | `wontfix` | closed, not planned |
| Cannot reproduce: not reproducible or not understandable from the information given | `cannot-reproduce` | closed, not planned |
| No response: we asked, no reply within 30 days (one reminder after 14) | `no-response` | closed, not planned |
| Spam: advertising, link farming, phishing, gibberish (never a genuine but poor report) | `spam` | closed, not planned, locked; no comment |

On the way there an issue is `triage`, `waiting-on-reporter` or `waiting-on-decision`, and gets kind
labels (`bug`, `enhancement`, `question`, …) and area labels (`ui`, `api`, `engine`, `database`,
`scheduling`, `deployment`, `security`, `accessibility`). The bot's comments start with an
`<!-- issue-bot:<kind> -->` marker; that marker is all the state it keeps. A task or decision
records the issues it came from in `github_issue`.
