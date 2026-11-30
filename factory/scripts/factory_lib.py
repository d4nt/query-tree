"""Shared helpers for the factory scripts: loading task / decision files and their front matter.

The front matter is a small YAML subset, parsed here so the scripts need nothing beyond the
Python standard library:

    ---
    title: Fix the Next24Hours filter
    status: todo
    priority: p1
    depends_on: [engine-test-coverage, other-task]   # inline list
    tags:                                            # or block list
      - engine
    github_issue: 12
    ---

Scalars are strings, integers, `true`/`false` or `null`/empty. Quotes ('...' or "...") are
stripped. Comments start with ` #`. Nested mappings are not supported (and not needed).
"""

from __future__ import annotations

import re
import sys
from dataclasses import dataclass, field
from pathlib import Path

FACTORY = Path(__file__).resolve().parent.parent
TASKS_DIR = FACTORY / "tasks"
DECISIONS_DIR = FACTORY / "decisions"

SLUG_RE = re.compile(r"^[a-z0-9]+(?:-[a-z0-9]+)*$")
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")

# --- Schema --------------------------------------------------------------------------------

TASK_STATUSES = ["todo", "in-progress", "in-review", "blocked", "done", "wontfix"]
TASK_OPEN_STATUSES = ["todo", "in-progress", "in-review", "blocked"]
PRIORITIES = ["p1", "p2", "p3"]

DECISION_STATUSES = ["open", "decided", "implemented", "superseded"]

# key -> kind. Kinds: str, int, date, list, enum:<name>, slug-list:<tasks|decisions>, issue
TASK_FIELDS = {
    "title": "str",
    "status": "enum:task-status",
    "priority": "enum:priority",
    "initiative": "slug",
    "use_case": "str",
    "phase": "int",
    "tags": "list",
    "depends_on": "slug-list:tasks",
    "decisions": "slug-list:decisions",
    "github_issue": "issue-list",
    "pr": "int",
    "branch": "str",
    "created": "date",
    "updated": "date",
}
TASK_REQUIRED = ["title", "status", "priority", "initiative", "created"]
TASK_SECTIONS = ["## Context", "## Acceptance criteria"]

DECISION_FIELDS = {
    "title": "str",
    "status": "enum:decision-status",
    "initiative": "slug",
    "tags": "list",
    "tasks": "slug-list:tasks",
    "github_issue": "issue-list",
    "supersedes": "slug-list:decisions",
    "superseded_by": "slug-list:decisions",
    "created": "date",
    "decided": "date",
    "updated": "date",
}
DECISION_REQUIRED = ["title", "status", "created"]
DECISION_SECTIONS = {
    "open": ["## Context", "## Options"],
    "decided": ["## Context", "## Decision"],
    "implemented": ["## Context", "## Decision"],
    "superseded": ["## Context"],
}

ENUMS = {
    "task-status": TASK_STATUSES,
    "decision-status": DECISION_STATUSES,
    "priority": PRIORITIES,
}


# --- Parsing -------------------------------------------------------------------------------

class FrontMatterError(Exception):
    def __init__(self, line: int, message: str):
        super().__init__(f"line {line}: {message}")
        self.line = line
        self.message = message


def _strip_comment(s: str) -> str:
    # A '#' starts a comment only at the start or after whitespace, and not inside quotes.
    quote = None
    for i, ch in enumerate(s):
        if quote:
            if ch == quote:
                quote = None
        elif ch in "'\"":
            quote = ch
        elif ch == "#" and (i == 0 or s[i - 1].isspace()):
            return s[:i].rstrip()
    return s.rstrip()


def _scalar(raw: str):
    s = raw.strip()
    if len(s) >= 2 and s[0] == s[-1] and s[0] in "'\"":
        return s[1:-1]
    if s == "" or s in ("null", "~"):
        return None
    if s == "true":
        return True
    if s == "false":
        return False
    if re.fullmatch(r"-?\d+", s):
        return int(s)
    return s


def _inline_list(raw: str, line: int):
    inner = raw.strip()[1:-1].strip()
    if not inner:
        return []
    return [_scalar(part) for part in inner.split(",")]


def parse_front_matter(text: str):
    """Returns (meta: dict, body: str, body_start_line: int). Raises FrontMatterError."""
    lines = text.splitlines()
    if not lines or lines[0].strip() != "---":
        raise FrontMatterError(1, "file must start with a '---' front matter fence")
    end = None
    for i in range(1, len(lines)):
        if lines[i].strip() == "---":
            end = i
            break
    if end is None:
        raise FrontMatterError(1, "front matter is not closed with '---'")

    meta: dict = {}
    current_list_key = None
    for idx in range(1, end):
        lineno = idx + 1
        raw = _strip_comment(lines[idx])
        if not raw.strip():
            continue
        item = re.match(r"^\s+-\s*(.*)$", raw) or re.match(r"^-\s+(.*)$", raw)
        if item:
            if current_list_key is None:
                raise FrontMatterError(lineno, "list item without a key above it")
            meta[current_list_key].append(_scalar(item.group(1)))
            continue
        if raw[0].isspace():
            raise FrontMatterError(lineno, "unexpected indentation (nested values are not supported)")
        m = re.match(r"^([A-Za-z_][A-Za-z0-9_]*)\s*:(.*)$", raw)
        if not m:
            raise FrontMatterError(lineno, f"expected 'key: value', got {raw.strip()!r}")
        key, value = m.group(1), m.group(2).strip()
        if key in meta:
            raise FrontMatterError(lineno, f"duplicate key '{key}'")
        if value == "":
            meta[key] = []  # either a block list follows, or an empty value
            current_list_key = key
        elif value.startswith("[") and value.endswith("]"):
            meta[key] = _inline_list(value, lineno)
            current_list_key = None
        else:
            meta[key] = _scalar(value)
            current_list_key = None
    # An empty key with no list items is "no value".
    for k, v in list(meta.items()):
        if v == []:
            meta[k] = None
    body = "\n".join(lines[end + 1:])
    return meta, body, end + 2


# --- Records -------------------------------------------------------------------------------

@dataclass
class Record:
    kind: str  # "task" | "decision"
    path: Path
    slug: str
    meta: dict = field(default_factory=dict)
    body: str = ""
    parse_error: str | None = None

    def get(self, key, default=None):
        v = self.meta.get(key)
        return default if v is None else v

    def list(self, key) -> list:
        v = self.meta.get(key)
        if v is None:
            return []
        return v if isinstance(v, list) else [v]

    @property
    def title(self) -> str:
        return str(self.get("title", self.slug))

    @property
    def status(self) -> str:
        return str(self.get("status", "?"))

    def rel(self) -> str:
        try:
            return self.path.relative_to(FACTORY.parent).as_posix()
        except ValueError:
            return self.path.as_posix()


def load_dir(directory: Path, kind: str) -> list[Record]:
    records = []
    if not directory.is_dir():
        return records
    for path in sorted(directory.glob("*.md")):
        if path.name.lower() == "readme.md":
            continue
        rec = Record(kind=kind, path=path, slug=path.stem)
        try:
            rec.meta, rec.body, _ = parse_front_matter(path.read_text(encoding="utf-8"))
        except FrontMatterError as e:
            rec.parse_error = str(e)
        except UnicodeDecodeError as e:
            rec.parse_error = f"not valid UTF-8 ({e})"
        records.append(rec)
    return records


def load_all():
    return load_dir(TASKS_DIR, "task"), load_dir(DECISIONS_DIR, "decision")


def issue_numbers(rec: Record) -> list[int]:
    """github_issue may be a number, '#12', a URL ending in /issues/12, or a list of those."""
    out = []
    for v in rec.list("github_issue"):
        if isinstance(v, int):
            out.append(v)
            continue
        m = re.search(r"(?:^#?|/issues/)(\d+)$", str(v).strip())
        if m:
            out.append(int(m.group(1)))
    return out


def use_utf8_stdout():
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
