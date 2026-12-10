---
name: software-factory
description: Move the QueryTree project forward by exactly one step. Reads the factory state (factory/tasks, factory/decisions) plus open GitHub PRs, works out whose turn it is (the Prosecution, which introduces a change with its complete evidence, or the Defence, which reviews it, asks for everything it still needs, and merges), does that one action, updates the factory files, and reports. Run it repeatedly; each run builds on the last.
disable-model-invocation: true
---

# /software-factory — one step forward

The project is a state machine and this skill is `.next()`. Each run does **one** action, leaves
the factory files and GitHub consistent, and reports. The next run picks up from there.

Work comes only from the files in `factory/tasks` and `factory/decisions`. GitHub is used only
for what those tasks produce: branches, PRs, CI, and the evidence and verdict markers.

Read `factory/README.md` once per run if you haven't got it in context: it defines the task and
decision file formats, the PR markers, and the merge rules this skill relies on. Follow
`AGENTS.md` for everything about the code itself.

## Prosecution and Defence

Every PR is argued by two sides that take turns. **Whoever spoke last, the other side moves.**

- **Prosecution** (`start-task`, `finish`, `fix`) wants the change in. Its turn is a *complete
  batch*: the code, the tests, the docs, an up-to-date PR description, **and the evidence**, all in
  one run, ending with an evidence comment for the head commit. It never leaves half a turn, such
  as code pushed with the evidence left for "the next run". When it answers the Defence, it answers
  every ask in that one turn.
- **Defence** (`review`, `merge`) wants to keep risk out. It judges the change *and* the evidence.
  It either passes and merges in the same run, or posts **one complete list** of everything it
  needs before it will merge: code changes and extra evidence (a suite run, an e2e run, a manual
  check against a real database…). It doesn't start from zero on later turns: it reads its own
  previous verdict, checks each ask, and reviews only what changed since. Only the Defence merges.

The same run never plays both sides: a run that wrote or changed a PR doesn't review it.

## The PR carries its factory files

The `factory/` files are part of the change, not an afterthought. A PR that carries out a task or a
decision includes the updates to those files, so that **merging the PR leaves `factory/` correct
with no follow-up commit**:

- its task file (`factory/tasks/<slug>.md`): `status: done`, `pr: <number>`, `branch`,
  `updated: <date>`, every acceptance criterion ticked (or a note saying why it isn't), and dated
  `## Notes` lines for the turns taken;
- every decision it carries out: `status: implemented` (with `## Consequences` updated if what was
  built differs from what the decision expected), once all of that decision's `tasks` are done
  with this PR;
- any task or decision it creates, splits, unblocks or makes obsolete: follow-up tasks the work
  uncovered, `depends_on` / `decisions` links, references in `factory/README.md`.

The task file on the PR branch describes the state **after merge**: it says `done` while the PR is
open, because it only reaches the default branch when the PR merges. (If the PR is closed unmerged,
the default branch still has the task as it was, so nothing needs undoing.) The Prosecution keeps
these files current in every turn; the Defence checks them in every review and doesn't merge while
they are wrong or missing.

## 1. Assess

From the repository root:

```sh
python factory/scripts/next.py            # state + the chosen action (add --json for detail)
python factory/scripts/summarize.py       # if you need the wider picture
```

`next.py` fetches from origin and brings the working tree to the latest default branch (switching to
it when the tree is clean, fast-forwarding it; its `Sync:` line says what it did), lints the factory files, reads open PRs (CI, mergeability, evidence
and verdict markers, human reviews), works out whose turn each PR is, and
applies the priority rules ("pull from the right": finish what's in flight before starting anything
new). Its `NEXT:` line is the action for this run; `turn:` says which side plays it. For a scoped
review it also prints the previous verdict's URL and the delta (`--json` has `reviewed_sha`,
`verdict_url`, `evidence_url`, `rounds`).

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
- **Factory updates ride with the PR that causes them** (see *The PR carries its factory files*).
  Separate **bookkeeping** is only for state changes no PR carries: a PR closed unmerged, a recorded
  decision, task files from triage, splitting a task, lint fixes, and legacy PRs that didn't carry
  their own updates. The default branch is protected, so bookkeeping goes through a PR: switch to
  the default branch, pull, branch `factory/bookkeeping-<date>`, commit, push, open the PR (REST)
  with title `factory: <what>`. Factory-only PRs need only green CI to merge; the next run that
  finds one with green CI merges it (a `merge` with no Defence verdict needed).
- Commits end with the attribution line from the session's instructions; PR bodies too.
- **GitHub access is REST only.** In cloud / scheduled sessions GraphQL is blocked, and that
  includes the porcelain commands (`gh pr ...`, `gh issue ...`, `gh repo view`). Use `gh api`
  against `repos/O/R/...` for everything (O/R from `git remote get-url origin`):
  - open PRs: `gh api "repos/O/R/pulls?state=open"`; one PR: `gh api repos/O/R/pulls/N`
    (`head.sha`, `mergeable`, `mergeable_state`, `draft`, `body`); diff: add
    `-H "Accept: application/vnd.github.diff"`; update the description:
    `gh api -X PATCH repos/O/R/pulls/N -F body=@<file>`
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
- Post evidence and verdicts as **PR comments** (REST, above), always starting with the marker
  for the head commit they cover (`gh api repos/O/R/pulls/N --jq .head.sha`, read *after* your last
  push): `<!-- factory:evidence result=passed sha=<sha> -->` or
  `<!-- factory:review result=passed sha=<sha> -->`. Write the comment body to a file in the
  scratchpad first; don't inline long bodies in the shell.
- **Don't merge the default branch into a PR** unless it conflicts or CI needs it: GitHub doesn't
  require the branch to be up to date, and every push gives the Defence more to judge.

### Delegating to subagents

The run itself is the orchestrator: it assesses, picks the action, keeps the factory files and
GitHub consistent, and reports. Hand the heavy thinking to a subagent (`Agent` tool) sized to the
work, and pass `model` explicitly:

| Work | Who | Model |
| --- | --- | --- |
| sync, reconcile, merge, fix-factory, wait-ci, ask/action-decision, idle | do it yourself | — |
| **review** (Defence, always) | fresh `general-purpose` subagent | `opus` |
| **start-task**, **finish**, **fix** with real code changes (more than a few lines, or touching engine / API / builder logic) | `general-purpose` subagent | `opus` |
| small, mechanical fixes (a typo, one failing assertion, a docs link, a merge with trivial conflicts) | do it yourself | — |
| gathering evidence (running suites, exercising the change for real), when the code subagent didn't | `general-purpose` subagent | `sonnet` |
| wide code search to understand an area before acting | `Explore` subagent | `haiku` |

Brief each subagent as a peer starting from zero: the goal, the PR number or task file path,
the branch to work on, the relevant `AGENTS.md` conventions, what "done" means (acceptance
criteria, every Defence ask to answer, suites to run, the evidence to bring back), and what it must
**not** do (no merging, no factory bookkeeping, no posting markers unless that is its job). For a
**review**, give it the PR, the task file, the Defence's own previous verdict and the evidence
comments, not your opinion of the change, so its read isn't anchored on yours.

You stay responsible for the result: read what the subagent reports, check it against the diff
(re-run the suites it says pass, `python factory/scripts/lint.py`), and only then push, post the
comment, or update the task. A subagent that fails or comes back incomplete is reported as such;
don't paper over it. One action per run still applies: delegating doesn't license a second step
(the one exception is the Defence merging straight after it passes a PR; see **review** step 6).

### Evidence (how every Prosecution turn ends)

After the last push of the turn, on the PR's head commit:
1. Run the suites the change touches (see `AGENTS.md`): `dotnet test ./Tests/Tests.csproj`,
   `dotnet test ./ApiTests/ApiTests.csproj`, `cd Web/Client && npm run typecheck && npm test`, and
   `npm run e2e` if the UI or API flows changed (needs `docker compose up -d postgres`).
2. Exercise the change for real: UI changes in a browser against the running app (`run` skill or
   browser tools; walk the affected flow, check the console for errors); API changes with real
   requests (log in via `/api/v1/auth/login`, keep the XSRF cookie); engine changes against a real
   database from docker compose. Docs-only changes: check links and commands actually work.
   Bring whatever extra evidence the Defence asked for.
3. Check the PR description and docs still describe the change; update them in this turn if not.
4. Post one comment with marker `factory:evidence`, `result=passed`, or `result=failed` if you
   couldn't get it green (say what's left; the next Prosecution turn finishes it). Body:
   - **Answers to the Defence** (when it has asked): each ask by its number (`D1`, `D2`, …) and
     what was done, or why not.
   - **Changes in this turn**: one line per commit or area.
   - **Suites**: commands and pass/fail counts.
   - **Manual checks**: steps and what you observed (request/response excerpts, what the page showed).
   - **Not tested**: what, and why.
Tear down what you started (servers, containers you brought up).

### sync
`next.py` couldn't make the working tree the latest default branch without moving someone's work
(its `why:` says which: uncommitted changes on another branch, local commits on the default branch,
a detached HEAD with commits on no branch, or a fast-forward git refused). Don't act on any factory file: report the state and ask the user
what to do with that work. Never stash, reset or discard it yourself.

### fix-factory
Fix every lint error `next.py` listed (fix the file, never weaken the linter to pass). Bookkeeping commit.

### reconcile
- Task whose PR was **merged** but didn't carry its own factory updates (a legacy PR, or one the
  Defence wrongly passed): `status: done`, note the merge. If every task listed by one of its
  decisions is now done/wontfix, set that decision to `implemented` with a note. This is a
  fallback; normally the PR itself made these changes.
- Task whose PR was **closed without merging**: read the PR's closing comments; set the task back
  to `todo` (or `wontfix` if the PR says it won't be done), clear `pr`, note why.
- Decided decision whose tasks are all done: `status: implemented`.
Bookkeeping commit.

### merge (Defence)
1. Re-check right before merging (REST): the PR's `mergeable`, the head sha's check runs, and the
   Defence's latest verdict is `passed` for the head (only `factory/` files changed since).
2. Merge with `merge_method=squash` (REST, then delete the branch) for `task/*` and bookkeeping
   branches. For a long-lived branch with curated history (e.g. `phase-*`), use `merge` instead.
3. Pull the default branch and run `python factory/scripts/lint.py` and `next.py`: the merged PR
   should have left its task `done` and its decisions `implemented`. If it didn't (a legacy PR),
   do the **reconcile** bookkeeping in the same run; that is part of finishing the merge.

### fix (Prosecution)
Check out the PR branch and deal with **everything** outstanding in one turn, not just the first
thing `next.py` named:
- *Defence asks*: read the Defence's latest verdict (`verdict_url`). Address every ask, code and
  evidence alike. If you disagree with one, say why in the evidence; the Defence decides.
- *Human change request*: address every point.
- *CI failing*: the head sha's check runs and the failing job's logs (REST); reproduce locally, fix.
- *Conflict*: merge the default branch into the PR branch (don't rebase a shared branch), resolve.
- *Own evidence failed*: finish what was left; add a regression test where possible.
- *No evidence yet* (a PR opened outside the factory, or an interrupted turn): bring it.
- *Factory files*: bring the task and decision files up to date for this turn (see *The PR
  carries its factory files*), including any Defence ask about them.
Note the turn in the task file's `## Notes` (same branch, so it rides along with the PR), push,
and end with **Evidence**. Don't post a verdict yourself.

### review (Defence)
Review the PR **as a skeptical reviewer**, not its author. The review is the last gate: a `passed`
verdict means "merge it now".
1. Read the PR, its diff (REST), the linked task file (`Task:` line in the body, or `task/<slug>`
   branch), the latest evidence (`evidence_url`) and, if there is one, the Defence's own previous
   verdict (`verdict_url`).
2. Pick the scope:
   - **First review** (no previous verdict): full review of the whole PR.
   - **Later review**: check every earlier ask against the evidence and the code, and review only
     the delta `git diff <reviewed_sha>..<head>`. If `reviewed_sha` is no longer an ancestor of the
     head (a force push), do a full review. **Ratchet:** a new ask is allowed only for something
     the delta introduced, or for a serious problem (security, data loss, wrong results) the
     earlier review missed. Mark the latter **late**. Everything else that could have been asked
     before stays unasked.
3. Delegate this to a fresh `opus` subagent (see **Delegating to subagents**), telling it the
   scope. It uses the `code-review` skill at `high` effort if that's available; either way it
   checks correctness, security, the conventions in `AGENTS.md`, tests for the change, docs and the
   PR description, **the evidence** (does it show what it claims, at the head commit; is anything
   that matters untested), **every acceptance criterion** of the task (met / not met / not
   applicable), and **the factory files** the PR carries (see *The PR carries its factory files*):
   the task set to `done` with its `pr`, its criteria ticked to match what was really delivered,
   notes for the turns, decisions it completes set to `implemented`, follow-ups recorded as tasks.
   Anything missing or wrong there is an ask like any other.
4. Collect the **merge blockers** that aren't code, from the merge rules in `factory/README.md`,
   for the head sha: CI not green, merge conflict, an outstanding human "Request changes", and
   `python factory/scripts/lint.py` failing on the PR branch. Every unmet one is a blocker.
5. Post one comment: marker `result=passed` only if nothing is left to ask; otherwise
   `result=changes-requested`. Body, in this order, nothing else:
   - **Earlier asks** (later reviews only): each previous `D<n>`, resolved or not resolved (why).
   - **Asks**: everything still needed before merge, **complete**, numbered on from the last
     (`D4`, `D5`, …): code changes with file:line and the change required, and evidence wanted
     (what to run or show). Mark late asks **late**. If it needn't change before merge, leave it
     out: no "non-blocking" notes, suggestions, praise, change summaries or general remarks (a
     genuine follow-up becomes a task file, not a review comment).
   - **Blocks merge**: each non-code blocker from step 4 and what clears it.
   - **Acceptance criteria**: the checklist, each item met / not met.
   - **Factory files**: task and decision updates present and correct, or what's missing.
   A `passed` verdict is just the resolved earlier asks, the checklist and the factory-files line.
6. **Merge in the same run when the verdict is `passed`**: re-check the signals (**merge** step 1)
   and carry out **merge**, including its reconcile bookkeeping.
Never post `passed` with unresolved asks or unmet merge conditions, and never review a PR this same
run wrote or changed. From round 3 on (`rounds` in `next.py`), add the PR to **Needs you** in the
report: two full rounds should have been enough, and the maintainer may want to step in.

### finish (Prosecution)
- *Draft PR*: read it and its task; complete the remaining work; mark ready (REST
  `ready_for_review`); end with **Evidence**.
- *In-progress task without a PR*: check out its `branch`, finish the acceptance criteria, then
  open the PR and post its evidence as in **start-task** step 5 (factory files included).

### wait-ci
Poll the head sha's check runs (REST, at most ~15 minutes). If they finish, run `next.py`
again and carry out the action it now gives (usually `review`, `merge` or `fix`); that still counts
as this run's one step. If they don't finish, report that and stop.

### action-decision
A decided decision with no open task carrying it out:
- If code, config or docs must change: create the task(s) that do it (linked both ways), or, if
  it's small, do it now as a task branch + PR (as in **start-task**); that PR also sets the
  decision to `implemented`.
- If nothing needs changing, set `status: implemented` and say why in `## Consequences`
  (bookkeeping PR).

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

### start-task (Prosecution)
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
5. Push and open the PR: the REST create-PR call above with title `<task title>`. Body:
   `Task: factory/tasks/<slug>.md`, a summary of the change and the attribution line. Then commit
   the factory files in their after-merge state (see *The PR carries its factory files*): the task
   `done` with `pr: <number>`, criteria ticked, a note; decisions it completes `implemented`;
   follow-up tasks it uncovered. Push that, and end the turn with **Evidence** on the head commit.
The Defence reviews it in a later run.

### idle
Nothing to do. Report the open decisions waiting on the maintainer, if any, and suggest new tasks
if you noticed gaps (don't create them unasked).

## 3. Report

Finish every run with a short report to the user:

- **Did:** the action, its side (Prosecution / Defence) and its target, in one or two sentences, with links (PR, file paths).
- **Why:** the state that made this the next step (from `next.py`).
- **Changed:** files and status transitions (e.g. `fix-next-24-hours-filter: todo → done on PR #12, takes effect on merge`), commits pushed.
- **Verified:** what you ran and the result; anything you couldn't verify.
- **Next:** what the next run will most likely do (run `python factory/scripts/next.py` again at the end to see).
- **Needs you:** anything only the maintainer can do (decisions, secrets, access, a PR past round 3), if any.

Run `python factory/scripts/lint.py` one last time before reporting; the run isn't done while it fails.
