#!/usr/bin/env python3
"""Fail if any destructive delete appears in the build/ scripts (D-840).

The no-delete rule (D-755/D-830/D-840) requires every build and release script to
move files and folders into a timestamped ``_to_delete`` folder and print the path,
never to delete them. This check scans ``build/`` and fails on any ``Remove-Item``,
``rmdir``/``del``/``erase``, ``rm -``, or .NET ``Delete`` call, so a reintroduced
delete is caught in CI rather than on Arun's machine after a tag.

It is comment-aware: PowerShell line comments (everything from the first ``#``) are
ignored, so the explanatory "never Remove-Item" comments in the scripts do not trip
it. Run with ``-I`` from the repo root: ``python3 -I tools/check_no_delete.py``.
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILD = os.path.join(ROOT, "build")

PATTERNS = [
    re.compile(r"Remove-Item", re.IGNORECASE),
    re.compile(r"\brmdir\b", re.IGNORECASE),
    re.compile(r"\bdel\b", re.IGNORECASE),
    re.compile(r"\berase\b", re.IGNORECASE),
    re.compile(r"\[System\.IO\.(?:File|Directory)\]::Delete", re.IGNORECASE),
    re.compile(r"\.Delete\s*\("),
    re.compile(r"\brm\s+-"),
]


def strip_comment(line):
    # PowerShell line comments start at the first '#'. These scripts have no '#'
    # inside string literals, so this is a safe way to ignore comment text.
    index = line.find("#")
    return line if index < 0 else line[:index]


def main():
    hits = []
    if os.path.isdir(BUILD):
        for dirpath, _, filenames in os.walk(BUILD):
            for name in filenames:
                if not name.endswith((".ps1", ".sh", ".py", ".cmd", ".bat")):
                    continue
                path = os.path.join(dirpath, name)
                with open(path, encoding="utf-8") as handle:
                    for number, raw in enumerate(handle, 1):
                        code = strip_comment(raw)
                        if any(pattern.search(code) for pattern in PATTERNS):
                            hits.append((os.path.relpath(path, ROOT), number, raw.strip()))

    if hits:
        print("No-delete check FAILED - destructive delete(s) under build/:")
        for rel, number, text in hits:
            print(f"  {rel}:{number}: {text}")
        print(
            "\nThe no-delete rule (D-755/D-830/D-840) requires moving items into a "
            "_to_delete folder and printing the path, not deleting them."
        )
        return 1

    print("No-delete check PASSED - no destructive deletes under build/.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
