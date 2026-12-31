"""Merge Cobertura XML coverage reports and enforce pull-request diff coverage gates."""

from __future__ import annotations

import argparse
from dataclasses import dataclass, field
from pathlib import Path
import posixpath
import re
import subprocess
import sys
from urllib.parse import unquote, urlsplit
import xml.etree.ElementTree as ET

_CONDITION_COVERAGE_RE = re.compile(r"\((\d+)/(\d+)\)")
_HUNK_HEADER_RE = re.compile(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")
_MAX_UNCOVERED_LIST = 25


@dataclass(frozen=True)
class AssemblyCoverage:
    """Aggregated line and branch coverage counts for a single assembly."""

    name: str
    lines_covered: int
    lines_total: int
    branches_covered: int
    branches_total: int


@dataclass
class CoverageData:
    """Merged Cobertura coverage data keyed by assembly and by normalized file/line."""

    by_assembly: dict[str, dict[tuple[str, int], tuple[int, int, int]]] = field(default_factory=dict)
    by_file_line: dict[tuple[str, int], int] = field(default_factory=dict)
    files_processed: int = 0


@dataclass(frozen=True)
class DiffCoverageResult:
    """Pull-request diff line coverage calculation and threshold outcome."""

    covered: int
    total: int
    min_percent: float
    passed: bool
    uncovered_lines: tuple[tuple[str, int], ...] = ()

    @property
    def percent(self) -> float | None:
        """Return covered percentage, or ``None`` when no coverable lines changed."""
        if self.total == 0:
            return None
        return (100.0 * self.covered) / self.total


def _has_drive_prefix(path: str) -> bool:
    """Return True when a POSIX-normalized path starts with a Windows drive prefix."""
    return len(path) >= 2 and path[0].isalpha() and path[1] == ":"


def _clean_posix(path: str) -> str:
    """Normalize path separators and dot segments using POSIX rules."""
    converted = path.replace("\\", "/").strip()
    if not converted:
        return ""
    if _has_drive_prefix(converted):
        drive = converted[:2]
        rest = converted[2:]
        if not rest or rest == "/":
            return f"{drive}/"
        normalized_rest = posixpath.normpath(rest)
        if not normalized_rest.startswith("/"):
            normalized_rest = f"/{normalized_rest}"
        return f"{drive}{normalized_rest}"
    normalized = posixpath.normpath(converted)
    if normalized == ".":
        return ""
    if normalized.startswith("./"):
        return normalized[2:]
    return normalized


def _is_abs_path(path: str) -> bool:
    """Return True when a POSIX-normalized path is absolute on POSIX or Windows."""
    return path.startswith("/") or _has_drive_prefix(path)


def _strip_prefix(path: str, prefix: str) -> str | None:
    """Strip a directory prefix from a path when matched, preserving suffix casing."""
    norm_path = _clean_posix(path)
    norm_prefix = _clean_posix(prefix)
    if not norm_path or not norm_prefix:
        return None
    prefix_with_slash = norm_prefix if norm_prefix.endswith("/") else f"{norm_prefix}/"
    case_insensitive = _has_drive_prefix(norm_path) or _has_drive_prefix(norm_prefix)
    compare_path = norm_path.casefold() if case_insensitive else norm_path
    compare_prefix = prefix_with_slash.casefold() if case_insensitive else prefix_with_slash
    if compare_path.startswith(compare_prefix):
        return norm_path[len(prefix_with_slash) :].lstrip("/")
    return None


def _join_source_and_filename(source: str, filename: str) -> str:
    """Join a Cobertura source directory and a relative filename using POSIX rules."""
    norm_source = _clean_posix(source)
    norm_file = _clean_posix(filename)
    if not norm_source:
        return norm_file
    if not norm_file:
        return norm_source
    separator = "" if norm_source.endswith("/") else "/"
    return _clean_posix(f"{norm_source}{separator}{norm_file}")


def _normalize_repo_path(filename: str, sources: list[str], repo_root: str | None = None) -> str:
    """Convert a Cobertura filename or SourceLink URL into a repo-relative POSIX path."""
    raw = filename.strip()
    if not raw:
        return ""
    parsed = urlsplit(raw)
    if parsed.scheme.casefold() in ("http", "https") and parsed.netloc.casefold() == "raw.githubusercontent.com":
        parts = [unquote(part) for part in parsed.path.split("/") if part]
        if len(parts) > 3:
            return _clean_posix("/".join(parts[3:]))
    norm_file = _clean_posix(raw)
    if not norm_file:
        return ""
    if repo_root:
        if _is_abs_path(norm_file):
            stripped = _strip_prefix(norm_file, repo_root)
            if stripped is not None:
                return stripped
        else:
            for source in sources:
                candidate = _join_source_and_filename(source, norm_file)
                stripped = _strip_prefix(candidate, repo_root)
                if stripped is not None:
                    return stripped
    if _is_abs_path(norm_file):
        for source in sources:
            stripped = _strip_prefix(norm_file, source)
            if stripped is not None:
                return stripped
    return norm_file


def _is_excluded_assembly(assembly_name: str) -> bool:
    """Return True when an assembly matches excluded test-assembly conventions."""
    return assembly_name.casefold().endswith(".tests")


def _is_excluded_file(repo_path: str) -> bool:
    """Return True when a source path matches generated or migration exclusions."""
    norm = _clean_posix(repo_path).casefold()
    if not norm:
        return True
    if norm.endswith(".razor.g.cs") or norm.endswith(".g.cs"):
        return True
    if "/obj/" in f"/{norm}":
        return True
    return norm.endswith(".cs") and "/migrations/" in f"/{norm}"


def _parse_branch_counts(line_elem: ET.Element) -> tuple[int, int]:
    """Extract (covered_branches, total_branches) from a Cobertura line element."""
    if line_elem.attrib.get("branch", "").casefold() != "true":
        return (0, 0)
    condition_coverage = line_elem.attrib.get("condition-coverage", "")
    match = _CONDITION_COVERAGE_RE.search(condition_coverage)
    if match:
        covered = int(match.group(1))
        total = int(match.group(2))
        return (min(covered, total), total)
    conditions = line_elem.findall("./conditions/condition")
    if not conditions:
        return (0, 0)
    covered = 0
    for condition in conditions:
        raw = condition.attrib.get("coverage", "").strip().rstrip("%")
        try:
            if float(raw) > 0.0:
                covered += 1
        except ValueError:
            continue
    return (covered, len(conditions))


def parse_cobertura_files(paths: list[Path], repo_root: str | None = None) -> CoverageData:
    """Parse and merge Cobertura XML files, taking maximum hits per normalized file and line."""
    data = CoverageData()
    for path in paths:
        tree = ET.parse(path)
        root = tree.getroot()
        sources = [
            elem.text.strip()
            for elem in root.findall("./sources/source")
            if elem.text is not None and elem.text.strip()
        ]
        for package_elem in root.findall("./packages/package"):
            assembly_name = package_elem.attrib.get("name", "").strip()
            if not assembly_name or _is_excluded_assembly(assembly_name):
                continue
            assembly_lines = data.by_assembly.setdefault(assembly_name, {})
            for class_elem in package_elem.findall("./classes/class"):
                raw_filename = class_elem.attrib.get("filename", "")
                rel_path = _normalize_repo_path(raw_filename, sources, repo_root)
                if _is_excluded_file(rel_path):
                    continue
                for line_elem in class_elem.findall("./lines/line"):
                    line_no = int(line_elem.attrib["number"])
                    hits = int(line_elem.attrib["hits"])
                    branch_cov, branch_tot = _parse_branch_counts(line_elem)

                    key = (rel_path, line_no)
                    prev_hits, prev_branch_cov, prev_branch_tot = assembly_lines.get(key, (0, 0, 0))
                    merged_branch_tot = max(prev_branch_tot, branch_tot)
                    merged_branch_cov = min(max(prev_branch_cov, branch_cov), merged_branch_tot)
                    assembly_lines[key] = (max(prev_hits, hits), merged_branch_cov, merged_branch_tot)

                    data.by_file_line[key] = max(data.by_file_line.get(key, 0), hits)
        data.files_processed += 1
    return data


def discover_cobertura_files(cobertura_dir: Path) -> list[Path]:
    """Return sorted Cobertura XML paths discovered recursively under cobertura_dir."""
    if not cobertura_dir.is_dir():
        return []
    return sorted(path for path in cobertura_dir.rglob("*.cobertura.xml") if path.is_file())


def summarize_assemblies(data: CoverageData) -> list[AssemblyCoverage]:
    """Build sorted per-assembly line and branch coverage summaries."""
    summaries: list[AssemblyCoverage] = []
    for assembly_name in sorted(data.by_assembly):
        line_map = data.by_assembly[assembly_name]
        lines_total = len(line_map)
        lines_covered = sum(1 for hits, _, _ in line_map.values() if hits > 0)
        branches_total = sum(branch_tot for _, _, branch_tot in line_map.values())
        branches_covered = sum(branch_cov for _, branch_cov, _ in line_map.values())
        summaries.append(
            AssemblyCoverage(
                name=assembly_name,
                lines_covered=lines_covered,
                lines_total=lines_total,
                branches_covered=branches_covered,
                branches_total=branches_total,
            )
        )
    return summaries


def _parse_diff_target_path(raw_header: str) -> str | None:
    """Parse the destination path from a unified diff ``+++`` header line."""
    target = raw_header[4:].strip()
    if not target or target == "/dev/null":
        return None
    if target.startswith('"') and target.endswith('"') and len(target) >= 2:
        target = target[1:-1]
    if target.startswith("b/"):
        target = target[2:]
    return _clean_posix(target)


def parse_unified_diff_added_lines(diff_text: str) -> dict[str, set[int]]:
    """Parse added and modified destination line numbers per file from unified diff text."""
    added: dict[str, set[int]] = {}
    current_file: str | None = None
    in_hunk = False
    old_remaining = 0
    new_remaining = 0
    new_line = 0

    for line in diff_text.splitlines():
        if in_hunk:
            if line.startswith("+") and new_remaining > 0:
                if current_file is not None:
                    added.setdefault(current_file, set()).add(new_line)
                new_line += 1
                new_remaining -= 1
                if old_remaining == 0 and new_remaining == 0:
                    in_hunk = False
                continue
            if line.startswith("-") and old_remaining > 0:
                old_remaining -= 1
                if old_remaining == 0 and new_remaining == 0:
                    in_hunk = False
                continue
            if line.startswith(" ") and old_remaining > 0 and new_remaining > 0:
                new_line += 1
                old_remaining -= 1
                new_remaining -= 1
                if old_remaining == 0 and new_remaining == 0:
                    in_hunk = False
                continue
            if line.startswith("\\"):
                continue
            in_hunk = False

        if line.startswith("diff --git "):
            current_file = None
            continue
        if line.startswith("+++ "):
            current_file = _parse_diff_target_path(line)
            continue
        match = _HUNK_HEADER_RE.match(line)
        if match:
            old_remaining = int(match.group(2)) if match.group(2) is not None else 1
            new_line = int(match.group(3))
            new_remaining = int(match.group(4)) if match.group(4) is not None else 1
            in_hunk = old_remaining > 0 or new_remaining > 0
            continue

    return added


def compute_diff_coverage(
    added_lines: dict[str, set[int]],
    by_file_line: dict[tuple[str, int], int],
    min_percent: float,
) -> DiffCoverageResult:
    """Compute line coverage across changed coverable lines against the minimum threshold."""
    covered = 0
    total = 0
    uncovered: list[tuple[str, int]] = []

    for file_path in sorted(added_lines):
        if _is_excluded_file(file_path):
            continue
        for line_no in sorted(added_lines[file_path]):
            hits = by_file_line.get((file_path, line_no))
            if hits is None:
                continue
            total += 1
            if hits > 0:
                covered += 1
            else:
                uncovered.append((file_path, line_no))

    if total == 0:
        return DiffCoverageResult(covered=0, total=0, min_percent=min_percent, passed=True)

    percent = (100.0 * covered) / total
    return DiffCoverageResult(
        covered=covered,
        total=total,
        min_percent=min_percent,
        passed=percent >= min_percent,
        uncovered_lines=tuple(uncovered),
    )


def _format_percent(covered: int, total: int) -> str:
    """Format a covered/total ratio as a one-decimal percentage, or N/A when total is zero."""
    if total == 0:
        return "N/A"
    return f"{(100.0 * covered) / total:.1f}%"


def format_markdown_summary(
    summaries: list[AssemblyCoverage],
    diff_result: DiffCoverageResult | None = None,
) -> str:
    """Render per-assembly coverage and optional PR-diff gate status as GitHub Markdown."""
    lines = [
        "## Code Coverage Gate Summary",
        "",
        "| Assembly | Lines | Line % | Branches | Branch % |",
        "| :--- | ---: | ---: | ---: | ---: |",
    ]

    total_lines_covered = 0
    total_lines = 0
    total_branches_covered = 0
    total_branches = 0

    for item in summaries:
        total_lines_covered += item.lines_covered
        total_lines += item.lines_total
        total_branches_covered += item.branches_covered
        total_branches += item.branches_total
        lines.append(
            f"| {item.name} | {item.lines_covered}/{item.lines_total} "
            f"| {_format_percent(item.lines_covered, item.lines_total)} "
            f"| {item.branches_covered}/{item.branches_total} "
            f"| {_format_percent(item.branches_covered, item.branches_total)} |"
        )

    lines.append(
        f"| **Total** | **{total_lines_covered}/{total_lines}** "
        f"| **{_format_percent(total_lines_covered, total_lines)}** "
        f"| **{total_branches_covered}/{total_branches}** "
        f"| **{_format_percent(total_branches_covered, total_branches)}** |"
    )

    if diff_result is not None:
        lines.extend(["", "### PR Diff Line Coverage", ""])
        if diff_result.total == 0:
            lines.append(
                f"No coverable C# lines were modified in the diff. "
                f"Gate **passed** (0/0, threshold >= {diff_result.min_percent:.1f}%)."
            )
        else:
            status = "passed" if diff_result.passed else "failed"
            pct = diff_result.percent if diff_result.percent is not None else 0.0
            lines.append(
                f"PR diff line coverage: **{pct:.1f}%** "
                f"({diff_result.covered}/{diff_result.total} coverable lines, "
                f"threshold >= {diff_result.min_percent:.1f}%) - **{status}**."
            )
            if not diff_result.passed and diff_result.uncovered_lines:
                lines.extend(["", "Uncovered changed lines:"])
                shown = diff_result.uncovered_lines[:_MAX_UNCOVERED_LIST]
                for file_path, line_no in shown:
                    lines.append(f"- `{file_path}:{line_no}`")
                remaining = len(diff_result.uncovered_lines) - len(shown)
                if remaining > 0:
                    lines.append(f"- ... and {remaining} more")

    return "\n".join(lines) + "\n"


def _run_git_diff(base_ref: str, repo_root: str) -> str:
    """Run git diff against base_ref for C# files and return raw unified diff output."""
    if base_ref.startswith("-"):
        raise ValueError(f"Invalid base ref: {base_ref}")
    result = subprocess.run(
        ["git", "diff", "--unified=0", f"{base_ref}...HEAD", "--", "*.cs"],
        cwd=repo_root,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )
    if result.returncode != 0:
        raise RuntimeError(f"git diff failed ({result.returncode}): {result.stderr.strip()}")
    return result.stdout


def _append_summary(summary_path: Path, markdown: str) -> None:
    """Append rendered Markdown summary to summary_path, creating parent folders if needed."""
    summary_path.parent.mkdir(parents=True, exist_ok=True)
    needs_separator = summary_path.exists() and summary_path.stat().st_size > 0
    with summary_path.open("a", encoding="utf-8") as handle:
        if needs_separator:
            handle.write("\n")
        handle.write(markdown)


def _build_parser() -> argparse.ArgumentParser:
    """Build the command-line argument parser for coverage gate evaluation."""
    parser = argparse.ArgumentParser(
        description="Merge Cobertura XML reports and enforce PR-diff line coverage thresholds.",
    )
    parser.add_argument(
        "--cobertura-dir",
        required=True,
        type=Path,
        help="Directory searched recursively for *.cobertura.xml reports.",
    )
    parser.add_argument(
        "--summary-file",
        type=Path,
        default=None,
        help="Optional Markdown file path to append the coverage summary to.",
    )
    parser.add_argument(
        "--base-ref",
        default=None,
        help="Optional git base ref for computing PR-diff line coverage against HEAD.",
    )
    parser.add_argument(
        "--pr-diff-min",
        type=float,
        default=80.0,
        help="Minimum required PR-diff line coverage percentage (default: 80.0).",
    )
    parser.add_argument(
        "--repo-root",
        default=None,
        help="Repository root used to normalize absolute Cobertura paths (defaults to cwd).",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    """Run the coverage gate CLI and return a process exit code."""
    parser = _build_parser()
    args = parser.parse_args(argv)
    if not 0.0 <= args.pr_diff_min <= 100.0:
        parser.error("--pr-diff-min must be between 0.0 and 100.0.")

    repo_root = args.repo_root if args.repo_root is not None else str(Path.cwd())
    cobertura_files = discover_cobertura_files(args.cobertura_dir)
    if not cobertura_files:
        print(f"No *.cobertura.xml files found under {args.cobertura_dir}.", file=sys.stderr)
        return 1

    coverage = parse_cobertura_files(cobertura_files, repo_root=repo_root)
    summaries = summarize_assemblies(coverage)

    diff_result: DiffCoverageResult | None = None
    if args.base_ref is not None:
        try:
            diff_text = _run_git_diff(args.base_ref, repo_root=repo_root)
        except (ValueError, RuntimeError, OSError) as exc:
            print(str(exc), file=sys.stderr)
            return 1
        added_lines = parse_unified_diff_added_lines(diff_text)
        diff_result = compute_diff_coverage(added_lines, coverage.by_file_line, args.pr_diff_min)

    markdown = format_markdown_summary(summaries, diff_result=diff_result)
    sys.stdout.write(markdown)
    if args.summary_file is not None:
        _append_summary(args.summary_file, markdown)

    if diff_result is not None and not diff_result.passed:
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
