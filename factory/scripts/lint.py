#!/usr/bin/env python3
"""Lint the factory's task and decision files.

    python factory/scripts/lint.py            # errors fail (exit 1), warnings don't
    python factory/scripts/lint.py --strict   # warnings fail too

Checks: file names are slugs; front matter parses; required keys present; no unknown keys;
values have the right type / allowed value; dates are YYYY-MM-DD; references to other tasks
and decisions resolve; no dependency cycles; required body sections exist; and a few
status-consistency rules (an in-review task names its PR, a decided decision says what was
decided, a done task has no open dependencies, ...).
"""

from __future__ import annotations

import argparse
import re
import sys

from factory_lib import (
    DATE_RE, DECISION_FIELDS, DECISION_REQUIRED, DECISION_SECTIONS, ENUMS, SLUG_RE,
    TASK_FIELDS, TASK_OPEN_STATUSES, TASK_REQUIRED, TASK_SECTIONS, Record, load_all,
    use_utf8_stdout,
)


class Report:
    def __init__(self):
        self.errors: list[str] = []
        self.warnings: list[str] = []

    def error(self, rec: Record, msg: str):
        self.errors.append(f"{rec.rel()}: error: {msg}")

    def warn(self, rec: Record, msg: str):
        self.warnings.append(f"{rec.rel()}: warning: {msg}")


def check_value(rep: Report, rec: Record, key: str, kind: str, value, slugs: dict):
    if value is None:
        return
    if kind == "str":
        if not isinstance(value, str) or not value.strip():
            rep.error(rec, f"'{key}' must be a non-empty string")
    elif kind == "slug":
        if not isinstance(value, str) or not SLUG_RE.match(value):
            rep.error(rec, f"'{key}' must be a lower-case-hyphenated slug, got {value!r}")
    elif kind == "int":
        if not isinstance(value, int) or isinstance(value, bool):
            rep.error(rec, f"'{key}' must be a whole number, got {value!r}")
    elif kind == "date":
        if not isinstance(value, str) or not DATE_RE.match(value):
            rep.error(rec, f"'{key}' must be a date YYYY-MM-DD, got {value!r}")
    elif kind == "list":
        if not isinstance(value, list):
            rep.error(rec, f"'{key}' must be a list ([a, b] or '- a' lines)")
    elif kind.startswith("enum:"):
        allowed = ENUMS[kind[5:]]
        if value not in allowed:
            rep.error(rec, f"'{key}' must be one of {', '.join(allowed)}; got {value!r}")
    elif kind == "issue-list":
        items = value if isinstance(value, list) else [value]
        for item in items:
            ok = isinstance(item, int) or (
                isinstance(item, str)
                and (item.lstrip("#").isdigit() or "/issues/" in item)
            )
            if not ok:
                rep.error(rec, f"'{key}' entries must be an issue number, '#N' or an issue URL; got {item!r}")
    elif kind.startswith("slug-list:"):
        target = kind.split(":", 1)[1]
        if not isinstance(value, list):
            rep.error(rec, f"'{key}' must be a list of {target} slugs")
            return
        for item in value:
            if not isinstance(item, str) or item not in slugs[target]:
                rep.error(rec, f"'{key}' refers to unknown {target[:-1]} {item!r} (no factory/{target}/{item}.md)")
            elif target == "tasks" and rec.kind == "task" and item == rec.slug:
                rep.error(rec, f"'{key}' refers to itself")


def check_record(rep: Report, rec: Record, fields: dict, required: list, slugs: dict):
    if not SLUG_RE.match(rec.slug):
        rep.error(rec, "file name must be a lower-case-hyphenated slug, e.g. fix-next-24-hours.md")
    if rec.parse_error:
        rep.error(rec, f"front matter: {rec.parse_error}")
        return False
    for key in required:
        if rec.meta.get(key) is None:
            rep.error(rec, f"missing required key '{key}'")
    for key, value in rec.meta.items():
        if key not in fields:
            rep.error(rec, f"unknown key '{key}' (allowed: {', '.join(fields)})")
            continue
        check_value(rep, rec, key, fields[key], value, slugs)
    if not rec.body.strip():
        rep.error(rec, "body is empty")
    elif re.search(r"\bTODO\b", rec.body):
        rep.warn(rec, "still contains template 'TODO' placeholders")
    return True


def has_section(rec: Record, heading: str) -> bool:
    lines = rec.body.splitlines()
    for i, line in enumerate(lines):
        if line.strip().lower() == heading.lower():
            # The section needs some content before the next heading of the same or higher level.
            for nxt in lines[i + 1:]:
                if nxt.startswith("## ") or nxt.startswith("# "):
                    return False
                if nxt.strip():
                    return True
            return False
    return False


def find_cycles(tasks: dict[str, Record]) -> list[list[str]]:
    cycles, state = [], {}

    def visit(slug, stack):
        state[slug] = "active"
        stack.append(slug)
        for dep in tasks[slug].list("depends_on"):
            if dep not in tasks or dep == slug:  # unknown / self-references are reported elsewhere
                continue
            if state.get(dep) == "active":
                cycles.append(stack[stack.index(dep):] + [dep])
            elif dep not in state:
                visit(dep, stack)
        stack.pop()
        state[slug] = "done"

    for slug in tasks:
        if slug not in state:
            visit(slug, [])
    return cycles


def lint() -> Report:
    rep = Report()
    tasks, decisions = load_all()
    slugs = {"tasks": {t.slug for t in tasks}, "decisions": {d.slug for d in decisions}}
    task_by = {t.slug: t for t in tasks}
    decision_by = {d.slug: d for d in decisions}

    for slug in slugs["tasks"] & slugs["decisions"]:
        rep.warnings.append(f"factory: warning: '{slug}' is both a task and a decision slug; consider renaming one")

    for t in tasks:
        if not check_record(rep, t, TASK_FIELDS, TASK_REQUIRED, slugs):
            continue
        for section in TASK_SECTIONS:
            if not has_section(t, section):
                rep.error(t, f"missing or empty section '{section}'")
        status = t.status
        if status == "in-review" and t.meta.get("pr") is None:
            rep.error(t, "status 'in-review' needs a 'pr' number")
        if status in ("in-progress", "in-review") and t.meta.get("branch") is None:
            rep.warn(t, f"status '{status}' should name its 'branch'")
        if status == "blocked" and "## Blocked" not in t.body and not t.list("depends_on") and not t.list("decisions"):
            rep.warn(t, "status 'blocked' but nothing says why (add depends_on, decisions or a '## Blocked' section)")
        if status == "done":
            for dep in t.list("depends_on"):
                d = task_by.get(dep)
                if d and d.status in TASK_OPEN_STATUSES:
                    rep.warn(t, f"is done but depends on '{dep}', which is still {d.status}")
        if status in ("in-progress", "in-review", "done"):
            for slug in t.list("decisions"):
                d = decision_by.get(slug)
                if d and d.status == "open":
                    rep.warn(t, f"is {status} but decision '{slug}' is still open")
        if t.meta.get("updated") and t.meta.get("created") and str(t.meta["updated"]) < str(t.meta["created"]):
            rep.error(t, "'updated' is earlier than 'created'")

    for d in decisions:
        if not check_record(rep, d, DECISION_FIELDS, DECISION_REQUIRED, slugs):
            continue
        for section in DECISION_SECTIONS.get(d.status, []):
            if not has_section(d, section):
                rep.error(d, f"status '{d.status}' needs a non-empty '{section}' section")
        if d.status in ("decided", "implemented") and d.meta.get("decided") is None:
            rep.warn(d, f"status '{d.status}' should record the 'decided' date")
        if d.status == "superseded" and not d.list("superseded_by"):
            rep.error(d, "status 'superseded' needs 'superseded_by'")
        if d.status == "implemented":
            for slug in d.list("tasks"):
                t = task_by.get(slug)
                if t and t.status in TASK_OPEN_STATUSES:
                    rep.warn(d, f"is implemented but task '{slug}' is still {t.status}")
        # Decisions and tasks should point at each other.
        for slug in d.list("tasks"):
            t = task_by.get(slug)
            if t and not t.parse_error and d.slug not in t.list("decisions"):
                rep.warn(d, f"lists task '{slug}', but that task doesn't list this decision in 'decisions'")

    for cycle in find_cycles(task_by):
        rep.errors.append(f"factory: error: dependency cycle: {' -> '.join(cycle)}")

    return rep


def main():
    use_utf8_stdout()
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--strict", action="store_true", help="treat warnings as errors")
    args = ap.parse_args()

    rep = lint()
    for line in rep.errors + rep.warnings:
        print(line)
    tasks, decisions = load_all()
    failed = bool(rep.errors) or (args.strict and bool(rep.warnings))
    print(
        f"\nfactory lint: {len(tasks)} tasks, {len(decisions)} decisions — "
        f"{len(rep.errors)} error(s), {len(rep.warnings)} warning(s)"
        + (" — FAILED" if failed else " — ok")
    )
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
