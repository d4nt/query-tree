#!/usr/bin/env python3
"""The issue bot's view of GitHub: which open issues need attention since its last run, and why.

    python factory/scripts/issues.py                 # human-readable list
    python factory/scripts/issues.py --json          # machine-readable (used by /issue-bot)
    python factory/scripts/issues.py --ensure-labels # create any missing issue-bot labels first

There is no state file. Every comment the bot posts starts with a marker naming what it did:

    <!-- issue-bot:<kind> -->      kind: ask | reminder | update | decision | backlog | wontdo |
                                         cannot-reproduce | no-response | duplicate | resolved

"Since the last run" means since the issue's latest marker. Comments without a marker are people
(the reporter, the maintainer, anyone else). Comments from GitHub apps ("[bot]" logins) are ignored.

Each open issue gets one `needs` value, the first rule that matches:

    reopened         labelled spam but open (only a maintainer can reopen a locked spam issue)
    new              no marker yet: never triaged
    updated          a person commented, or the body was edited, after the latest marker
    reopened         the latest marker closed the issue (wontdo, cannot-reproduce, no-response,
                     duplicate, resolved), yet it's open again
    no-response      waiting-on-reporter, and the latest `ask` is 30+ days old
    remind           waiting-on-reporter, the latest `ask` is 14+ days old, no reminder since
    decision-made    waiting-on-decision, and a linked decision is no longer open
    backlog-done     backlog, and every linked task is done (some may be wontfix)
    backlog-wontfix  backlog, and every linked task is wontfix
    unlinked         backlog or waiting-on-decision, but no factory file links the issue
    quiet            nothing to do this run

Links between issues and factory files come from the `github_issue` front matter of tasks and
decisions.
"""

from __future__ import annotations

import argparse
import datetime as dt
import json
import re
import shutil
import subprocess
import sys

from factory_lib import FACTORY, issue_numbers, load_all, use_utf8_stdout

REPO_ROOT = FACTORY.parent
MARKER_RE = re.compile(r"<!--\s*issue-bot:([a-z-]+)\s*-->")
CLOSING_KINDS = {"wontdo", "cannot-reproduce", "no-response", "duplicate", "resolved"}
ASK_CLOSE_DAYS = 30
ASK_REMIND_DAYS = 14

# name -> (colour, description). State labels: an issue carries at most one of them.
STATE_LABELS = {
    "triage": ("fbca04", "issue-bot: new, being looked at"),
    "waiting-on-reporter": ("d4c5f9", "issue-bot: asked the reporter for more information"),
    "waiting-on-decision": ("c5def5", "issue-bot: needs a maintainer decision"),
    "backlog": ("0e8a16", "issue-bot: reproduced/agreed; tracked by a task in factory/tasks"),
    "wontfix": ("ffffff", "This will not be worked on"),
    "cannot-reproduce": ("bfd4f2", "issue-bot: could not reproduce or understand the report"),
    "no-response": ("e4e669", "issue-bot: closed after 30 days without a reply"),
    "spam": ("000000", "issue-bot: closed and locked as spam"),
}
TOPIC_LABELS = {
    "bug": ("d73a4a", "Something isn't working"),
    "enhancement": ("a2eeef", "New feature or request"),
    "question": ("d876e3", "Further information is requested"),
    "documentation": ("0075ca", "Improvements or additions to documentation"),
    "duplicate": ("cfd3d7", "This issue or pull request already exists"),
    "security": ("b60205", "Security-related: handle with care"),
    "accessibility": ("f143ab", "Barrier affecting people with disabilities"),
    "ui": ("5319e7", "The React SPA: pages, builder, wizard, charts"),
    "api": ("1d76db", "The /api/v1 JSON API"),
    "engine": ("006b75", "Query engine / SQL generation"),
    "database": ("0052cc", "Connecting to MSSQL, PostgreSQL or MySQL (incl. SSH)"),
    "scheduling": ("bfdadc", "Scheduled reports and email"),
    "deployment": ("c2e0c6", "Docker, configuration, hosting, upgrades"),
}

QUERY = """
query($owner: String!, $name: String!, $cursor: String) {
  repository(owner: $owner, name: $name) {
    issues(states: OPEN, first: 50, after: $cursor, orderBy: {field: CREATED_AT, direction: ASC}) {
      pageInfo { hasNextPage endCursor }
      nodes {
        number title url createdAt lastEditedAt authorAssociation
        author { login }
        labels(first: 30) { nodes { name } }
        comments(last: 100) {
          totalCount
          nodes { author { login } authorAssociation body createdAt url }
        }
      }
    }
  }
}
"""


def gh(args: list[str]) -> str:
    res = subprocess.run(["gh", *args], cwd=REPO_ROOT, capture_output=True, text=True, encoding="utf-8")
    if res.returncode != 0:
        raise RuntimeError(f"gh {' '.join(args[:2])} failed: {res.stderr.strip() or res.stdout.strip()}")
    return res.stdout


def parse_time(s: str | None) -> dt.datetime | None:
    return dt.datetime.fromisoformat(s.replace("Z", "+00:00")) if s else None


def fetch_issues(repo: str) -> list[dict]:
    owner, name = repo.split("/", 1)
    issues, cursor = [], None
    while True:
        args = ["api", "graphql", "-f", f"query={QUERY}", "-F", f"owner={owner}", "-F", f"name={name}"]
        if cursor:
            args += ["-F", f"cursor={cursor}"]
        page = json.loads(gh(args))["data"]["repository"]["issues"]
        issues += page["nodes"]
        if not page["pageInfo"]["hasNextPage"]:
            return issues
        cursor = page["pageInfo"]["endCursor"]


def ensure_labels(repo: str) -> list[str]:
    existing = {l["name"] for l in json.loads(gh(["label", "list", "--repo", repo, "--limit", "200",
                                                  "--json", "name"]))}
    created = []
    for name, (colour, desc) in {**STATE_LABELS, **TOPIC_LABELS}.items():
        if name not in existing:
            gh(["label", "create", name, "--repo", repo, "--color", colour, "--description", desc])
            created.append(name)
    return created


def links() -> tuple[dict, dict]:
    """issue number -> [{slug, status, path}] for tasks and for decisions."""
    tasks, decisions = load_all()
    by_task: dict[int, list] = {}
    by_decision: dict[int, list] = {}
    for recs, out in ((tasks, by_task), (decisions, by_decision)):
        for r in recs:
            for n in issue_numbers(r):
                out.setdefault(n, []).append({"slug": r.slug, "status": r.status, "path": r.rel()})
    return by_task, by_decision


def assess(issue: dict, now: dt.datetime, by_task: dict, by_decision: dict) -> dict:
    labels = sorted(l["name"] for l in issue["labels"]["nodes"])
    reporter = (issue.get("author") or {}).get("login")
    markers, people = [], []
    for c in issue["comments"]["nodes"]:
        login = (c.get("author") or {}).get("login") or "ghost"
        kinds = MARKER_RE.findall(c.get("body") or "")
        at = parse_time(c["createdAt"])
        if kinds:
            markers.append({"kind": kinds[0], "at": at, "url": c["url"]})
        elif not login.endswith("[bot]"):
            people.append({"login": login, "association": c.get("authorAssociation"), "at": at,
                           "url": c["url"], "is_reporter": login == reporter})
    last = markers[-1] if markers else None
    since = [p for p in people if not last or p["at"] > last["at"]]
    edited = parse_time(issue.get("lastEditedAt"))
    body_edited = bool(last and edited and edited > last["at"])
    state = [l for l in labels if l in STATE_LABELS]
    tasks = by_task.get(issue["number"], [])
    decisions = by_decision.get(issue["number"], [])
    asks = [m for m in markers if m["kind"] == "ask"]
    last_ask = asks[-1] if asks else None
    ask_days = (now - last_ask["at"]).days if last_ask else None
    reminded = bool(last_ask and any(m["kind"] == "reminder" and m["at"] > last_ask["at"] for m in markers))

    def verdict():
        if "spam" in labels:
            return "reopened", "open again after being closed as spam"
        if not last:
            return "new", "no issue-bot comment yet"
        if since or body_edited:
            who = sorted({("reporter " if p["is_reporter"] else "") + f"{p['login']} ({p['association'].lower()})"
                          for p in since})
            parts = ([f"{len(since)} new comment(s) from {', '.join(who)}"] if since else []) + \
                    (["the issue body was edited"] if body_edited else [])
            return "updated", "; ".join(parts) + f" since the last issue-bot comment ({last['kind']})"
        if last["kind"] in CLOSING_KINDS:
            return "reopened", f"open again after issue-bot closed it ({last['kind']})"
        if "waiting-on-reporter" in state and last_ask:
            if ask_days >= ASK_CLOSE_DAYS:
                return "no-response", f"asked {ask_days} days ago, no reply"
            if ask_days >= ASK_REMIND_DAYS and not reminded:
                return "remind", f"asked {ask_days} days ago, no reply, not yet reminded"
        if "waiting-on-decision" in state:
            if not decisions:
                return "unlinked", "waiting-on-decision but no decision file links this issue"
            settled = [d for d in decisions if d["status"] != "open"]
            if settled:
                return "decision-made", ", ".join(f"{d['slug']} is {d['status']}" for d in settled)
        if "backlog" in state:
            if not tasks:
                return "unlinked", "backlog but no task file links this issue"
            statuses = {t["status"] for t in tasks}
            if statuses == {"wontfix"}:
                return "backlog-wontfix", "every linked task is wontfix"
            if statuses <= {"done", "wontfix"}:
                return "backlog-done", "every linked task is done"
        return "quiet", "nothing new"

    needs, why = verdict()
    iso = lambda d: d.isoformat() if d else None
    return {
        "number": issue["number"], "title": issue["title"], "url": issue["url"],
        "reporter": reporter, "reporter_association": issue.get("authorAssociation"),
        "created": issue["createdAt"], "labels": labels, "state_labels": state,
        "comments": issue["comments"]["totalCount"],
        "last_bot": {"kind": last["kind"], "at": iso(last["at"]), "url": last["url"]} if last else None,
        "new_comments": [{**p, "at": iso(p["at"])} for p in since],
        "body_edited_since_bot": body_edited,
        "last_ask_days": ask_days, "reminded": reminded,
        "tasks": tasks, "decisions": decisions,
        "needs": needs, "why": why,
    }


ORDER = ["updated", "reopened", "new", "decision-made", "backlog-done", "backlog-wontfix", "no-response",
         "remind", "unlinked", "quiet"]


def main():
    use_utf8_stdout()
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--json", action="store_true")
    ap.add_argument("--ensure-labels", action="store_true", help="create missing issue-bot labels")
    args = ap.parse_args()
    if not shutil.which("gh"):
        sys.exit("gh CLI not found: the issue bot needs an authenticated gh")
    repo = json.loads(gh(["repo", "view", "--json", "nameWithOwner"]))["nameWithOwner"]
    created = ensure_labels(repo) if args.ensure_labels else []
    now = dt.datetime.now(dt.timezone.utc)
    by_task, by_decision = links()
    issues = [assess(i, now, by_task, by_decision) for i in fetch_issues(repo)]
    issues.sort(key=lambda i: (ORDER.index(i["needs"]), "security" not in i["labels"], i["number"]))
    if args.json:
        print(json.dumps({"repo": repo, "now": now.isoformat(), "labels_created": created,
                          "issues": issues}, indent=2))
        return
    print(f"ISSUES {repo} — {len(issues)} open, as of {now:%Y-%m-%d %H:%M} UTC")
    if created:
        print(f"Created labels: {', '.join(created)}")
    for i in issues:
        state = ",".join(i["state_labels"]) or "-"
        links_ = ", ".join(t["slug"] + f" ({t['status']})" for t in i["tasks"] + i["decisions"])
        print(f"  #{i['number']} [{state}] {i['title']}")
        print(f"     => {i['needs']}: {i['why']}" + (f"  | links: {links_}" if links_ else ""))
    todo = [i for i in issues if i["needs"] != "quiet"]
    print(f"\n{len(todo)} issue(s) need attention" + (": " + ", ".join(f"#{i['number']} {i['needs']}" for i in todo)
                                                     if todo else ""))


if __name__ == "__main__":
    main()
