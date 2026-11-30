#!/usr/bin/env python3
"""Summarise the factory: work in flight, open decisions, and the queue of ready tasks.

    python factory/scripts/summarize.py                  # human-readable
    python factory/scripts/summarize.py --json           # machine-readable (used by /software-factory)
    python factory/scripts/summarize.py --initiative engine-review
    python factory/scripts/summarize.py --all            # include done / wontfix / implemented

A task is *ready* when it is `todo`, every task in `depends_on` is done (or wontfix), and no
decision in `decisions` is still `open`. Ready tasks are ordered by priority, then phase, then
slug — the first one is what the factory picks up next if nothing is in flight.
"""

from __future__ import annotations

import argparse
import json
from collections import Counter

from factory_lib import (
    DECISION_STATUSES, PRIORITIES, TASK_STATUSES, issue_numbers, load_all, use_utf8_stdout,
)

FINISHED = {"done", "wontfix"}


def sort_key(t):
    pr = t.get("priority", "p9")
    return (PRIORITIES.index(pr) if pr in PRIORITIES else 9, t.get("phase", 99), t.slug)


def build(initiative: str | None):
    tasks, decisions = load_all()
    task_by = {t.slug: t for t in tasks}
    decision_by = {d.slug: d for d in decisions}
    broken = [r.rel() for r in tasks + decisions if r.parse_error]
    tasks = [t for t in tasks if not t.parse_error]
    decisions = [d for d in decisions if not d.parse_error]
    if initiative:
        tasks = [t for t in tasks if t.get("initiative") == initiative]
        decisions = [d for d in decisions if d.get("initiative") == initiative]

    def task_info(t, **extra):
        info = {
            "slug": t.slug,
            "title": t.title,
            "status": t.status,
            "priority": t.get("priority"),
            "initiative": t.get("initiative"),
            "phase": t.get("phase"),
            "path": t.rel(),
        }
        for key in ("pr", "branch", "use_case"):
            if t.get(key) is not None:
                info[key] = t.get(key)
        if issue_numbers(t):
            info["github_issues"] = issue_numbers(t)
        info.update(extra)
        return info

    def waiting_on(t):
        deps = [s for s in t.list("depends_on") if s in task_by and task_by[s].status not in FINISHED]
        decs = [s for s in t.list("decisions") if s in decision_by and decision_by[s].status == "open"]
        return deps, decs

    ready, waiting = [], []
    for t in sorted((t for t in tasks if t.status == "todo"), key=sort_key):
        deps, decs = waiting_on(t)
        if deps or decs:
            waiting.append(task_info(t, waiting_on_tasks=deps, waiting_on_decisions=decs))
        else:
            ready.append(task_info(t))

    def decision_info(d):
        blocks = sorted(
            t.slug for t in tasks
            if d.slug in t.list("decisions") and t.status not in FINISHED
        )
        info = {"slug": d.slug, "title": d.title, "status": d.status, "path": d.rel(), "blocks_tasks": blocks}
        if d.get("decided"):
            info["decided"] = d.get("decided")
        if issue_numbers(d):
            info["github_issues"] = issue_numbers(d)
        return info

    return {
        "counts": {
            "tasks": {s: n for s, n in Counter(t.status for t in tasks).items()},
            "decisions": {s: n for s, n in Counter(d.status for d in decisions).items()},
        },
        "in_review": [task_info(t) for t in sorted(tasks, key=sort_key) if t.status == "in-review"],
        "in_progress": [task_info(t) for t in sorted(tasks, key=sort_key) if t.status == "in-progress"],
        "blocked": [task_info(t) for t in sorted(tasks, key=sort_key) if t.status == "blocked"],
        "decided_decisions": [decision_info(d) for d in decisions if d.status == "decided"],
        "open_decisions": [decision_info(d) for d in decisions if d.status == "open"],
        "ready": ready,
        "waiting": waiting,
        "finished_tasks": [task_info(t) for t in tasks if t.status in FINISHED],
        "implemented_decisions": [decision_info(d) for d in decisions if d.status in ("implemented", "superseded")],
        "known_github_issues": sorted({n for r in tasks + decisions for n in issue_numbers(r)}),
        "unparseable_files": broken,
    }


def fmt_task(t):
    bits = [t["priority"] or "--"]
    if t.get("phase") is not None:
        bits.append(f"phase {t['phase']}")
    bits.append(t["initiative"] or "-")
    extra = []
    if t.get("pr"):
        extra.append(f"PR #{t['pr']}")
    if t.get("branch"):
        extra.append(f"branch {t['branch']}")
    if t.get("github_issues"):
        extra.append("issue " + ", ".join(f"#{n}" for n in t["github_issues"]))
    if t.get("waiting_on_tasks"):
        extra.append("after " + ", ".join(t["waiting_on_tasks"]))
    if t.get("waiting_on_decisions"):
        extra.append("needs decision " + ", ".join(t["waiting_on_decisions"]))
    tail = f"  ({'; '.join(extra)})" if extra else ""
    return f"  - {t['slug']}: {t['title']}  [{' · '.join(str(b) for b in bits)}]{tail}"


def fmt_decision(d):
    tail = f"  (blocks {', '.join(d['blocks_tasks'])})" if d["blocks_tasks"] else ""
    when = f" — decided {d['decided']}" if d.get("decided") else ""
    return f"  - {d['slug']}: {d['title']}{when}{tail}"


def print_text(s, show_all: bool, limit: int):
    tc, dc = s["counts"]["tasks"], s["counts"]["decisions"]
    print("FACTORY SUMMARY")
    print("Tasks:     " + ", ".join(f"{tc.get(k, 0)} {k}" for k in TASK_STATUSES if tc.get(k)) or "Tasks: none")
    print("Decisions: " + ", ".join(f"{dc.get(k, 0)} {k}" for k in DECISION_STATUSES if dc.get(k)) or "Decisions: none")
    if s["unparseable_files"]:
        print("\n!! Unparseable files (run lint.py): " + ", ".join(s["unparseable_files"]))

    sections = [
        ("In review (finish these first)", s["in_review"], fmt_task),
        ("In progress", s["in_progress"], fmt_task),
        ("Blocked", s["blocked"], fmt_task),
        ("Decided, not yet implemented (action these)", s["decided_decisions"], fmt_decision),
        ("Open decisions (need a human call)", s["open_decisions"], fmt_decision),
    ]
    for heading, items, fmt in sections:
        if items:
            print(f"\n{heading}:")
            for item in items:
                print(fmt(item))

    print(f"\nReady queue ({len(s['ready'])}):")
    for t in s["ready"][: (None if show_all else limit)]:
        print(fmt_task(t))
    if not show_all and len(s["ready"]) > limit:
        print(f"  … {len(s['ready']) - limit} more (--all)")
    if not s["ready"]:
        print("  (empty)")

    if s["waiting"]:
        print(f"\nWaiting on other work ({len(s['waiting'])}):")
        for t in s["waiting"]:
            print(fmt_task(t))

    if show_all:
        if s["finished_tasks"]:
            print("\nFinished tasks:")
            for t in s["finished_tasks"]:
                print(fmt_task(t) + f"  <{t['status']}>")
        if s["implemented_decisions"]:
            print("\nImplemented / superseded decisions:")
            for d in s["implemented_decisions"]:
                print(fmt_decision(d) + f"  <{d['status']}>")

    issues = s["known_github_issues"]
    print("\nGitHub issues already tracked: " + (", ".join(f"#{n}" for n in issues) if issues else "none"))


def main():
    use_utf8_stdout()
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--json", action="store_true", help="print JSON")
    ap.add_argument("--all", action="store_true", help="include finished work and the whole ready queue")
    ap.add_argument("--initiative", help="only this initiative")
    ap.add_argument("--limit", type=int, default=10, help="ready tasks to show (default 10)")
    args = ap.parse_args()

    s = build(args.initiative)
    if args.json:
        if not args.all:
            s.pop("finished_tasks")
            s.pop("implemented_decisions")
        print(json.dumps(s, indent=2))
    else:
        print_text(s, args.all, args.limit)


if __name__ == "__main__":
    main()
