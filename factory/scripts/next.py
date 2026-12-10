#!/usr/bin/env python3
"""The factory's state machine: gather state (factory files + GitHub + git) and pick ONE next action.

    python factory/scripts/next.py           # human-readable state + the chosen action
    python factory/scripts/next.py --json    # machine-readable (used by /software-factory)
    python factory/scripts/next.py --offline # skip GitHub (factory files + local git only)

Actions, in priority order ("pull from the right": finish work in flight before starting more).
The first rule that matches wins.

Before anything is read, the working tree is brought to the latest default branch: fetch origin,
switch to the default branch if the tree is clean, fast-forward it. Factory files are read only after
that, so a stale checkout can't pick an action that was already done.

     0. sync             the working tree can't be made the latest default branch without losing or
                         moving work (uncommitted changes on another branch, local commits on the
                         default branch, a detached HEAD with commits on no branch, or git refused
                         the fast-forward): sort it out by hand first
     1. fix-factory      lint.py reports errors in factory/ files
     2. reconcile        a task's PR was merged/closed but the task wasn't updated, or a decided
                         decision's tasks are all done (mark it implemented)
     3. merge            open PR: the Defence's latest verdict is PASSED for its head commit, CI
                         green, mergeable, no human change request outstanding (normally the
                         Defence merges in the run that passes it; this catches a merge left over,
                         e.g. CI was still running). A PR touching only factory/ needs only green CI
     4. fix              open PR, Prosecution's turn: CI failing, merge conflict, a human requested
                         changes and nothing was pushed since, the Defence's latest verdict is
                         CHANGES REQUESTED with no evidence posted after it, the Prosecution's own
                         latest evidence FAILED, or there is no evidence and no verdict at all
     5. review           open PR, Defence's turn: evidence posted after its latest verdict (or no
                         verdict yet), or commits pushed after a PASSED verdict
     6. finish           a draft PR or an in-progress task with no PR
     7. wait-ci          open PR whose only missing piece is CI still running
     8. action-decision  a decided decision with no open tasks carrying it out
     9. ask-decision     an open decision blocks a task at least as important as the best ready task
    10. start-task       the first task in the ready queue (see summarize.py)
    11. idle             nothing to do

Turns: start-task, finish and fix are the Prosecution (introduce the change and bring the complete
evidence for it in one run); review and merge are the Defence (judge the change and the evidence,
ask for everything it still needs in one list, and merge once satisfied). Whoever spoke last, the
other side moves.

Work comes only from factory/ files. GitHub issues are not read here: /issue-bot triages them
into task and decision files.

Evidence and verdicts are PR comments containing a marker (the factory skill writes them):

    <!-- factory:evidence result=passed sha=<head sha> -->            Prosecution
    <!-- factory:evidence result=failed sha=<head sha> -->            Prosecution (couldn't get it green)
    <!-- factory:review result=passed sha=<head sha> -->              Defence
    <!-- factory:review result=changes-requested sha=<head sha> -->   Defence

`factory:test` markers from before the Prosecution/Defence process count as evidence.
Turns are decided by the order of the comments. A PASSED verdict allows a merge while its sha is the
head, or when every commit after it touches only factory/ files; commits after it give the Defence
another turn to judge the delta (it needn't start again from zero).
"""

from __future__ import annotations

import argparse
import json
import re
import shutil
import subprocess
import sys

from factory_lib import FACTORY, PRIORITIES, use_utf8_stdout
import lint as lint_mod
import summarize as summarize_mod

REPO_ROOT = FACTORY.parent
MARKER_RE = re.compile(
    r"<!--\s*factory:(review|evidence|test)\s+result=(passed|changes-requested|failed)\s+sha=([0-9a-fA-F]{7,40})\s*-->"
)
TASK_REF_RE = re.compile(r"factory/tasks/([a-z0-9]+(?:-[a-z0-9]+)*)\.md")
CI_FAIL = {"FAILURE", "CANCELLED", "TIMED_OUT", "ACTION_REQUIRED", "ERROR", "STARTUP_FAILURE", "STALE"}
CI_OK = {"SUCCESS", "NEUTRAL", "SKIPPED"}


# --- shell helpers -------------------------------------------------------------------------

def run(cmd: list[str], check=True) -> str:
    res = subprocess.run(cmd, cwd=REPO_ROOT, capture_output=True, text=True, encoding="utf-8")
    if check and res.returncode != 0:
        raise RuntimeError(f"{' '.join(cmd)} failed: {res.stderr.strip() or res.stdout.strip()}")
    return res.stdout


def gh_json(args: list[str]):
    return json.loads(run(["gh", *args]) or "null")


def gh_api(path: str):
    """One REST GET. Only `gh api` (REST) is used: GraphQL (`gh pr ...`, `gh repo view`, ...) is
    blocked in cloud / scheduled Claude Code sessions."""
    return gh_json(["api", path])


def gh_api_list(path: str, max_pages: int = 10):
    """A paginated REST list (pages fetched explicitly: `--paginate` can stop silently)."""
    sep = "&" if "?" in path else "?"
    items: list = []
    for page in range(1, max_pages + 1):
        chunk = gh_api(f"{path}{sep}per_page=100&page={page}") or []
        items += chunk
        if len(chunk) < 100:
            break
    return items


def repo_slug() -> str:
    """owner/name from $GH_REPO or the origin remote URL (https, ssh or a local proxy path)."""
    import os
    env = os.environ.get("GH_REPO")
    if env:
        return env
    url = run(["git", "remote", "get-url", "origin"]).strip()
    m = re.search(r"([^/:]+)/([^/]+?)(?:\.git)?/?$", url)
    if not m:
        raise RuntimeError(f"can't work out owner/repo from origin URL {url!r}")
    return f"{m.group(1)}/{m.group(2)}"


# --- GitHub state --------------------------------------------------------------------------

def ci_state(rollup) -> str:
    if not rollup:
        return "none"
    states = []
    for c in rollup:
        # CheckRun: status + conclusion; StatusContext: state
        if c.get("__typename") == "StatusContext" or "state" in c and "conclusion" not in c:
            s = (c.get("state") or "").upper()
            states.append("ok" if s == "SUCCESS" else "fail" if s in ("FAILURE", "ERROR") else "pending")
        else:
            if (c.get("status") or "").upper() != "COMPLETED":
                states.append("pending")
            else:
                concl = (c.get("conclusion") or "").upper()
                states.append("ok" if concl in CI_OK else "fail" if concl in CI_FAIL else "pending")
    if "fail" in states:
        return "failing"
    if "pending" in states:
        return "pending"
    return "passing"


def factory_only_since(repo: str, sha: str, head: str, cache: dict) -> bool:
    if sha == head or head.startswith(sha):
        return True
    key = (sha, head)
    if key not in cache:
        try:
            cmp = gh_json(["api", f"repos/{repo}/compare/{sha}...{head}"])
            files = [f["filename"] for f in cmp.get("files", [])]
            cache[key] = cmp.get("status") in ("ahead", "identical") and all(
                f.startswith("factory/") for f in files
            )
        except Exception:
            cache[key] = False
    return cache[key]


def markers(comments, kinds) -> list[dict]:
    """Markers of the given kinds, oldest first. `test` (the old process) counts as `evidence`."""
    found = []
    for c in sorted(comments, key=lambda c: c.get("createdAt", "")):
        for m in MARKER_RE.finditer(c.get("body", "")):
            kind = "evidence" if m.group(1) == "test" else m.group(1)
            if kind in kinds:
                found.append({"kind": kind, "result": m.group(2), "sha": m.group(3),
                              "at": c.get("createdAt"), "url": c.get("url")})
    return found


def check_rollup(repo: str, sha: str) -> list:
    """Check runs and legacy commit statuses for a sha, shaped like GraphQL's statusCheckRollup."""
    rollup = []
    runs = gh_api(f"repos/{repo}/commits/{sha}/check-runs?per_page=100").get("check_runs", [])
    for r in runs:
        rollup.append({"status": r.get("status"), "conclusion": r.get("conclusion")})
    for st in gh_api(f"repos/{repo}/commits/{sha}/status").get("statuses", []):
        rollup.append({"__typename": "StatusContext", "state": st.get("state")})
    return rollup


def pr_state(repo: str, listed: dict, cache: dict) -> dict:
    n = listed["number"]
    full = gh_api(f"repos/{repo}/pulls/{n}")  # the list endpoint omits `mergeable`
    head = full["head"]["sha"]
    mergeable = {True: "MERGEABLE", False: "CONFLICTING"}.get(full.get("mergeable"), "UNKNOWN")
    pr = {
        "title": full["title"], "url": full["html_url"], "headRefName": full["head"]["ref"],
        "baseRefName": full["base"]["ref"], "isDraft": full.get("draft", False),
        "mergeable": mergeable, "body": full.get("body"),
        "statusCheckRollup": check_rollup(repo, head),
    }
    detail = {
        "files": [{"path": f["filename"]} for f in gh_api_list(f"repos/{repo}/pulls/{n}/files")],
        "commits": [{"committedDate": (c.get("commit", {}).get("committer") or {}).get("date", "")}
                    for c in gh_api_list(f"repos/{repo}/pulls/{n}/commits")],
        "comments": [{"body": c.get("body", ""), "createdAt": c.get("created_at", ""), "url": c.get("html_url")}
                     for c in gh_api_list(f"repos/{repo}/issues/{n}/comments")],
        "reviews": [{"state": r.get("state"), "submittedAt": r.get("submitted_at", ""),
                     "author": {"login": (r.get("user") or {}).get("login", "?")}}
                    for r in gh_api_list(f"repos/{repo}/pulls/{n}/reviews")],
    }
    files = [f["path"] for f in detail["files"]]
    commits = detail["commits"]
    last_commit_at = max((c.get("committedDate", "") for c in commits), default="")

    info = {
        "number": n,
        "title": pr["title"],
        "url": pr["url"],
        "branch": pr["headRefName"],
        "base": pr["baseRefName"],
        "head": head,
        "draft": pr.get("isDraft", False),
        "mergeable": pr.get("mergeable", "UNKNOWN"),
        "ci": ci_state(pr.get("statusCheckRollup")),
        "factory_only": bool(files) and all(f.startswith("factory/") for f in files),
        "files_changed": len(files),
    }
    m = TASK_REF_RE.search(pr.get("body") or "") or re.match(r"^task/([a-z0-9-]+)$", pr["headRefName"])
    info["task"] = m.group(1) if m else None

    comments = detail.get("comments", [])
    verdicts = markers(comments, {"review"})
    evidence = markers(comments, {"evidence"})
    for kind, found in (("review", verdicts), ("evidence", evidence)):
        mk = found[-1] if found else None
        if mk:
            mk["current"] = factory_only_since(repo, mk["sha"], head, cache)
        info[kind] = mk
    # Defence rounds so far: how many times it has asked for changes.
    info["rounds"] = sum(1 for v in verdicts if v["result"] == "changes-requested")

    # Human GitHub reviews: latest per author.
    latest = {}
    for r in detail.get("reviews", []):
        if r.get("state") in ("APPROVED", "CHANGES_REQUESTED"):
            who = (r.get("author") or {}).get("login", "?")
            if who not in latest or r.get("submittedAt", "") > latest[who].get("submittedAt", ""):
                latest[who] = r
    blocking = [
        {"author": who, "at": r.get("submittedAt"), "pushed_since": last_commit_at > (r.get("submittedAt") or "")}
        for who, r in latest.items() if r["state"] == "CHANGES_REQUESTED"
    ]
    info["human_changes_requested"] = blocking
    info["human_approved"] = [who for who, r in latest.items() if r["state"] == "APPROVED"]
    info["stage"], info["why"] = classify(info)
    return info


def classify(p: dict):
    """Returns (stage, reason). Stages: merge, fix, review, finish, wait-ci, wait-human.
    fix = the Prosecution's turn, review = the Defence's turn."""
    rv, ev = p["review"], p["evidence"]
    if p["draft"]:
        return "finish", "draft PR"
    if p["mergeable"] == "CONFLICTING":
        return "fix", "merge conflict with the base branch"
    if p["ci"] == "failing":
        return "fix", "CI is failing"
    hc = p["human_changes_requested"]
    if any(not h["pushed_since"] for h in hc):
        return "fix", "a human reviewer requested changes"
    if hc:
        return "wait-human", "changes were pushed after a human change request; waiting for their re-review"
    if p["factory_only"]:
        if p["ci"] == "passing" or p["ci"] == "none":
            return "merge", "bookkeeping-only PR (factory/ files) with green CI"
        return "wait-ci", "bookkeeping-only PR waiting for CI"

    new_evidence = bool(ev and (not rv or (ev.get("at") or "") > (rv.get("at") or "")))
    if new_evidence and ev["result"] == "failed":
        return "fix", "Prosecution's turn: its own latest evidence FAILED; finish the job"
    if rv and rv["result"] == "passed" and rv["current"] and not new_evidence:
        if p["ci"] == "pending":
            return "wait-ci", "Defence passed it; CI still running"
        if p["mergeable"] == "UNKNOWN":
            return "wait-ci", "Defence passed it; GitHub is still computing mergeability"
        return "merge", "Defence passed the head commit, CI green"
    if new_evidence:
        if p["ci"] == "pending":
            return "wait-ci", "evidence posted; CI still running before the Defence's turn"
        if rv:
            return "review", (f"Defence's turn: new evidence since its {rv['result']} verdict on "
                              f"{rv['sha'][:7]} (check its asks and review the delta)")
        return "review", "Defence's turn: evidence posted, no verdict yet (full review)"
    if rv and rv["result"] == "changes-requested":
        return "fix", (f"Prosecution's turn: the Defence asked for changes (round {p['rounds']}); "
                       "no evidence answering them yet")
    if rv:  # passed, but commits were pushed after it and nobody posted evidence for them
        if p["ci"] == "pending":
            return "wait-ci", "commits pushed after the Defence passed it; CI still running"
        return "review", (f"Defence's turn: commits pushed after its passed verdict on "
                          f"{rv['sha'][:7]}; judge the delta")
    return "fix", "Prosecution's turn: no evidence and no verdict yet; post the evidence for this PR"


def github_state(offline: bool):
    out = {"available": False, "repo": None, "default_branch": None, "prs": [], "error": None,
           "task_pr_states": {}}
    if offline:
        out["error"] = "offline"
        return out
    if not shutil.which("gh"):
        out["error"] = "gh CLI not found"
        return out
    try:
        slug = repo_slug()
        repo = gh_api(f"repos/{slug}")
        out["repo"] = repo["full_name"]
        out["default_branch"] = repo["default_branch"]
        prs = gh_api_list(f"repos/{slug}/pulls?state=open")
        cache: dict = {}
        out["prs"] = [pr_state(out["repo"], pr, cache) for pr in prs]
        out["available"] = True
    except Exception as e:  # report, don't crash: the skill decides what to do
        out["error"] = str(e)
    return out


def pr_final_state(number: int):
    try:
        pr = gh_api(f"repos/{repo_slug()}/pulls/{number}")
        state = "MERGED" if pr.get("merged_at") else pr["state"].upper()  # open | closed
        return {"state": state, "mergedAt": pr.get("merged_at"), "url": pr["html_url"]}
    except Exception:
        return None


# --- git state -----------------------------------------------------------------------------

def sync_default_branch(default_branch: str | None, offline: bool) -> dict:
    out = _sync_default_branch(default_branch, offline)
    if out["detail"]:
        out["detail"] = " ".join(out["detail"].split())  # git's multi-line messages on one line
    return out


def _sync_default_branch(default_branch: str | None, offline: bool) -> dict:
    """Make the working tree the latest default branch, so the factory files read below are current.

    Fetches origin, then: on the default branch, fast-forwards it to origin; on another branch with a
    clean tree, switches to the default branch and fast-forwards. Never discards work: with
    uncommitted changes off the default branch, a detached HEAD with commits on no branch, a diverged
    default branch, or a fast-forward git refuses, it changes nothing and reports `blocked` (the decision then becomes `sync`)."""
    out = {"status": "skipped", "detail": None, "default_branch": default_branch}
    try:
        if not offline:
            fetched = subprocess.run(["git", "fetch", "--prune", "--quiet", "origin"], cwd=REPO_ROOT,
                                     capture_output=True, text=True, encoding="utf-8")
            if fetched.returncode != 0:
                out["detail"] = f"git fetch failed: {fetched.stderr.strip()}"
        if not default_branch:  # GitHub unreachable: fall back to origin/HEAD
            ref = run(["git", "symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD"], check=False).strip()
            default_branch = ref.removeprefix("origin/") or None
            out["default_branch"] = default_branch
        if not default_branch:
            out["detail"] = "default branch unknown (GitHub unreachable and no origin/HEAD)"
            return out
        remote = f"origin/{default_branch}"
        if run(["git", "rev-parse", "--verify", "--quiet", remote], check=False).strip() == "":
            out["detail"] = f"{remote} not found"
            return out

        current = run(["git", "rev-parse", "--abbrev-ref", "HEAD"]).strip()
        dirty = [l for l in run(["git", "status", "--porcelain"]).splitlines() if l.strip()]
        if current != default_branch:
            if current == "HEAD":  # detached: switching away would strand commits no ref contains
                held = run(["git", "for-each-ref", "--count=1", "--contains", "HEAD",
                            "refs/heads", "refs/remotes"], check=False).strip()
                if not held:
                    sha = run(["git", "rev-parse", "--short", "HEAD"]).strip()
                    out.update(status="blocked", detail=(
                        f"detached HEAD at {sha} has commits on no branch: can't switch to {default_branch}"))
                    return out
            if dirty:
                out.update(status="blocked", detail=(
                    f"on {current} with {len(dirty)} uncommitted change(s): can't switch to {default_branch}"))
                return out
            run(["git", "switch", "--quiet", default_branch])
            out["switched_from"] = current

        behind = int(run(["git", "rev-list", "--count", f"HEAD..{remote}"]).strip() or 0)
        ahead = int(run(["git", "rev-list", "--count", f"{remote}..HEAD"]).strip() or 0)
        if ahead:
            out.update(status="blocked", detail=(
                f"local {default_branch} has {ahead} commit(s) not on {remote}"
                + (f" and is {behind} behind" if behind else "")))
            return out
        if behind:
            merged = subprocess.run(["git", "merge", "--ff-only", "--quiet", remote], cwd=REPO_ROOT,
                                    capture_output=True, text=True, encoding="utf-8")
            if merged.returncode != 0:
                out.update(status="blocked", detail=(
                    f"{default_branch} is {behind} commit(s) behind {remote} and git refused to "
                    f"fast-forward: {merged.stderr.strip() or merged.stdout.strip()}"))
                return out
            out.update(status="pulled", detail=f"fast-forwarded {default_branch} by {behind} commit(s)")
        else:
            out["status"] = "up-to-date"
        if out.get("switched_from"):
            out["detail"] = f"switched from {out['switched_from']}" + (f"; {out['detail']}" if out["detail"] else "")
            if out["status"] == "up-to-date":
                out["status"] = "switched"
    except Exception as e:
        out.update(status="blocked", detail=str(e))
    return out


def git_state(default_branch: str | None, open_pr_branches: set[str]):
    out = {"current_branch": None, "dirty": [], "orphan_branches": []}
    try:
        out["current_branch"] = run(["git", "rev-parse", "--abbrev-ref", "HEAD"]).strip()
        out["dirty"] = [l for l in run(["git", "status", "--porcelain"]).splitlines() if l.strip()]
        if not default_branch:
            return out
        base = f"origin/{default_branch}"
        if run(["git", "rev-parse", "--verify", "--quiet", base], check=False).strip() == "":
            base = default_branch
        refs = run(["git", "for-each-ref", "--format=%(refname:short)", "refs/heads", "refs/remotes/origin"]).split()
        seen = set()
        for ref in refs:
            name = ref.removeprefix("origin/")
            if (name in ("HEAD", "origin", default_branch) or name in seen or name in open_pr_branches
                    or name.startswith("dependabot/")):
                continue
            ahead = run(["git", "rev-list", "--count", f"{base}..{ref}"], check=False).strip()
            if ahead.isdigit() and int(ahead) > 0:
                seen.add(name)
                out["orphan_branches"].append({"branch": name, "ref": ref, "ahead": int(ahead)})
    except Exception as e:
        out["error"] = str(e)
    return out


# --- the decision --------------------------------------------------------------------------

def prio(p):
    return PRIORITIES.index(p) if p in PRIORITIES else len(PRIORITIES)


def decide(lint_rep, summary, gh, git, task_prs):
    def act(action, target, reason, **extra):
        return {"action": action, "target": target, "reason": reason, **extra}

    # 0. sync: the factory files on disk aren't the latest default branch, so nothing below is reliable
    sync = git.get("sync") or {}
    if sync.get("status") == "blocked":
        return act("sync", sync.get("default_branch"), f"working tree isn't the latest default branch: {sync['detail']}")

    if lint_rep.errors:
        return act("fix-factory", "factory/", f"{len(lint_rep.errors)} lint error(s)", details=lint_rep.errors)

    # 2. reconcile
    for t in summary["in_review"] + summary["in_progress"]:
        st = task_prs.get(t["slug"])
        if st and st.get("state") in ("MERGED", "CLOSED"):
            return act("reconcile", t["path"],
                       f"task is {t['status']} but PR #{t.get('pr')} is {st['state'].lower()}",
                       pr=t.get("pr"), pr_state=st["state"])
    for d in summary["decided_decisions"]:
        if d["blocks_tasks"] == [] and d.get("_all_tasks_done"):
            return act("reconcile", d["path"], "decided decision whose tasks are all done: mark it implemented")

    prs = gh["prs"]
    by_stage = lambda stage: [p for p in prs if p["stage"] == stage]  # noqa: E731
    for stage in ("merge", "fix", "review"):
        hits = by_stage(stage)
        if hits:
            p = hits[0]
            rv, ev = p["review"] or {}, p["evidence"] or {}
            return act(stage, f"PR #{p['number']}", p["why"], pr=p["number"], url=p["url"],
                       branch=p["branch"], task=p["task"], head=p["head"],
                       turn={"merge": "defence", "review": "defence", "fix": "prosecution"}[stage],
                       rounds=p["rounds"], last_verdict=rv.get("result"), reviewed_sha=rv.get("sha"),
                       verdict_url=rv.get("url"), evidence_sha=ev.get("sha"), evidence_url=ev.get("url"))

    # 7. finish work in flight
    for p in by_stage("finish"):
        return act("finish", f"PR #{p['number']}", p["why"], pr=p["number"], url=p["url"],
                   branch=p["branch"], task=p["task"])
    for t in summary["in_progress"]:
        if not t.get("pr"):
            return act("finish", t["path"], "task is in progress with no PR yet", task=t["slug"],
                       branch=t.get("branch"))
    # Branches without a PR are listed for information only; they never pick the action.

    for p in by_stage("wait-ci"):
        return act("wait-ci", f"PR #{p['number']}", p["why"], pr=p["number"], url=p["url"])

    # 9. decided decisions with nothing carrying them out
    for d in summary["decided_decisions"]:
        if not d["blocks_tasks"]:
            return act("action-decision", d["path"], "decided, and no open task carries it out")

    # 10/11. open decisions vs ready work
    ready = summary["ready"]
    best_ready = prio(ready[0]["priority"]) if ready else len(PRIORITIES) + 1
    task_by = {t["slug"]: t for t in summary["waiting"]}
    blocking = []
    for d in summary["open_decisions"]:
        blocked = [task_by[s] for s in d["blocks_tasks"] if s in task_by]
        if blocked:
            blocking.append((min(prio(t["priority"]) for t in blocked), d))
    blocking.sort(key=lambda x: (x[0], x[1]["slug"]))
    if blocking and blocking[0][0] <= best_ready:
        level, d = blocking[0]
        return act("ask-decision", d["path"],
                   f"open decision blocks {PRIORITIES[level] if level < len(PRIORITIES) else 'unprioritised'} "
                   f"work: {', '.join(d['blocks_tasks'])}",
                   fallback=(ready[0]["path"] if ready else None))
    if ready:
        t = ready[0]
        return act("start-task", t["path"], f"top of the ready queue ({t['priority']})", task=t["slug"])
    return act("idle", None, "nothing in flight, ready queue empty"
               + ("; open decisions are waiting on a human" if summary["open_decisions"] else ""))


def build(offline: bool):
    # GitHub first (it doesn't read factory files), then bring the working tree to the latest
    # default branch, and only then read the factory files: otherwise a stale checkout picks
    # actions that were already done.
    gh = github_state(offline)
    sync = sync_default_branch(gh["default_branch"], offline)
    lint_rep = lint_mod.lint()
    summary = summarize_mod.build(None)

    # Final state of PRs that tasks point at (to reconcile merged/closed PRs).
    open_numbers = {p["number"] for p in gh["prs"]}
    task_prs = {}
    if gh["available"]:
        for t in summary["in_review"] + summary["in_progress"]:
            if t.get("pr") and t["pr"] not in open_numbers:
                st = pr_final_state(t["pr"])
                if st:
                    task_prs[t["slug"]] = st

    # Decided decisions whose linked tasks are all finished.
    from factory_lib import load_all
    tasks, decisions = load_all()
    status = {t.slug: t.status for t in tasks}
    for d in summary["decided_decisions"]:
        rec = next(x for x in decisions if x.slug == d["slug"])
        linked = rec.list("tasks")
        d["_all_tasks_done"] = bool(linked) and all(status.get(s) in ("done", "wontfix") for s in linked)

    git = git_state(gh["default_branch"] or sync["default_branch"], {p["branch"] for p in gh["prs"]})
    git["sync"] = sync
    nxt = decide(lint_rep, summary, gh, git, task_prs)
    return {
        "next": nxt,
        "github": gh,
        "git": git,
        "factory": {k: summary[k] for k in (
            "counts", "in_review", "in_progress", "blocked", "decided_decisions", "open_decisions",
            "ready", "waiting")},
        "lint": {"errors": lint_rep.errors, "warnings": lint_rep.warnings},
    }


def print_text(s):
    gh, git, f, n = s["github"], s["git"], s["factory"], s["next"]
    print("FACTORY STATE")
    if gh["available"]:
        print(f"GitHub: {gh['repo']} (default branch {gh['default_branch']}) — "
              f"{len(gh['prs'])} open PR(s)")
    else:
        print(f"GitHub: unavailable ({gh['error']})")
    print(f"Git: on {git.get('current_branch')}" + (f", {len(git['dirty'])} uncommitted change(s)" if git["dirty"] else ", clean"))
    sync = git.get("sync") or {}
    print(f"Sync: {sync.get('status')}" + (f" ({sync['detail']})" if sync.get("detail") else ""))
    for p in gh["prs"]:
        rv = f"{p['review']['result']}@{p['review']['sha'][:7]}" if p["review"] else "none"
        ev = f"{p['evidence']['result']}@{p['evidence']['sha'][:7]}" if p["evidence"] else "none"
        print(f"  PR #{p['number']} {p['title']} [{p['branch']} -> {p['base']}] head={p['head'][:7]}")
        print(f"     ci={p['ci']} mergeable={p['mergeable']} verdict={rv} evidence={ev} rounds={p['rounds']}"
              f"{' draft' if p['draft'] else ''}{' factory-only' if p['factory_only'] else ''}"
              f" task={p['task'] or '-'}  => {p['stage']}: {p['why']}")
    for b in git["orphan_branches"]:
        print(f"  branch {b['branch']}: {b['ahead']} commit(s) ahead, no PR (informational)")
    c = f["counts"]
    print("Tasks: " + ", ".join(f"{v} {k}" for k, v in c["tasks"].items())
          + " | Decisions: " + ", ".join(f"{v} {k}" for k, v in c["decisions"].items()))
    print(f"Ready queue: {', '.join(t['slug'] for t in f['ready'][:5]) or '(empty)'}")
    print(f"Open decisions: {', '.join(d['slug'] for d in f['open_decisions']) or '(none)'}")
    if s["lint"]["errors"]:
        print(f"Lint: {len(s['lint']['errors'])} error(s)")
    print(f"\nNEXT: {n['action']}" + (f" -> {n['target']}" if n.get("target") else ""))
    print(f"  why: {n['reason']}")
    if n.get("turn"):
        print(f"  turn: {n['turn']}")
    if n.get("action") == "review" and n.get("reviewed_sha"):
        print(f"  scoped review: previous verdict {n['verdict_url']}; delta {n['reviewed_sha'][:7]}..{n['head'][:7]}")
    if n.get("fallback"):
        print(f"  if the human can't decide now: start-task -> {n['fallback']}")


def main():
    use_utf8_stdout()
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--json", action="store_true")
    ap.add_argument("--offline", action="store_true", help="don't call GitHub")
    args = ap.parse_args()
    s = build(args.offline)
    if args.json:
        for d in s["factory"]["decided_decisions"]:
            d.pop("_all_tasks_done", None)
        print(json.dumps(s, indent=2, default=str))
    else:
        print_text(s)


if __name__ == "__main__":
    main()
