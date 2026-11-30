#!/usr/bin/env python3
"""The factory's state machine: gather state (factory files + GitHub + git) and pick ONE next action.

    python factory/scripts/next.py           # human-readable state + the chosen action
    python factory/scripts/next.py --json    # machine-readable (used by /software-factory)
    python factory/scripts/next.py --offline # skip GitHub (factory files + local git only)

Actions, in priority order ("pull from the right": finish work in flight before starting more).
The first rule that matches wins:

     1. fix-factory      lint.py reports errors in factory/ files
     2. reconcile        a task's PR was merged/closed but the task wasn't updated, or a decided
                         decision's tasks are all done (mark it implemented)
     3. merge            open PR: CI green, mergeable, review PASSED and test evidence PASSED for
                         its head commit, no human change request outstanding
                         (a PR touching only factory/ needs only green CI)
     4. fix              open PR: CI failing, merge conflict, review CHANGES REQUESTED, test
                         evidence FAILED, or a human requested changes and nothing was pushed since
     5. test             open PR: review passed for its head commit, no test evidence for it
     6. review           open PR: no review for its head commit
     7. finish           a draft PR, an in-progress task, or a branch with commits and no PR
     8. wait-ci          open PR whose only missing piece is CI still running
     9. triage-issue     an open GitHub issue that no task or decision links to
    10. action-decision  a decided decision with no open tasks carrying it out
    11. ask-decision     an open decision blocks a task at least as important as the best ready task
    12. start-task       the first task in the ready queue (see summarize.py)
    13. idle             nothing to do

Review / test evidence are PR comments containing a marker (the factory skill writes them):

    <!-- factory:review result=passed sha=<head sha> -->
    <!-- factory:review result=changes-requested sha=<head sha> -->
    <!-- factory:test result=passed sha=<head sha> -->
    <!-- factory:test result=failed sha=<head sha> -->

A marker counts for the PR's current head when its sha IS the head, or when every commit after it
touches only factory/ files (bookkeeping doesn't invalidate a review).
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
    r"<!--\s*factory:(review|test)\s+result=(passed|changes-requested|failed)\s+sha=([0-9a-fA-F]{7,40})\s*-->"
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


def latest_marker(comments, kind):
    found = None
    for c in sorted(comments, key=lambda c: c.get("createdAt", "")):
        for m in MARKER_RE.finditer(c.get("body", "")):
            if m.group(1) == kind:
                found = {"result": m.group(2), "sha": m.group(3), "at": c.get("createdAt"), "url": c.get("url")}
    return found


def pr_state(repo: str, pr: dict, cache: dict) -> dict:
    n = pr["number"]
    detail = gh_json(["pr", "view", str(n), "--json", "comments,reviews,files,commits"])
    head = pr["headRefOid"]
    files = [f["path"] for f in detail.get("files", [])]
    commits = detail.get("commits", [])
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

    for kind in ("review", "test"):
        mk = latest_marker(detail.get("comments", []), kind)
        if mk:
            mk["current"] = factory_only_since(repo, mk["sha"], head, cache)
        info[kind] = mk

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
    """Returns (stage, reason). Stages: merge, fix, test, review, finish, wait-ci, wait-human."""
    rv, ts = p["review"], p["test"]
    if p["draft"]:
        return "finish", "draft PR"
    if p["mergeable"] == "CONFLICTING":
        return "fix", "merge conflict with the base branch"
    if p["ci"] == "failing":
        return "fix", "CI is failing"
    hc = p["human_changes_requested"]
    if any(not h["pushed_since"] for h in hc):
        return "fix", "a human reviewer requested changes"
    if rv and rv["result"] == "changes-requested" and rv["current"]:
        return "fix", "factory review requested changes"
    if ts and ts["result"] == "failed" and ts["current"]:
        return "fix", "test evidence FAILED"
    if hc:
        return "wait-human", "changes were pushed after a human change request; waiting for their re-review"
    if p["factory_only"]:
        if p["ci"] == "passing" or p["ci"] == "none":
            return "merge", "bookkeeping-only PR (factory/ files) with green CI"
        return "wait-ci", "bookkeeping-only PR waiting for CI"
    review_ok = bool(rv and rv["result"] == "passed" and rv["current"])
    test_ok = bool(ts and ts["result"] == "passed" and ts["current"])
    if not review_ok:
        why = "review is for an older commit" if rv else "no review yet"
        return "review", why
    if not test_ok:
        why = "test evidence is for an older commit" if ts else "no test evidence yet"
        return "test", why
    if p["ci"] == "pending":
        return "wait-ci", "reviewed and tested; CI still running"
    if p["mergeable"] == "UNKNOWN":
        return "wait-ci", "reviewed and tested; GitHub is still computing mergeability"
    return "merge", "CI green, review passed, test evidence passed"


def github_state(offline: bool):
    out = {"available": False, "repo": None, "default_branch": None, "prs": [], "issues": [], "error": None,
           "task_pr_states": {}}
    if offline:
        out["error"] = "offline"
        return out
    if not shutil.which("gh"):
        out["error"] = "gh CLI not found"
        return out
    try:
        repo = gh_json(["repo", "view", "--json", "nameWithOwner,defaultBranchRef"])
        out["repo"] = repo["nameWithOwner"]
        out["default_branch"] = repo["defaultBranchRef"]["name"]
        prs = gh_json([
            "pr", "list", "--state", "open", "--limit", "50", "--json",
            "number,title,url,headRefName,baseRefName,headRefOid,isDraft,mergeable,statusCheckRollup,body",
        ])
        cache: dict = {}
        out["prs"] = [pr_state(out["repo"], pr, cache) for pr in prs]
        out["issues"] = gh_json([
            "issue", "list", "--state", "open", "--limit", "100", "--json", "number,title,url,labels,createdAt",
        ])
        out["available"] = True
    except Exception as e:  # report, don't crash: the skill decides what to do
        out["error"] = str(e)
    return out


def pr_final_state(number: int):
    try:
        return gh_json(["pr", "view", str(number), "--json", "state,mergedAt,url"])
    except Exception:
        return None


# --- git state -----------------------------------------------------------------------------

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
            if name in ("HEAD", "origin", default_branch) or name in seen or name in open_pr_branches:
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
    for stage in ("merge", "fix", "test", "review"):
        hits = by_stage(stage)
        if hits:
            p = hits[0]
            return act(stage, f"PR #{p['number']}", p["why"], pr=p["number"], url=p["url"],
                       branch=p["branch"], task=p["task"])

    # 7. finish work in flight
    for p in by_stage("finish"):
        return act("finish", f"PR #{p['number']}", p["why"], pr=p["number"], url=p["url"],
                   branch=p["branch"], task=p["task"])
    for t in summary["in_progress"]:
        if not t.get("pr"):
            return act("finish", t["path"], "task is in progress with no PR yet", task=t["slug"],
                       branch=t.get("branch"))
    for b in git["orphan_branches"]:
        return act("finish", f"branch {b['branch']}",
                   f"{b['ahead']} commit(s) not on the default branch and no open PR", branch=b["branch"])

    for p in by_stage("wait-ci"):
        return act("wait-ci", f"PR #{p['number']}", p["why"], pr=p["number"], url=p["url"])

    # 9. triage issues
    known = set(summary["known_github_issues"])
    for issue in gh["issues"]:
        labels = {l.get("name") for l in issue.get("labels", [])}
        if issue["number"] not in known and not labels & {"wontfix", "duplicate", "invalid", "question"}:
            return act("triage-issue", f"issue #{issue['number']}", issue["title"],
                       issue=issue["number"], url=issue["url"])

    # 10. decided decisions with nothing carrying them out
    for d in summary["decided_decisions"]:
        if not d["blocks_tasks"]:
            return act("action-decision", d["path"], "decided, and no open task carries it out")

    # 11/12. open decisions vs ready work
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
    return act("idle", None, "nothing in flight, no issues to triage, ready queue empty"
               + ("; open decisions are waiting on a human" if summary["open_decisions"] else ""))


def build(offline: bool):
    lint_rep = lint_mod.lint()
    summary = summarize_mod.build(None)
    gh = github_state(offline)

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

    if not offline:
        run(["git", "fetch", "--prune", "--quiet", "origin"], check=False)
    git = git_state(gh["default_branch"], {p["branch"] for p in gh["prs"]})
    nxt = decide(lint_rep, summary, gh, git, task_prs)
    return {
        "next": nxt,
        "github": gh,
        "git": git,
        "factory": {k: summary[k] for k in (
            "counts", "in_review", "in_progress", "blocked", "decided_decisions", "open_decisions",
            "ready", "waiting", "known_github_issues")},
        "lint": {"errors": lint_rep.errors, "warnings": lint_rep.warnings},
    }


def print_text(s):
    gh, git, f, n = s["github"], s["git"], s["factory"], s["next"]
    print("FACTORY STATE")
    if gh["available"]:
        print(f"GitHub: {gh['repo']} (default branch {gh['default_branch']}) — "
              f"{len(gh['prs'])} open PR(s), {len(gh['issues'])} open issue(s)")
    else:
        print(f"GitHub: unavailable ({gh['error']})")
    print(f"Git: on {git.get('current_branch')}" + (f", {len(git['dirty'])} uncommitted change(s)" if git["dirty"] else ", clean"))
    for p in gh["prs"]:
        rv = p["review"]["result"] + ("" if p["review"]["current"] else " (stale)") if p["review"] else "none"
        ts = p["test"]["result"] + ("" if p["test"]["current"] else " (stale)") if p["test"] else "none"
        print(f"  PR #{p['number']} {p['title']} [{p['branch']} -> {p['base']}]")
        print(f"     ci={p['ci']} mergeable={p['mergeable']} review={rv} test={ts}"
              f"{' draft' if p['draft'] else ''}{' factory-only' if p['factory_only'] else ''}"
              f" task={p['task'] or '-'}  => {p['stage']}: {p['why']}")
    for b in git["orphan_branches"]:
        print(f"  branch {b['branch']}: {b['ahead']} commit(s) ahead, no PR")
    tracked = set(f["known_github_issues"])
    for i in gh["issues"]:
        print(f"  issue #{i['number']} {i['title']}" + ("  (tracked)" if i["number"] in tracked else "  (untracked)"))
    c = f["counts"]
    print("Tasks: " + ", ".join(f"{v} {k}" for k, v in c["tasks"].items())
          + " | Decisions: " + ", ".join(f"{v} {k}" for k, v in c["decisions"].items()))
    print(f"Ready queue: {', '.join(t['slug'] for t in f['ready'][:5]) or '(empty)'}")
    print(f"Open decisions: {', '.join(d['slug'] for d in f['open_decisions']) or '(none)'}")
    if s["lint"]["errors"]:
        print(f"Lint: {len(s['lint']['errors'])} error(s)")
    print(f"\nNEXT: {n['action']}" + (f" -> {n['target']}" if n.get("target") else ""))
    print(f"  why: {n['reason']}")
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
