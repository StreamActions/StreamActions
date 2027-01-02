"""Repository hygiene CI gates for license headers, projects, workflows, APIs, migrations, and locales."""

from __future__ import annotations

import argparse
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ALLOWED_ACTION_OWNERS = frozenset({"actions", "github", "microsoft", "docker", "astral-sh"})
FORBIDDEN_CSPROJ_PROPS = frozenset(
    {
        "AnalysisLevel",
        "AnalysisLevelStyle",
        "EnforceCodeStyleInBuild",
        "GenerateDocumentationFile",
        "AccelerateBuildsInVisualStudio",
    }
)
SMART_QUOTES = {
    "\u2019": "curly apostrophe (U+2019)",
    "\u201c": "left smart double quote (U+201C)",
    "\u201d": "right smart double quote (U+201D)",
}

_EXT_SECTION_RE = re.compile(r"^extensions:\s*(.+)$")
_XML_DECL_RE = re.compile(r"^<\?xml\s[^?]*\?>$")
_PINVOKES_RE = re.compile(r"\[\s*(?:global::)?(?:System\.Runtime\.InteropServices\.)?(?:DllImport|LibraryImport)\b")
_SHA40_RE = re.compile(r"^[0-9a-f]{40}$")
_UNSAFE_EXPR_RE = re.compile(r"\$\{\{[^}]*\b(?:inputs|github\.event)\.[^}]*\}\}")
_SECRETS_REF_RE = re.compile(r"\bsecrets\.")
_YAML_KEY_RE = re.compile(r"^(\s*)(-\s+)?([A-Za-z0-9_-]+)\s*:(.*)$")
_BLOCK_SCALAR_RE = re.compile(r"^[|>][0-9+-]*\s*(?:#.*)?$")
_PERMISSIONS_TOP_RE = re.compile(r"^permissions:\s*(?:.*)?$")
_SHIPPED_API_RE = re.compile(r"(?:^|/)PublicAPI\.Shipped\.txt$")
_UNSHIPPED_API_RE = re.compile(r"(?:^|/)PublicAPI\.Unshipped\.txt$")
_MIGRATION_CS_RE = re.compile(r"^StreamActions\.Database/Migrations/.+\.cs$")
_DESTRUCTIVE_CALL_RE = re.compile(r"\b(DropTable|DropColumn|RenameTable|RenameColumn)\s*\(")
_ALTER_COLUMN_RE = re.compile(r"\bAlterColumn\s*(?:<[^>]+>)?\s*\(")
_NULLABLE_FALSE_RE = re.compile(r"\bnullable\s*:\s*false\b")
_OLD_NULLABLE_TRUE_RE = re.compile(r"\boldNullable\s*:\s*true\b")
_PLACEHOLDER_RE = re.compile(r"\{([^{}]+)\}")
_SKIP_DIRS = frozenset({".git", "bin", "obj", ".vs", "node_modules"})


@dataclass(frozen=True)
class GateResult:
    """Outcome of a single hygiene check subcommand."""

    gate: str
    errors: tuple[str, ...]

    @property
    def passed(self) -> bool:
        """Return True when the gate reported zero errors."""
        return len(self.errors) == 0


def _normalize_rel_path(path: str) -> str:
    """Normalize a repository-relative path to POSIX separators without leading './'."""
    normalized = path.replace("\\", "/")
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def _run_git(repo_root: Path, args: Sequence[str]) -> subprocess.CompletedProcess[str]:
    """Run a git command rooted at ``repo_root`` with UTF-8 output and unquoted paths."""
    return subprocess.run(
        ["git", "-c", "core.quotepath=false", *args],
        cwd=repo_root,
        capture_output=True,
        text=True,
        encoding="utf-8",
        check=False,
    )


def _list_tracked_files(repo_root: Path) -> list[str]:
    """Return tracked repository file paths using ``git ls-files``."""
    proc = _run_git(repo_root, ["ls-files"])
    if proc.returncode != 0:
        raise RuntimeError(f"git ls-files failed: {proc.stderr.strip() or proc.stdout.strip()}")
    return [_normalize_rel_path(line.strip()) for line in proc.stdout.splitlines() if line.strip()]


def parse_license_headers(license_file: Path) -> dict[str, list[str]]:
    """Parse extension-to-header line mappings from ``StreamActions.sln.licenseheader``."""
    headers: dict[str, list[str]] = {}
    current_exts: list[str] = []
    current_lines: list[str] = []

    def _flush() -> None:
        if current_exts and current_lines:
            for ext in current_exts:
                headers[ext] = list(current_lines)

    raw_text = license_file.read_text(encoding="utf-8-sig")
    for line in raw_text.splitlines():
        section_match = _EXT_SECTION_RE.match(line.strip())
        if section_match:
            _flush()
            current_exts = [token.lower() for token in section_match.group(1).split() if token.strip()]
            current_lines = []
            continue
        if not line.strip():
            _flush()
            current_exts = []
            current_lines = []
            continue
        if current_exts:
            current_lines.append(line.rstrip(" \t"))

    _flush()
    return headers


def _should_skip_license_path(rel_path: str) -> bool:
    """Return True if a relative path is exempt from license-header hygiene checks."""
    norm = _normalize_rel_path(rel_path)
    parts = norm.split("/")
    name = parts[-1]
    if norm.startswith(".agents/") or norm.startswith(".github/"):
        return True
    if norm.startswith("docs/reference/generated/"):
        return True
    if norm.startswith("StreamActions.Database/Migrations/"):
        return True
    if norm == "CODE_OF_CONDUCT.md":
        return True
    if name in {"README.md", "AGENTS.md"}:
        return True
    if any(part.startswith(".") for part in parts):
        return True
    return False


def _contains_header_near_top(lines: Sequence[str], expected_header: Sequence[str], limit: int = 30) -> bool:
    """Return True when ``expected_header`` appears contiguously within the first ``limit`` lines."""
    window = list(lines[:limit])
    header_len = len(expected_header)
    if header_len == 0 or len(window) < header_len:
        return False
    for start in range(len(window) - header_len + 1):
        if window[start : start + header_len] == list(expected_header):
            return True
    return False


def check_license_headers(
    repo_root: Path,
    license_file: Path | None = None,
    paths: Sequence[str] | None = None,
) -> GateResult:
    """Validate license headers, trailing whitespace, and smart punctuation on repository files."""
    resolved_license = license_file if license_file is not None else repo_root / "StreamActions.sln.licenseheader"
    if not resolved_license.is_file():
        return GateResult("license-headers", (f"License header template not found: {resolved_license}",))

    headers = parse_license_headers(resolved_license)
    if not headers:
        return GateResult("license-headers", (f"No header definitions parsed from {resolved_license}",))

    candidate_paths = [_normalize_rel_path(p) for p in paths] if paths is not None else _list_tracked_files(repo_root)
    errors: list[str] = []

    for rel_path in candidate_paths:
        if _should_skip_license_path(rel_path):
            continue
        file_path = repo_root / rel_path
        if not file_path.is_file():
            continue
        ext = file_path.suffix.lower()
        if ext not in headers:
            continue

        try:
            content = file_path.read_text(encoding="utf-8")
        except UnicodeDecodeError as ex:
            errors.append(f"{rel_path}: invalid UTF-8 encoding ({ex})")
            continue

        if content.startswith("\ufeff"):
            content = content[1:]
        lines = content.splitlines()
        expected = headers[ext]
        header_lines = lines
        if expected and expected[0].startswith("<!--") and lines and _XML_DECL_RE.match(lines[0]):
            header_lines = lines[1:]

        if file_path.name.lower().endswith(".g.cs"):
            top_text = "\n".join(lines[:30])
            if not _contains_header_near_top(lines, expected, limit=30):
                errors.append(f"{rel_path}: generated .g.cs file is missing the required AGPL license header")
            if "<auto-generated" not in top_text:
                errors.append(f"{rel_path}: generated .g.cs file is missing '<auto-generated />' marker")
        elif header_lines[: len(expected)] != expected:
            errors.append(f"{rel_path}: missing or mismatched license header for extension '{ext}'")

        for idx, line in enumerate(lines, start=1):
            if line != line.rstrip(" \t"):
                errors.append(f"{rel_path}:{idx}: trailing whitespace detected")
            for char, label in SMART_QUOTES.items():
                if char in line:
                    errors.append(f"{rel_path}:{idx}: disallowed {label}")

    return GateResult("license-headers", tuple(errors))


def _local_xml_tag(tag: str) -> str:
    """Strip an optional XML namespace prefix from an ElementTree tag name."""
    if tag.startswith("{") and "}" in tag:
        return tag.split("}", 1)[1]
    return tag


def _walk_project_files(repo_root: Path, suffixes: frozenset[str]) -> list[Path]:
    """Walk ``repo_root`` returning files with matching lowercase suffixes while pruning build folders."""
    results: list[Path] = []
    for dirpath, dirnames, filenames in os.walk(repo_root):
        dirnames[:] = sorted(name for name in dirnames if name not in _SKIP_DIRS)
        base = Path(dirpath)
        for filename in sorted(filenames):
            path = base / filename
            if path.suffix.lower() in suffixes:
                results.append(path)
    return results


def _strip_cs_line_comments(content: str) -> str:
    """Blank out single-line ``//`` comments outside string literals while preserving newlines."""
    out_lines: list[str] = []
    for line in content.splitlines():
        in_string = False
        escaped = False
        cut = len(line)
        i = 0
        while i < len(line):
            ch = line[i]
            if in_string:
                if escaped:
                    escaped = False
                elif ch == "\\":
                    escaped = True
                elif ch == '"':
                    in_string = False
            elif ch == '"':
                in_string = True
            elif ch == "/" and i + 1 < len(line) and line[i + 1] == "/":
                cut = i
                break
            i += 1
        out_lines.append(line[:cut])
    return "\n".join(out_lines)


def check_csproj_hygiene(repo_root: Path) -> GateResult:
    """Enforce centralized package versions, root build properties, and zero P/Invoke attributes."""
    errors: list[str] = []

    for csproj_path in _walk_project_files(repo_root, frozenset({".csproj"})):
        rel = _normalize_rel_path(str(csproj_path.relative_to(repo_root)))
        try:
            root = ET.fromstring(csproj_path.read_text(encoding="utf-8-sig"))
        except (OSError, ET.ParseError, UnicodeDecodeError) as ex:
            errors.append(f"{rel}: failed to parse .csproj XML ({ex})")
            continue

        for elem in root.iter():
            tag = _local_xml_tag(elem.tag)
            if tag == "PackageReference":
                for attr in ("Version", "VersionOverride"):
                    if attr in elem.attrib:
                        pkg = elem.attrib.get("Include") or elem.attrib.get("Update") or "<unknown>"
                        errors.append(f"{rel}: PackageReference '{pkg}' specifies inline '{attr}'")
                for child in elem:
                    child_tag = _local_xml_tag(child.tag)
                    if child_tag in {"Version", "VersionOverride"}:
                        pkg = elem.attrib.get("Include") or elem.attrib.get("Update") or "<unknown>"
                        errors.append(f"{rel}: PackageReference '{pkg}' specifies nested '<{child_tag}>'")
            elif tag == "PropertyGroup":
                for child in elem:
                    child_tag = _local_xml_tag(child.tag)
                    if child_tag in FORBIDDEN_CSPROJ_PROPS:
                        errors.append(
                            f"{rel}: duplicates root Directory.Build.props property '<{child_tag}>'"
                        )

    for cs_path in _walk_project_files(repo_root, frozenset({".cs"})):
        rel = _normalize_rel_path(str(cs_path.relative_to(repo_root)))
        try:
            raw = cs_path.read_text(encoding="utf-8-sig")
        except (OSError, UnicodeDecodeError) as ex:
            errors.append(f"{rel}: failed to read C# file ({ex})")
            continue
        code = _strip_cs_line_comments(raw)
        for idx, line in enumerate(code.splitlines(), start=1):
            match = _PINVOKES_RE.search(line)
            if match:
                errors.append(f"{rel}:{idx}: disallowed P/Invoke attribute '{match.group(0).strip()}'")

    return GateResult("csproj-hygiene", tuple(errors))


def _split_yaml_value_and_comment(raw_value: str) -> tuple[str, str]:
    """Split a YAML scalar value from an unquoted trailing ``# comment``."""
    in_single = False
    in_double = False
    for idx, ch in enumerate(raw_value):
        if ch == "'" and not in_double:
            in_single = not in_single
        elif ch == '"' and not in_single:
            if idx == 0 or raw_value[idx - 1] != "\\":
                in_double = not in_double
        elif ch == "#" and not in_single and not in_double:
            if idx == 0 or raw_value[idx - 1].isspace():
                return raw_value[:idx].strip(), raw_value[idx + 1 :].strip()
    return raw_value.strip(), ""


def _validate_uses_value(rel_path: str, line_no: int, raw_value: str) -> str | None:
    """Validate a single ``uses:`` reference for allowlisted owner, 40-char SHA, and tag comment."""
    value, comment = _split_yaml_value_and_comment(raw_value)
    unquoted = value
    if len(unquoted) >= 2 and unquoted[0] == unquoted[-1] and unquoted[0] in {"'", '"'}:
        unquoted = unquoted[1:-1]

    if unquoted.startswith("./.github/actions/"):
        if ".." in unquoted.split("/"):
            return f"{rel_path}:{line_no}: local action path must not contain '..': '{unquoted}'"
        return None

    if unquoted.count("@") != 1:
        return f"{rel_path}:{line_no}: external action '{unquoted}' must be pinned to '@<40-char-sha>'"

    action_ref, ref_version = unquoted.split("@", 1)
    if "/" not in action_ref:
        return f"{rel_path}:{line_no}: invalid action reference '{unquoted}'"

    owner = action_ref.split("/", 1)[0]
    if owner not in ALLOWED_ACTION_OWNERS:
        return f"{rel_path}:{line_no}: action owner '{owner}' is not in ALLOWED_ACTION_OWNERS"

    if not _SHA40_RE.fullmatch(ref_version):
        return f"{rel_path}:{line_no}: action '{action_ref}' must be pinned to a 40-char lowercase hex SHA"

    if not comment:
        return f"{rel_path}:{line_no}: pinned action '{action_ref}' must include a trailing '# <tag>' comment"

    return None


def _scan_workflow_file(file_path: Path, rel_path: str, *, is_workflow: bool) -> list[str]:
    """Inspect a single workflow or composite action YAML file for security and pinning rules."""
    errors: list[str] = []
    lines = file_path.read_text(encoding="utf-8-sig").splitlines()

    if is_workflow and not any(_PERMISSIONS_TOP_RE.match(line) for line in lines):
        errors.append(f"{rel_path}: workflow must declare explicit top-level 'permissions:'")

    block_indent: int | None = None
    block_key: str | None = None
    block_is_step_if = False
    steps_stack: list[int] = []

    for line_no, line in enumerate(lines, start=1):
        stripped = line.strip()

        if block_indent is not None:
            if not stripped:
                continue
            current_indent = len(line) - len(line.lstrip(" "))
            if current_indent > block_indent:
                if block_key in {"run", "script"}:
                    match = _UNSAFE_EXPR_RE.search(line)
                    if match:
                        errors.append(
                            f"{rel_path}:{line_no}: unsafe expression '{match.group(0)}' inside '{block_key}:' block"
                        )
                elif block_is_step_if and _SECRETS_REF_RE.search(line):
                    errors.append(f"{rel_path}:{line_no}: step-level 'if:' must not reference 'secrets.'")
                continue
            block_indent = None
            block_key = None
            block_is_step_if = False

        if not stripped or stripped.startswith("#"):
            continue

        leading_spaces = len(line) - len(line.lstrip(" "))
        is_seq_item = stripped.startswith("- ") or stripped == "-"

        while steps_stack:
            top = steps_stack[-1]
            if leading_spaces < top or (leading_spaces == top and not is_seq_item):
                steps_stack.pop()
            else:
                break

        key_match = _YAML_KEY_RE.match(line)
        if not key_match:
            continue

        indent_str, seq_prefix, key, raw_rest = key_match.groups()
        key_indent = len(indent_str) + (len(seq_prefix) if seq_prefix else 0)
        rest = raw_rest.strip()

        in_steps = bool(steps_stack) and key_indent > steps_stack[-1]

        if key == "steps" and not rest:
            steps_stack.append(len(indent_str))
            continue

        if key == "uses" and rest:
            uses_err = _validate_uses_value(rel_path, line_no, rest)
            if uses_err is not None:
                errors.append(uses_err)
            continue

        if _BLOCK_SCALAR_RE.match(rest):
            block_indent = len(indent_str)
            block_key = key
            block_is_step_if = key == "if" and in_steps
            continue

        if key in {"run", "script"} and rest:
            match = _UNSAFE_EXPR_RE.search(rest)
            if match:
                errors.append(
                    f"{rel_path}:{line_no}: unsafe expression '{match.group(0)}' inside '{key}:'"
                )
        elif key == "if" and in_steps and rest:
            value_only, _ = _split_yaml_value_and_comment(rest)
            if _SECRETS_REF_RE.search(value_only):
                errors.append(f"{rel_path}:{line_no}: step-level 'if:' must not reference 'secrets.'")

    return errors


def check_workflows(repo_root: Path) -> GateResult:
    """Validate workflow files and composite actions under ``.github/``."""
    errors: list[str] = []
    workflows_dir = repo_root / ".github" / "workflows"
    actions_dir = repo_root / ".github" / "actions"

    targets: list[tuple[Path, bool]] = []
    if workflows_dir.is_dir():
        for wf in sorted(workflows_dir.iterdir()):
            if wf.is_file() and wf.suffix.lower() in {".yml", ".yaml"}:
                targets.append((wf, True))
    if actions_dir.is_dir():
        for act in sorted(actions_dir.rglob("*")):
            if act.is_file() and act.name.lower() in {"action.yml", "action.yaml"}:
                targets.append((act, False))

    for file_path, is_workflow in targets:
        rel_path = _normalize_rel_path(str(file_path.relative_to(repo_root)))
        errors.extend(_scan_workflow_file(file_path, rel_path, is_workflow=is_workflow))

    return GateResult("workflows", tuple(errors))


def evaluate_public_api_diff(
    changed_files: Iterable[str],
    unshipped_diffs: dict[str, str],
    labels: Iterable[str],
) -> GateResult:
    """Evaluate PublicAPI shipped and unshipped diff changes against pull-request labels."""
    label_set = {lbl.strip().lower() for lbl in labels if lbl.strip()}
    errors: list[str] = []

    for raw_path in changed_files:
        norm = _normalize_rel_path(raw_path)
        if _SHIPPED_API_RE.search(norm) and "release" not in label_set:
            errors.append(f"{norm}: modified PublicAPI.Shipped.txt without 'release' label")

    for raw_path, diff_text in unshipped_diffs.items():
        norm = _normalize_rel_path(raw_path)
        if not _UNSHIPPED_API_RE.search(norm):
            continue
        for line in diff_text.splitlines():
            if line.startswith("+") and not line.startswith("+++"):
                added = line[1:].lstrip()
                if added.startswith("*REMOVED*") and "breaking-change" not in label_set:
                    errors.append(
                        f"{norm}: added '*REMOVED*' entry without 'breaking-change' label ({added})"
                    )

    return GateResult("public-api-diff", tuple(errors))


def check_public_api_diff(
    repo_root: Path,
    base_ref: str,
    labels_csv: str,
    head_ref: str | None = None,
) -> GateResult:
    """Inspect git diff against ``base_ref`` for guarded PublicAPI file modifications."""
    diff_args = [f"{base_ref}...{head_ref}"] if head_ref else [base_ref]
    names_proc = _run_git(repo_root, ["diff", "--name-only", *diff_args])
    if names_proc.returncode != 0:
        detail = names_proc.stderr.strip() or names_proc.stdout.strip()
        return GateResult("public-api-diff", (f"git diff --name-only failed: {detail}",))

    changed_files = [_normalize_rel_path(line.strip()) for line in names_proc.stdout.splitlines() if line.strip()]
    unshipped_diffs: dict[str, str] = {}
    for rel_path in changed_files:
        if not _UNSHIPPED_API_RE.search(rel_path):
            continue
        diff_proc = _run_git(repo_root, ["diff", "--unified=0", *diff_args, "--", rel_path])
        if diff_proc.returncode != 0:
            detail = diff_proc.stderr.strip() or diff_proc.stdout.strip()
            return GateResult("public-api-diff", (f"git diff failed for {rel_path}: {detail}",))
        unshipped_diffs[rel_path] = diff_proc.stdout

    labels = [token for token in labels_csv.split(",") if token.strip()]
    return evaluate_public_api_diff(changed_files, unshipped_diffs, labels)


def _strip_cs_comments_preserve_strings(content: str) -> str:
    """Strip C# line and block comments outside string literals to avoid comment false positives."""
    result: list[str] = []
    i = 0
    length = len(content)
    while i < length:
        ch = content[i]
        nxt = content[i + 1] if i + 1 < length else ""
        if ch == "/" and nxt == "/":
            while i < length and content[i] != "\n":
                i += 1
            continue
        if ch == "/" and nxt == "*":
            i += 2
            while i + 1 < length and not (content[i] == "*" and content[i + 1] == "/"):
                if content[i] == "\n":
                    result.append("\n")
                i += 1
            i += 2
            continue
        if ch == "@" and nxt == '"':
            result.append('@"')
            i += 2
            while i < length:
                if content[i] == '"':
                    if i + 1 < length and content[i + 1] == '"':
                        result.append('""')
                        i += 2
                        continue
                    result.append('"')
                    i += 1
                    break
                result.append(content[i])
                i += 1
            continue
        if ch == '"':
            result.append('"')
            i += 1
            while i < length:
                if content[i] == "\\" and i + 1 < length:
                    result.append(content[i : i + 2])
                    i += 2
                    continue
                result.append(content[i])
                i += 1
                if content[i - 1] == '"':
                    break
            continue
        result.append(ch)
        i += 1
    return "".join(result)


def _extract_balanced_parens(text: str, open_paren_index: int) -> str:
    """Extract text inside balanced parentheses starting at ``open_paren_index``."""
    depth = 0
    i = open_paren_index
    length = len(text)
    while i < length:
        ch = text[i]
        if ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
            if depth == 0:
                return text[open_paren_index + 1 : i]
        elif ch == '"':
            i += 1
            while i < length:
                if text[i] == "\\" and i + 1 < length:
                    i += 2
                    continue
                if text[i] == '"':
                    break
                i += 1
        i += 1
    return text[open_paren_index + 1 :]


def find_destructive_ddl(content: str) -> list[str]:
    """Return destructive EF Core DDL operation descriptions found in a migration file."""
    if "[ContractMigration(" in content or "# expand-contract: contract" in content:
        return []

    code = _strip_cs_comments_preserve_strings(content)
    findings: list[str] = []

    for match in _DESTRUCTIVE_CALL_RE.finditer(code):
        findings.append(f"{match.group(1)}()")

    for match in _ALTER_COLUMN_RE.finditer(code):
        open_idx = match.end() - 1
        call_body = _extract_balanced_parens(code, open_idx)
        if _NULLABLE_FALSE_RE.search(call_body) and _OLD_NULLABLE_TRUE_RE.search(call_body):
            findings.append("AlterColumn() tightening nullability (nullable: false, oldNullable: true)")

    return findings


def _is_checked_migration_path(rel_path: str) -> bool:
    """Return True when ``rel_path`` is a hand-authored EF Core migration C# file."""
    norm = _normalize_rel_path(rel_path)
    if not _MIGRATION_CS_RE.match(norm):
        return False
    lower_name = Path(norm).name.lower()
    if lower_name.endswith(".designer.cs") or lower_name.endswith("modelsnapshot.cs"):
        return False
    return True


def check_ef_expand_contract(
    repo_root: Path,
    base_ref: str,
    head_ref: str | None = None,
) -> GateResult:
    """Reject newly added EF Core migrations containing destructive DDL without contract markers."""
    diff_args = [f"{base_ref}...{head_ref}"] if head_ref else [base_ref]
    names_proc = _run_git(repo_root, ["diff", "--name-only", "--diff-filter=A", *diff_args])
    if names_proc.returncode != 0:
        detail = names_proc.stderr.strip() or names_proc.stdout.strip()
        return GateResult("ef-expand-contract", (f"git diff --name-only failed: {detail}",))

    errors: list[str] = []
    for raw_line in names_proc.stdout.splitlines():
        rel_path = _normalize_rel_path(raw_line.strip())
        if not rel_path or not _is_checked_migration_path(rel_path):
            continue

        if head_ref:
            show_proc = _run_git(repo_root, ["show", f"{head_ref}:{rel_path}"])
            if show_proc.returncode != 0:
                detail = show_proc.stderr.strip() or show_proc.stdout.strip()
                errors.append(f"{rel_path}: failed to read file from '{head_ref}' ({detail})")
                continue
            content = show_proc.stdout
        else:
            file_path = repo_root / rel_path
            if not file_path.is_file():
                continue
            content = file_path.read_text(encoding="utf-8-sig")

        findings = find_destructive_ddl(content)
        if findings:
            joined = ", ".join(findings)
            errors.append(
                f"{rel_path}: destructive DDL ({joined}) requires '[ContractMigration(...)]' "
                "or '# expand-contract: contract'"
            )

    return GateResult("ef-expand-contract", tuple(errors))


def _build_unique_object_pairs_hook(rel_path: str):
    """Build a JSON ``object_pairs_hook`` that raises ``ValueError`` on duplicate object keys."""

    def _hook(pairs: list[tuple[str, object]]) -> dict[str, object]:
        seen: set[str] = set()
        result: dict[str, object] = {}
        for key, value in pairs:
            if key in seen:
                raise ValueError(f"{rel_path}: duplicate JSON key '{key}'")
            seen.add(key)
            result[key] = value
        return result

    return _hook


def _extract_placeholders(text: str) -> set[str]:
    """Extract ``{placeholder}`` tokens from a locale string while ignoring escaped braces."""
    unescaped = text.replace("{{", "").replace("}}", "")
    return {match.group(1) for match in _PLACEHOLDER_RE.finditer(unescaped)}


def _flatten_locale_strings(node: object, prefix: str, out: dict[str, set[str] | None]) -> None:
    """Flatten nested JSON locale values into dotted key paths mapped to placeholder sets."""
    if isinstance(node, str):
        out[prefix] = _extract_placeholders(node)
    elif isinstance(node, dict):
        for key, value in node.items():
            child_prefix = f"{prefix}.{key}" if prefix else key
            _flatten_locale_strings(value, child_prefix, out)
    elif isinstance(node, list):
        for idx, value in enumerate(node):
            child_prefix = f"{prefix}[{idx}]"
            _flatten_locale_strings(value, child_prefix, out)
    else:
        out[prefix] = None


def _discover_locale_roots(repo_root: Path) -> list[Path]:
    """Return ``StreamActions.Core/locales`` and ``StreamActions.*.UI/locales`` directories."""
    roots: list[Path] = []
    for entry in sorted(repo_root.iterdir()):
        if not entry.is_dir():
            continue
        if entry.name == "StreamActions.Core" or (
            entry.name.startswith("StreamActions.") and entry.name.endswith(".UI")
        ):
            locales_dir = entry / "locales"
            if locales_dir.is_dir():
                roots.append(locales_dir)
    return roots


def check_locales(repo_root: Path) -> GateResult:
    """Validate UTF-8 encoding, duplicate keys, and placeholder parity across locale JSON files."""
    errors: list[str] = []
    locale_roots = _discover_locale_roots(repo_root)

    for locales_dir in locale_roots:
        parsed_by_culture: dict[str, dict[str, dict[str, set[str] | None]]] = {}
        for culture_dir in sorted(locales_dir.iterdir()):
            if not culture_dir.is_dir():
                continue
            culture = culture_dir.name
            for json_file in sorted(culture_dir.glob("*.json")):
                rel_path = _normalize_rel_path(str(json_file.relative_to(repo_root)))
                try:
                    raw_text = json_file.read_bytes().decode("utf-8")
                except UnicodeDecodeError as ex:
                    errors.append(f"{rel_path}: invalid UTF-8 encoding ({ex})")
                    continue
                try:
                    data = json.loads(raw_text, object_pairs_hook=_build_unique_object_pairs_hook(rel_path))
                except (ValueError, json.JSONDecodeError) as ex:
                    errors.append(f"{rel_path}: invalid locale JSON ({ex})")
                    continue

                flattened: dict[str, set[str] | None] = {}
                _flatten_locale_strings(data, "", flattened)
                parsed_by_culture.setdefault(culture, {})[json_file.name] = flattened

        base_modules = parsed_by_culture.get("en-US", {})
        for culture, modules in sorted(parsed_by_culture.items()):
            if culture == "en-US":
                continue
            for module_name, entries in sorted(modules.items()):
                rel_prefix = _normalize_rel_path(str((locales_dir / culture / module_name).relative_to(repo_root)))
                if module_name not in base_modules:
                    errors.append(f"{rel_prefix}: no matching en-US baseline module '{module_name}'")
                    continue
                base_entries = base_modules[module_name]
                for key_path, tokens in sorted(entries.items()):
                    if key_path not in base_entries:
                        continue
                    base_tokens = base_entries[key_path]
                    if tokens is None or base_tokens is None:
                        if type(tokens) is not type(base_tokens):
                            errors.append(
                                f"{rel_prefix}: key '{key_path}' value type does not match en-US"
                            )
                        continue
                    if tokens != base_tokens:
                        expected_str = ", ".join(sorted(f"{{{t}}}" for t in base_tokens)) or "(none)"
                        actual_str = ", ".join(sorted(f"{{{t}}}" for t in tokens)) or "(none)"
                        errors.append(
                            f"{rel_prefix}: placeholder mismatch at '{key_path}' "
                            f"(expected {expected_str}, got {actual_str})"
                        )

    return GateResult("locales", tuple(errors))


def build_parser() -> argparse.ArgumentParser:
    """Construct the CLI argument parser with one subcommand per repository hygiene gate."""
    parser = argparse.ArgumentParser(description="StreamActions repository hygiene CI gates.")
    subparsers = parser.add_subparsers(dest="command", required=True)

    lic = subparsers.add_parser("license-headers", help="Check license headers, whitespace, and punctuation.")
    lic.add_argument("--repo-root", type=Path, default=Path("."), help="Repository root path.")
    lic.add_argument("--license-file", type=Path, default=None, help="Path to StreamActions.sln.licenseheader.")
    lic.add_argument("--paths", nargs="*", default=None, help="Optional subset of repo-relative paths to check.")

    csproj = subparsers.add_parser("csproj-hygiene", help="Check .csproj rules and P/Invoke usage.")
    csproj.add_argument("--repo-root", type=Path, default=Path("."), help="Repository root path.")

    wf = subparsers.add_parser("workflows", help="Check GitHub Actions workflows and composite actions.")
    wf.add_argument("--repo-root", type=Path, default=Path("."), help="Repository root path.")

    api = subparsers.add_parser("public-api-diff", help="Check PublicAPI shipped/unshipped PR label gates.")
    api.add_argument("--repo-root", type=Path, default=Path("."), help="Repository root path.")
    api.add_argument("--base-ref", required=True, help="Git base ref for comparison.")
    api.add_argument("--head-ref", default=None, help="Optional git head ref (defaults to working tree).")
    api.add_argument("--labels", default="", help="Comma-separated pull-request labels.")

    ef = subparsers.add_parser("ef-expand-contract", help="Check new EF Core migrations for destructive DDL.")
    ef.add_argument("--repo-root", type=Path, default=Path("."), help="Repository root path.")
    ef.add_argument("--base-ref", required=True, help="Git base ref for comparison.")
    ef.add_argument("--head-ref", default=None, help="Optional git head ref (defaults to working tree).")

    loc = subparsers.add_parser("locales", help="Validate locale JSON encoding, keys, and placeholders.")
    loc.add_argument("--repo-root", type=Path, default=Path("."), help="Repository root path.")

    return parser


def main(argv: Sequence[str] | None = None) -> int:
    """Execute the requested repository hygiene gate and return 0 on pass or 1 on failure."""
    args = build_parser().parse_args(argv)
    repo_root = args.repo_root.resolve()

    if args.command == "license-headers":
        result = check_license_headers(repo_root, license_file=args.license_file, paths=args.paths)
    elif args.command == "csproj-hygiene":
        result = check_csproj_hygiene(repo_root)
    elif args.command == "workflows":
        result = check_workflows(repo_root)
    elif args.command == "public-api-diff":
        result = check_public_api_diff(repo_root, args.base_ref, args.labels, head_ref=args.head_ref)
    elif args.command == "ef-expand-contract":
        result = check_ef_expand_contract(repo_root, args.base_ref, head_ref=args.head_ref)
    elif args.command == "locales":
        result = check_locales(repo_root)
    else:
        raise ValueError(f"Unsupported command: {args.command}")

    if result.passed:
        print(f"[PASS] {result.gate}")
        return 0

    for error in result.errors:
        print(f"[FAIL] {result.gate}: {error}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
