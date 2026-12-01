---
name: software-factory
description: Move the QueryTree project forward by exactly one step. Reads the factory state (factory/tasks, factory/decisions) plus open GitHub PRs, picks the most important next action (merge, fix, test, review, finish, decide, start a task), does it, updates the factory files, and reports. Run it repeatedly; each run builds on the last.
disable-model-invocation: true
---

# /software-factory — one step forward

The project is a state machine and this skill is `.next()`. Each run does **one** action, leaves
the factory files and GitHub consistent, and reports. The next run picks up from there.

Work comes only from the files in `factory/tasks` and `factory/decisions`. GitHub is used only
for what those tasks produce: branches, PRs, CI, and the review and test markers.

Read `factory/README.md` once per run if you haven't got it in context: it defines the task and
decision file formats, the PR markers, and the merge rules this skill relies on. Follow
`AGENTS.md` for everything about the code itself.

## 1. Assess

From the repository root:

```sh
python factory/scripts/next.py            # state + the chosen action (add --json for detail)
python factory/scripts/summarize.py       # if you need the wider picture
```

`next.py` fetches from origin, lints the factory files, reads open PRs (CI, mergeability, review
and test markers, human reviews) and branches with no PR, and applies the priority
rules ("pull from the right": finish what's in flight before starting anything new). Its `NEXT:`
line is the action for this run.

Before acting, sanity-check it:

- **Uncommitted changes** in the working tree that aren't yours from this run: stop and ask the
  user what to do with them. Never stash, reset or discard someone else's work.
- If `next.py` failed to reach GitHub, say so; only offline-safe actions (`start-task` up to a
  local commit, `fix-factory`, writing up a decision) are possible.
- You may pick a different action than `next.py` only for a concrete reason it can't see (e.g. the
  PR it chose is waiting on a secret only the maintainer can add). Say why in the report.

## 2. Act — playbook per action

Common rules for every action:

- Work on the right branch. Task work happens on `task/<slug>` from an up-to-date default branch
  (`next.py` prints the default branch name). Never commit task code to the default branch.
- When a task or decision changes state, edit its front matter (`status`, `updated: <today>`,
  `branch`, `pr`, `decided`…) and append a dated line under `## Notes` saying what happened.
  Run `python factory/scripts/lint.py` before every commit that touches `factory/`.
- **Bookkeeping commits** (only `factory/` files) go straight to the default branch: switch to it,
  pull, commit, push, switch back. If the push is rejected (branch protection), push to
  `factory/bookkeeping-<date>` and open a PR instead; it needs only green CI to merge.
- Commits end with the attribution line from the session's instructions; PR bodies too.
- **GitHub access is REST only.** In cloud / scheduled sessions GraphQL is blocked, and that
  includes the porcelain commands (`gh pr ...`, `gh issue ...`, `gh repo view`). Use `gh api`
  against `repos/O/R/...` for everything (O/R from `git remote get-url origin`):
  - open PRs: `gh api "repos/O/R/pulls?state=open"`; one PR: `gh api repos/O/R/pulls/N`
    (`head.sha`, `mergeable`, `mergeable_state`, `draft`, `body`); diff: add
    `-H "Accept: application/vnd.github.diff"`
  - CI: `gh api repos/O/R/commits/<sha>/check-runs --jq '.check_runs[]|[.name,.status,.conclusion]|@tsv'`
    (logs: `gh api repos/O/R/actions/jobs/<job id>/logs`)
  - comments, where the markers live: `gh api repos/O/R/issues/N/comments --paginate`;
    post with `gh api repos/O/R/issues/N/comments -F body=@<file>`
  - reviews: `gh api repos/O/R/pulls/N/reviews`; review threads: `repos/O/R/pulls/N/ccr/review_threads`
  - create a PR: push the branch, then `gh api repos/O/R/pulls -f title=... -f head=<branch> -f base=<default> -F body=@<file>`
    (`-F draft=true` for a draft); mark ready: `gh api -X POST repos/O/R/pulls/N/ccr/ready_for_review`
  - merge: `gh api -X PUT repos/O/R/pulls/N/merge -f merge_method=squash` (or `merge`); then delete
    the branch: `gh api -X DELETE repos/O/R/git/refs/heads/<branch>`
  - issues: `gh api repos/O/R/issues/N`; close: `gh api -X PATCH repos/O/R/issues/N -f state=closed -f state_reason=completed`
  `next.py` itself uses only these REST calls. If it still reports GitHub as unavailable, don't
  trust its picture of "no PRs": read the open PRs, their comments and check runs with the calls
  above and choose the action from that. Never start a new task while a PR is in flight.
- Post review / test results as **PR comments** (REST, above), always
  starting with the marker for the head commit you checked (`gh api repos/O/R/pulls/N --jq .head.sha`):
  `<!-- factory:review result=passed sha=<sha> -->`. Write the comment body to a file in the
  scratchpad first; don't inline long bodies in the shell.

### Delegating to subagents

The run itself is the orchestrator: it assesses, picks the action, keeps the factory files and
GitHub consistent, and reports. Hand the heavy thinking to a subagent (`Agent` tool) sized to the
work, and pass `model` explicitly:

| Work | Who | Model |
| --- | --- | --- |
| reconcile, merge, fix-factory, wait-ci, ask/action-decision, idle | do it yourself | — |
| **review** (always) | fresh `general-purpose` subagent | `opus` |
| **start-task**, **finish**, **fix** with real code changes (more than a few lines, or touching engine / API / builder logic) | `general-purpose` subagent | `opus` |
| small, mechanical fixes (a typo, one failing assertion, a docs link, a merge with trivial conflicts) | do it yourself | — |
| **test** (running suites, exercising the change) | `general-purpose` subagent | `sonnet` |
| wide code search to understand an area before acting | `Explore` subagent | `haiku` |

Brief each subagent as a peer starting from zero: the goal, the PR number or task file path,
the branch to work on, the relevant `AGENTS.md` conventions, what "done" means (acceptance
criteria, suites to run), and what it must **not** do (no merging, no factory bookkeeping, no
posting review/test markers unless that is its job). For a **review**, give it the PR and the task
file, not your opinion of the change, so its read isn't anchored on yours.

You stay responsible for the result: read what the subagent reports, check it against the diff
(re-run the suites it says pass, `python factory/scripts/lint.py`), and only then push, post the
comment, or update the task. A subagent that fails or comes back incomplete is reported as such;
don't paper over it. One action per run still applies: delegating doesn't license a second step
(the one exception is merging straight after a passing review; see **review** step 4).

### fix-factory
Fix every lint error `next.py` listed (fix the file, never weaken the linter to pass). Bookkeeping commit.

### reconcile
- Task whose PR was **merged**: `status: done`, note the merge. If every task listed by one of its
  decisions is now done/wontfix, set that decision to `implemented` with a note.
- Task whose PR was **closed without merging**: read the PR's closing comments; set the task back
  to `todo` (or `wontfix` if the PR says it won't be done), clear `pr`, note why.
- Decided decision whose tasks are all done: `status: implemented`.
Bookkeeping commit.

### merge
1. Re-check right before merging (REST): the PR's `mergeable`, the head sha's check runs and its
   latest review/test comments are still green and the head still matches the review/test markers.
2. Merge with `merge_method=squash` (REST, then delete the branch) for `task/*` and bookkeeping
   branches. For a long-lived branch with curated history (e.g. `phase-*`), use `merge` instead.
3. Then do the **reconcile** bookkeeping for its task (done, decisions) in the same run;
   that is part of finishing the merge.

### fix
Check out the PR branch, make the smallest change that resolves the cause `next.py` gave:
- *CI failing*: the head sha's check runs and the failing job's logs (REST); reproduce locally, fix, push.
- *Conflict*: merge the default branch into the PR branch (don't rebase a shared branch), resolve, run the tests.
- *Review changes requested / human change request*: address every point; reply on the PR saying
  what changed for each (or why not). Don't post a new review marker yourself: the next run reviews again.
- *Test evidence failed*: fix the failure, add a regression test where possible.
Push. Note the fix in the task file (same branch, so it rides along with the PR).

### review
Review the PR **as a skeptical reviewer**, not its author. The review is the last gate: it runs
once CI and test evidence exist for the head, so a `passed` review means "merge it now".
1. Read the PR, its diff (REST) and the linked task file (`Task:` line in the body, or `task/<slug>` branch).
2. Delegate this to a fresh `opus` subagent (see **Delegating to subagents**). It uses the
   `code-review` skill at `high` effort on the PR if that's available; either way it checks: correctness, security, the conventions in `AGENTS.md`, tests for the change, docs
   updated, and **every acceptance criterion** of the task (met / not met / not applicable).
3. Collect the **merge blockers** that aren't code, from the merge rules in `factory/README.md`,
   for the head sha: CI not green, merge conflict, no current test evidence `passed`, an
   outstanding human "Request changes", task front matter wrong. Every unmet one is a blocker.
4. Post one comment: marker `result=passed` only if nothing blocks the merge (no must-fix finding,
   no unmet merge condition); otherwise `result=changes-requested`. Body, in this order, nothing else:
   - **Must fix**: each finding with file:line and the change required. If it needn't change
     before merge, leave it out: no "non-blocking" notes, suggestions, praise, change summaries or
     general remarks (a genuine follow-up becomes a task file, not a review comment).
   - **Blocks merge**: each non-code blocker from step 3 and what clears it (e.g. "no test
     evidence for this head: needs a `test` run").
   - **Acceptance criteria**: the checklist, each item met / not met.
   A `passed` review is just the checklist.
5. **Merge in the same run when the review is `passed`** (the Blocks-merge list was empty): re-check
   the signals (**merge** step 1) and carry out **merge**, including its reconcile bookkeeping.
Never post `passed` with unresolved findings or unmet merge conditions, and never pass a PR you wrote in this same run.

### test
Produce **evidence that the change works**, on the PR's head commit:
1. Check out the PR branch. Run the suites the change touches (see `AGENTS.md`):
   `dotnet test ./Tests/Tests.csproj`, `dotnet test ./ApiTests/ApiTests.csproj`,
   `cd Web/Client && npm run typecheck && npm test`, and `npm run e2e` if the UI or API flows changed
   (needs `docker compose up -d postgres`).
2. Exercise the change for real: UI changes in a browser against the running app (`run` skill or
   browser tools; walk the affected flow, check the console for errors); API changes with real
   requests (log in via `/api/v1/auth/login`, keep the XSRF cookie); engine changes against a real
   database from docker compose. Docs-only PRs: check links and commands actually work.
3. Post one comment: marker `result=passed` or `result=failed`. Body: what was run (commands and
   pass/fail counts), the manual steps and what you observed (request/response excerpts, what the
   page showed), anything not tested and why.
Tear down what you started (servers, containers you brought up).

### finish
- *Draft PR*: read it and its task; complete the remaining work; mark ready (REST `ready_for_review`).
- *In-progress task without a PR*: check out its `branch`, finish the acceptance criteria, then
  open the PR as in **start-task** step 5.
- *Branch with commits and no PR* (no task links it): look at `git log <default>..<branch>`. If it's
  finished work, open a PR to the default branch summarising it (link any matching task). If it
  looks abandoned or experimental, don't guess: ask the user.

### wait-ci
Poll the head sha's check runs (REST, at most ~15 minutes). If they finish, run `next.py`
again and carry out the action it now gives (usually `merge` or `fix`); that still counts as this run's one step.
If they don't finish, report that and stop.

### action-decision
A decided decision with no open task carrying it out:
- If code, config or docs must change: create the task(s) that do it (linked both ways), or, if
  it's small, do it now as a task branch + PR (as in **start-task**).
- If nothing needs changing, set `status: implemented` and say why in `## Consequences`.

### ask-decision
Decisions belong to the maintainer. Read the decision file, check its options and recommendation
are still accurate (update them if the code has moved on), then ask the user with
`AskUserQuestion`: the decision's question, each option with its trade-off, and the
recommendation first marked "(Recommended)".
- **Answered**: set `status: decided`, `decided: <today>`, write `## Decision` (what was chosen, that
  the maintainer chose it, the reasons given). Bookkeeping commit. Don't implement it in this run.
- **Not answerable now** (user unavailable or defers; always the case in an unattended scheduled
  run, where nobody can answer `AskUserQuestion`): leave it open and do the `fallback`
  action `next.py` printed instead (usually `start-task`).

### start-task
1. Read the task file fully, plus the code and docs it touches. If it's too big for one focused
   PR, **split it** into smaller tasks (linked with `depends_on`), mark the original `wontfix` or
   turn it into the first slice, bookkeeping commit, and stop: that's the step.
2. If doing it properly needs a product decision nobody has made, create the decision file
   (`new.py decision`, with options and your recommendation), link it from the task, leave the task
   `todo`, bookkeeping commit, and stop.
3. Branch: `git switch <default> && git pull && git switch -c task/<slug>`. Set the task to
   `in-progress` with `branch:`, and commit that on the branch.
4. Do the work. Meet every acceptance criterion; add tests; update docs and `AGENTS.md` if structure
   or conventions change. Run the relevant test suites locally until green.
5. Set the task to `in-review` with `pr:` (open the PR first, then commit the number), push, and
   open the PR: the REST create-PR call above with title `<task title>`. Body:
   `Task: factory/tasks/<slug>.md`, summary of the change, how it was tested locally, and the
   attribution line.
Don't review or post test evidence on your own PR in the same run; later runs do that.

### idle
Nothing to do. Report the open decisions waiting on the maintainer, if any, and suggest new tasks
if you noticed gaps (don't create them unasked).

## 3. Report

Finish every run with a short report to the user:

- **Did:** the action and its target, in one or two sentences, with links (PR, file paths).
- **Why:** the state that made this the next step (from `next.py`).
- **Changed:** files and status transitions (e.g. `fix-next-24-hours-filter: todo → in-review, PR #12`), commits pushed.
- **Verified:** what you ran and the result; anything you couldn't verify.
- **Next:** what the next run will most likely do (run `python factory/scripts/next.py` again at the end to see).
- **Needs you:** anything only the maintainer can do (decisions, secrets, access), if any.

Run `python factory/scripts/lint.py` one last time before reporting; the run isn't done while it fails.
