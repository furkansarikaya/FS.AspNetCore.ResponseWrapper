#!/usr/bin/env python3
"""Summarise a Cobertura report for FS.AspNetCore.ResponseWrapper and enforce coverage gates.

Usage:
  coverage_report.py <coverage.cobertura.xml>... [--files]
      [--min-line 90] [--min-branch 85]
      [--diff-base origin/main --min-diff-line 90]
      [--summary $GITHUB_STEP_SUMMARY]

Gates:
  --min-line / --min-branch   whole-repo floor over the packages listed in SOURCE_ROOTS.
  --diff-base / --min-diff-line
      "patch coverage": share of coverable lines changed since the merge base with --diff-base that are covered.
      Only lines the coverage tool considers executable count; comments, blank lines and deleted lines do not.
"""
import argparse
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict

# Gated packages. Keep in step with tests/coverage.runsettings: a package joins when its test project lands.
# The trailing slash keeps "FS.AspNetCore.ResponseWrapper/" from matching the add-on packages.
SOURCE_ROOTS = [
    "src/FS.AspNetCore.ResponseWrapper/",
    "src/FS.AspNetCore.ResponseWrapper.FluentValidation/",
    "src/FS.AspNetCore.ResponseWrapper.Transformation/",
    "src/FS.AspNetCore.ResponseWrapper.Caching/",
    "src/FS.AspNetCore.ResponseWrapper.Extensions/",
    "src/FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle/",
    "src/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag/",
    "src/FS.AspNetCore.ResponseWrapper.OpenApi/",
    "src/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar/",
]


def relative_source_path(name: str) -> str | None:
    """Maps a (possibly absolute) report filename to a repo-relative path under a gated root, else None."""
    if "/obj/" in name:
        return None
    for root in SOURCE_ROOTS:
        if name.startswith(root):
            return name
        marker = name.rfind("/" + root)
        if marker >= 0:
            return name[marker + 1:]
    return None


def load_reports(paths: list[str]) -> dict[str, dict[int, list[int]]]:
    """Merges one report per test project: repo-relative file -> line -> [hits, covered branches, total branches]."""
    files: dict[str, dict[int, list[int]]] = defaultdict(dict)
    for path in paths:
        add_report(ET.parse(path).getroot(), files)
    return files


def add_report(root: ET.Element, files: dict[str, dict[int, list[int]]]) -> None:
    for cls in root.iter("class"):
        name = cls.get("filename", "").replace("\\", "/")
        rel = relative_source_path(name)
        if rel is None:
            continue
        for line in cls.iter("line"):
            number = int(line.get("number"))
            hits = int(line.get("hits"))
            covered = total = 0
            if line.get("branch") == "True":
                cond = line.get("condition-coverage", "")  # e.g. "50% (1/2)"
                if "(" in cond:
                    covered, total = map(int, cond.split("(")[1].rstrip(")").split("/"))
            # A source line can appear in several classes (async state machines) and in several reports (one per
            # test project, since each exercises the same assemblies): keep the best result.
            entry = files[rel].setdefault(number, [0, 0, 0])
            entry[0] = max(entry[0], hits)
            entry[1] = max(entry[1], covered)
            entry[2] = max(entry[2], total)


def changed_lines(base: str) -> dict[str, set[int]]:
    """Lines added or modified since the merge base with `base`, for C# files under the gated source roots."""
    diff = subprocess.run(
        ["git", "diff", "--unified=0", "--no-color", f"{base}...HEAD", "--", *[f"{root}*.cs" for root in SOURCE_ROOTS]],
        check=True, capture_output=True, text=True).stdout
    result: dict[str, set[int]] = defaultdict(set)
    current = None
    for line in diff.splitlines():
        if line.startswith("+++ "):
            path = line[4:]
            current = path[2:] if path.startswith("b/") else None
        elif line.startswith("@@") and current:
            match = re.search(r"\+(\d+)(?:,(\d+))?", line)
            start, count = int(match.group(1)), int(match.group(2) or 1)
            result[current].update(range(start, start + count))
    return result


def pct(covered: int, total: int) -> float:
    return 100 * covered / total if total else 100.0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("reports", nargs="+", help="Cobertura files, one per test project")
    parser.add_argument("--files", action="store_true", help="print per-file coverage, worst first")
    parser.add_argument("--min-line", type=float, default=0)
    parser.add_argument("--min-branch", type=float, default=0)
    parser.add_argument("--diff-base", help="git ref to compute patch coverage against (e.g. origin/main)")
    parser.add_argument("--min-diff-line", type=float, default=0)
    parser.add_argument("--summary", help="append a Markdown summary to this file (e.g. $GITHUB_STEP_SUMMARY)")
    args = parser.parse_args()

    files = load_reports(args.reports)

    rows = []
    for name, lines in files.items():
        rows.append((name,
                     sum(1 for e in lines.values() if e[0] > 0), len(lines),
                     sum(e[1] for e in lines.values()), sum(e[2] for e in lines.values())))
    lc, lt = sum(r[1] for r in rows), sum(r[2] for r in rows)
    bc, bt = sum(r[3] for r in rows), sum(r[4] for r in rows)
    line_pct, branch_pct = pct(lc, lt), pct(bc, bt)

    if args.files:
        for name, flc, flt, fbc, fbt in sorted(rows, key=lambda r: pct(r[1], r[2])):
            print(f"{pct(flc, flt):6.1f}% line ({flc}/{flt})  {pct(fbc, fbt):6.1f}% branch ({fbc}/{fbt})  "
                  f"{name[len('src/'):]}")
    print(f"TOTAL line {line_pct:.2f}% ({lc}/{lt})  branch {branch_pct:.2f}% ({bc}/{bt})")

    failures = []
    if line_pct < args.min_line:
        failures.append(f"line coverage {line_pct:.2f}% < {args.min_line}%")
    if branch_pct < args.min_branch:
        failures.append(f"branch coverage {branch_pct:.2f}% < {args.min_branch}%")

    diff_text = None
    uncovered_changes: list[str] = []
    if args.diff_base:
        changed = changed_lines(args.diff_base)
        dc = dt = 0
        for name, numbers in changed.items():
            coverable = files.get(name, {})
            for number in sorted(numbers):
                if number in coverable:
                    dt += 1
                    if coverable[number][0] > 0:
                        dc += 1
                    else:
                        uncovered_changes.append(f"{name}:{number}")
        diff_pct = pct(dc, dt)
        diff_text = f"{diff_pct:.2f}% ({dc}/{dt} changed coverable lines)" if dt else "n/a (no changed coverable lines)"
        print(f"PATCH line {diff_text} vs {args.diff_base}")
        for location in uncovered_changes[:50]:
            print(f"  uncovered: {location}")
        if dt and diff_pct < args.min_diff_line:
            failures.append(f"patch coverage {diff_pct:.2f}% < {args.min_diff_line}%")

    if args.summary:
        with open(args.summary, "a", encoding="utf-8") as out:
            out.write("### Coverage\n\n| Metric | Value | Gate |\n|---|---|---|\n")
            out.write(f"| Line | {line_pct:.2f}% ({lc}/{lt}) | ≥ {args.min_line:g}% |\n")
            out.write(f"| Branch | {branch_pct:.2f}% ({bc}/{bt}) | ≥ {args.min_branch:g}% |\n")
            if diff_text is not None:
                out.write(f"| Patch (changed lines) | {diff_text} | ≥ {args.min_diff_line:g}% |\n")
            if uncovered_changes:
                out.write("\n<details><summary>Uncovered changed lines</summary>\n\n")
                out.write("\n".join(f"- `{loc}`" for loc in uncovered_changes[:200]) + "\n\n</details>\n")
            out.write("\n" + ("**Failed:** " + "; ".join(failures) if failures else "All coverage gates passed.") + "\n")

    for failure in failures:
        print(f"Coverage gate failed: {failure}", file=sys.stderr)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
