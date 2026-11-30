#!/usr/bin/env python3
"""Create a task or decision file from the template.

    python factory/scripts/new.py task "Fix the Next24Hours filter" --initiative engine-review --priority p1
    python factory/scripts/new.py task "Crash on empty report" --initiative bugs --issue 42
    python factory/scripts/new.py decision "How to version the query JSON" --task versioned-query-schema

The slug is derived from the title unless --slug is given. Prints the new file's path; fill in
the body sections afterwards, then run lint.py.
"""

from __future__ import annotations

import argparse
import datetime as dt
import re
import sys

from factory_lib import DECISIONS_DIR, PRIORITIES, SLUG_RE, TASKS_DIR, use_utf8_stdout


def slugify(title: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "-", title.lower()).strip("-")
    return re.sub(r"-{2,}", "-", s)[:60].rstrip("-")


def yaml_list(items):
    return "[" + ", ".join(items) + "]" if items else "[]"


def main():
    use_utf8_stdout()
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("kind", choices=["task", "decision"])
    ap.add_argument("title")
    ap.add_argument("--slug")
    ap.add_argument("--initiative", help="initiative slug (required for tasks)")
    ap.add_argument("--priority", choices=PRIORITIES, default="p2")
    ap.add_argument("--phase", type=int)
    ap.add_argument("--use-case")
    ap.add_argument("--issue", type=int, action="append", default=[], help="GitHub issue number (repeatable)")
    ap.add_argument("--depends-on", action="append", default=[], help="task slug (repeatable)")
    ap.add_argument("--decision", action="append", default=[], help="decision slug (tasks; repeatable)")
    ap.add_argument("--task", action="append", default=[], help="task slug (decisions; repeatable)")
    args = ap.parse_args()

    slug = args.slug or slugify(args.title)
    if not SLUG_RE.match(slug):
        sys.exit(f"invalid slug {slug!r}: use lower-case words joined by hyphens")
    today = dt.date.today().isoformat()
    title = args.title.replace('"', "'")

    if args.kind == "task":
        if not args.initiative:
            sys.exit("tasks need --initiative (see factory/README.md for the current initiatives)")
        path = TASKS_DIR / f"{slug}.md"
        lines = ["---", f'title: "{title}"', "status: todo", f"priority: {args.priority}",
                 f"initiative: {args.initiative}"]
        if args.use_case:
            lines.append(f'use_case: "{args.use_case}"')
        if args.phase is not None:
            lines.append(f"phase: {args.phase}")
        if args.depends_on:
            lines.append(f"depends_on: {yaml_list(args.depends_on)}")
        if args.decision:
            lines.append(f"decisions: {yaml_list(args.decision)}")
        if args.issue:
            lines.append(f"github_issue: {yaml_list([str(n) for n in args.issue])}")
        lines += [f"created: {today}", "---", "",
                  "## Context", "", "TODO: why this matters and what we know.", "",
                  "## Acceptance criteria", "", "- [ ] TODO", "",
                  "## Notes", "", "- " + today + ": created.", ""]
    else:
        path = DECISIONS_DIR / f"{slug}.md"
        lines = ["---", f'title: "{title}"', "status: open"]
        if args.initiative:
            lines.append(f"initiative: {args.initiative}")
        if args.task:
            lines.append(f"tasks: {yaml_list(args.task)}")
        if args.issue:
            lines.append(f"github_issue: {yaml_list([str(n) for n in args.issue])}")
        lines += [f"created: {today}", "---", "",
                  "## Context", "", "TODO: what needs deciding and why now.", "",
                  "## Options", "", "1. **TODO** — pros / cons.", "",
                  "## Recommendation", "", "TODO", "",
                  "## Decision", "", "(open)", ""]

    if path.exists():
        sys.exit(f"{path} already exists")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text("\n".join(lines), encoding="utf-8", newline="\n")
    print(path.relative_to(TASKS_DIR.parent.parent).as_posix())


if __name__ == "__main__":
    main()
