# coding=utf-8
#
# This file is part of StreamActions.
# Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
#
# StreamActions is free software: you can redistribute it and/or modify
# it under the terms of the GNU Affero General Public License as published by
# the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version.
#
# StreamActions is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU Affero General Public License for more details.
#
# You should have received a copy of the GNU Affero General Public License
# along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
#

"""
Base abstractions, repository discovery utilities, HTTP helpers, and report formatters
shared across all per-ecosystem dependency updaters.
"""

import fnmatch
import os
import re
import subprocess
import time
import urllib.parse
import xml.etree.ElementTree as ET
from abc import ABC, abstractmethod
from dataclasses import asdict, dataclass, field
from pathlib import Path

import requests

ALLOWED_ACTION_OWNERS = frozenset(
    {"actions", "github", "microsoft", "docker", "astral-sh"}
)
"""
GitHub organizations permitted for `uses:` workflow references.
"""

EXCLUDED_DIR_NAMES = frozenset(
    {
        ".git",
        ".vs",
        ".venv",
        "venv",
        "__pycache__",
        "bin",
        "obj",
        "node_modules",
        ".agents",
        ".output",
        ".cache",
        ".diff",
    }
)
"""
Directory names skipped during automatic repository project and file discovery.
"""

_NET_TFM_RE = re.compile(r"^net(?P<major>\d+)\.(?P<minor>\d+)(?:-.*)?$", re.IGNORECASE)
"""
Matches modern .NET target framework monikers such as `net10.0` or `net10.0-windows`.
"""

_STRIPPED_ENV_VARS: tuple[str, ...] = (
    "GITHUB_TOKEN",
    "GH_TOKEN",
    "INPUT_GITHUB-TOKEN",
    "ACTIONS_RUNTIME_TOKEN",
    "ACTIONS_ID_TOKEN_REQUEST_TOKEN",
    "GIT_PUSH_TOKEN",
)
"""
Environment variables containing sensitive authentication tokens stripped from child processes.
"""


@dataclass
class DependencyUpdate:
    """
    Represents a single applied (or dry-run proposed) dependency update.
    """

    ecosystem: str
    name: str
    old_version: str
    new_version: str
    source_file: str
    release_url: str | None = None
    notes: str | None = None


@dataclass
class SkippedUpdate:
    """
    Represents a candidate dependency update that was intentionally skipped or rolled back.
    """

    ecosystem: str
    name: str
    current_version: str
    candidate_version: str
    source_file: str
    reason: str


@dataclass
class VerificationFailure:
    """
    Captures structured diagnostics for a failed verification or lock/build command.
    """

    ecosystem: str
    stage: str
    command: list[str]
    exit_code: int
    packages: list[dict[str, str]] = field(default_factory=list)
    summary: str = ""
    stdout: str = ""
    stderr: str = ""
    scope: str = "isolated"


@dataclass
class EcosystemResult:
    """
    Aggregates all changes, skipped candidates, verification steps, failures, and errors for one ecosystem.
    """

    ecosystem: str
    updates: list[DependencyUpdate] = field(default_factory=list)
    skipped: list[SkippedUpdate] = field(default_factory=list)
    errors: list[str] = field(default_factory=list)
    modified_files: list[str] = field(default_factory=list)
    verification: list[str] = field(default_factory=list)
    failures: list[VerificationFailure] = field(default_factory=list)

    @property
    def has_changes(self) -> bool:
        """
        Return True if any files were modified or updates were proposed.

        Returns:
            bool: True when updates or modified files are non-empty.
        """
        return bool(self.updates or self.modified_files)


class BaseUpdater(ABC):
    """
    Abstract base class for ecosystem-specific dependency updaters.
    """

    ecosystem: str = "base"
    user_agent: str = "streamactions.dependency.updater/1"

    def __init__(
        self,
        repo_root: str | Path,
        dry_run: bool = False,
        verify: bool = False,
        github_token: str | None = None,
        timeout: int = 30,
    ) -> None:
        """
        Initialize the updater for a repository root.

        Args:
            repo_root (str | Path): Path to the repository root directory.
            dry_run (bool): When True, compute updates without writing files in the workspace.
            verify (bool): When True, run ecosystem verification commands after applying updates.
            github_token (str | None): Optional GitHub token for authenticated GitHub API requests.
            timeout (int): HTTP request timeout in seconds.
        """
        self.repo_root = Path(repo_root).resolve()
        self.dry_run = dry_run
        self.verify = verify
        self.github_token = (
            github_token or os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
        )
        self.timeout = timeout
        self.session = requests.Session()
        self.session.headers.update({"User-Agent": self.user_agent})

    def rel_path(self, path: Path) -> str:
        """
        Convert an absolute path inside the repository to a POSIX-style relative path.

        Args:
            path (Path): Target path inside `repo_root`.

        Returns:
            str: Forward-slash relative path from `repo_root`.
        """
        return path.resolve().relative_to(self.repo_root).as_posix()

    def discover_files(self, *patterns: str) -> list[Path]:
        """
        Automatically discover files in the repository matching any of the supplied filename globs.

        Args:
            *patterns (str): Filename glob patterns (for example `Directory.Packages.props` or `*.csproj`).

        Returns:
            list[Path]: Sorted list of matching file paths, excluding build and cache directories.
        """
        matches: list[Path] = []
        for root, dirs, files in os.walk(self.repo_root):
            dirs[:] = sorted(d for d in dirs if d not in EXCLUDED_DIR_NAMES)
            root_path = Path(root)
            for filename in sorted(files):
                if any(fnmatch.fnmatch(filename, pat) for pat in patterns):
                    matches.append(root_path / filename)
        return sorted(matches, key=lambda p: self.rel_path(p))

    def discover_dotnet_runtime(self) -> tuple[int, int] | None:
        """
        Discover the active target .NET runtime version from `Directory.Build.props` and `*.csproj` files.

        Reads `<TargetFramework>` and `<TargetFrameworks>` elements across discovered MSBuild files
        and returns the lowest `net<major>.<minor>` target framework version so all packages and
        images remain compatible across every project in the repository.

        Returns:
            tuple[int, int] | None: `(major, minor)` tuple (for example `(10, 0)`), or `None` if not found.
        """
        tfms: list[tuple[int, int]] = []
        candidate_files = self.discover_files("Directory.Build.props", "*.csproj")
        for file_path in candidate_files:
            try:
                tree = ET.parse(file_path)
            except ET.ParseError:
                continue
            root = tree.getroot()
            for tag_name in ("TargetFramework", "TargetFrameworks"):
                for elem in root.iter():
                    local_name = elem.tag.rsplit("}", 1)[-1]
                    if local_name != tag_name or not elem.text:
                        continue
                    for raw_tfm in elem.text.split(";"):
                        match = _NET_TFM_RE.match(raw_tfm.strip())
                        if match:
                            tfms.append(
                                (int(match.group("major")), int(match.group("minor")))
                            )
        return min(tfms) if tfms else None

    def http_request(
        self,
        method: str,
        url: str,
        headers: dict[str, str] | None = None,
        allow_status: tuple[int, ...] = (200,),
        max_retries: int = 3,
    ) -> requests.Response:
        """
        Execute an HTTP request with retry/backoff handling for transient rate-limit and server errors.

        Args:
            method (str): HTTP method (`GET`, `HEAD`, etc.).
            url (str): Target URL.
            headers (dict[str, str] | None): Optional extra request headers.
            allow_status (tuple[int, ...]): Status codes considered valid without raising.
            max_retries (int): Maximum retry attempts for transient failures.

        Returns:
            requests.Response: Completed HTTP response object.

        Raises:
            RuntimeError: If the URL is non-HTTPS, or if the final response status is not in `allow_status`.
        """
        parsed = urllib.parse.urlsplit(url)
        if parsed.scheme.lower() != "https" or not parsed.hostname:
            raise RuntimeError(f"Refusing non-HTTPS URL: {url}")

        req_headers = dict(headers) if headers else {}
        if (
            self.github_token
            and self.ecosystem == "actions"
            and (parsed.hostname or "").lower() == "api.github.com"
        ):
            req_headers.setdefault("Authorization", f"Bearer {self.github_token}")
            req_headers.setdefault("Accept", "application/vnd.github+json")
            req_headers.setdefault("X-GitHub-Api-Version", "2022-11-28")

        last_exc: Exception | None = None
        for attempt in range(max_retries):
            try:
                resp = self.session.request(
                    method, url, headers=req_headers, timeout=self.timeout
                )
                if resp.status_code in allow_status:
                    return resp
                if (
                    resp.status_code in (429, 500, 502, 503, 504)
                    and attempt < max_retries - 1
                ):
                    time.sleep(2**attempt)
                    continue
                raise RuntimeError(
                    f"HTTP {resp.status_code} for {method} {url}: {resp.text[:300]}"
                )
            except requests.RequestException as exc:
                last_exc = exc
                if attempt < max_retries - 1:
                    time.sleep(2**attempt)
                    continue
                raise RuntimeError(
                    f"HTTP request failed for {method} {url}: {exc}"
                ) from exc

        raise RuntimeError(f"HTTP request failed for {method} {url}: {last_exc}")

    def http_get_json(
        self, url: str, headers: dict[str, str] | None = None
    ) -> dict | list:
        """
        Fetch and decode a JSON payload from the specified URL.

        Args:
            url (str): Target URL.
            headers (dict[str, str] | None): Optional extra request headers.

        Returns:
            dict | list: Parsed JSON payload.
        """
        resp = self.http_request("GET", url, headers=headers)
        return resp.json()

    def run_command(
        self,
        args: list[str],
        cwd: Path | None = None,
    ) -> subprocess.CompletedProcess[str]:
        """
        Execute a subprocess command and capture stdout and stderr as UTF-8 text,
        stripping sensitive tokens from the child environment.

        Args:
            args (list[str]): Command and argument list.
            cwd (Path | None): Working directory; defaults to `repo_root`.

        Returns:
            subprocess.CompletedProcess[str]: Completed process result.
        """
        child_env = os.environ.copy()
        for var in _STRIPPED_ENV_VARS:
            child_env.pop(var, None)

        return subprocess.run(
            args,
            cwd=str(cwd or self.repo_root),
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            check=False,
            env=child_env,
        )

    @abstractmethod
    def update(self) -> EcosystemResult:
        """
        Discover dependencies for this ecosystem, resolve updates, and apply or preview them.

        Returns:
            EcosystemResult: Structured summary of applied updates, skipped candidates, and errors.
        """


def _read_newline_style(text: str) -> str:
    """
    Detect the dominant newline sequence in a text file so edits preserve existing line endings.

    Args:
        text (str): File content to inspect.

    Returns:
        str: `\\r\\n` if CRLF is present, otherwise `\\n`.
    """
    return "\r\n" if "\r\n" in text else "\n"


def write_text_preserving_newlines(path: Path, content: str, newline: str) -> None:
    """
    Write text to disk using the exact newline convention originally found in the file.

    Args:
        path (Path): Destination file path.
        content (str): Text content normalized to `\\n` or target newlines.
        newline (str): Target newline string (`\\r\\n` or `\\n`).
    """
    normalized = content.replace("\r\n", "\n").replace("\n", newline)
    with open(path, "w", encoding="utf-8", newline="") as handle:
        handle.write(normalized)


def detect_newline_style(path: Path) -> str:
    """
    Read a file and return its existing newline convention (`\\r\\n` or `\\n`).

    Args:
        path (Path): File path to inspect.

    Returns:
        str: `\\r\\n` or `\\n`.
    """
    with open(path, "r", encoding="utf-8", newline="") as handle:
        return _read_newline_style(handle.read())


_ANSI_ESCAPE_RE = re.compile(
    r"\x1b(?:\[[0-9;?]*[ -/]*[@-~]|\][^\x07\x1b]*(?:\x07|\x1b\\)|[@-Z\\-_])"
)
"""
Matches ANSI/VT escape sequences (CSI, OSC, and two-byte control sequences).
"""

_HIGH_SIGNAL_FAILURE_RE = re.compile(
    r"(?:"
    r":\s*(?:fatal\s+)?error\b"
    r"|^\s*error(?:\s+[A-Z]+\d+)?\s*:"
    r"|^\s*failed(?:\s|!|$)"
    r"|^\s*x\s+|^\s*×\s+"
    r"|^\s*unhandled exception"
    r"|^\s*assert\."
    r"|^\s*(?:unable to|no solution found|could not|fatal:)"
    r")",
    re.IGNORECASE,
)
"""
Matches high-signal diagnostic lines in compiler, test-runner, and package-manager output.
"""

_LOW_SIGNAL_SUMMARY_RE = re.compile(
    r"^(?:build failed\.|\d+\s+warning\(s\)|\d+\s+error\(s\)|time elapsed\s+.*)$",
    re.IGNORECASE,
)
"""
Matches trailing summary boilerplate lines that carry less context than specific error lines.
"""


def strip_ansi(text: str) -> str:
    """
    Remove ANSI escape sequences from command output text.

    Args:
        text (str): Raw text potentially containing terminal escape sequences.

    Returns:
        str: Plain text with ANSI escape sequences removed.
    """
    return _ANSI_ESCAPE_RE.sub("", text)


def combine_command_output(stdout: str | None, stderr: str | None) -> str:
    """
    Combine command stdout and stderr into a single diagnostic string without dropping either stream.

    Args:
        stdout (str | None): Captured standard output text.
        stderr (str | None): Captured standard error text.

    Returns:
        str: Combined trimmed output with non-empty streams joined by a newline.
    """
    parts = [part for part in ((stdout or "").strip(), (stderr or "").strip()) if part]
    return "\n".join(parts)


def extract_failure_summary(
    output: str, max_lines: int = 3, max_chars: int = 400
) -> str:
    """
    Extract a concise single-line failure summary from combined command output.

    Prioritizes explicit error, failure, or exception lines while skipping generic trailing
    summary boilerplate when specific diagnostics are available.

    Args:
        output (str): Combined stdout/stderr text from a failed command.
        max_lines (int): Maximum number of diagnostic lines to join.
        max_chars (int): Maximum character length of the returned summary.

    Returns:
        str: Single-line failure summary truncated to `max_chars`.
    """
    cleaned = strip_ansi(output or "").replace("\r\n", "\n").replace("\r", "\n")
    non_empty = [
        re.sub(r"\s+", " ", line).strip()
        for line in cleaned.splitlines()
        if line.strip()
    ]
    if not non_empty:
        return ""

    prioritized: list[str] = []
    seen: set[str] = set()
    for line in non_empty:
        if _LOW_SIGNAL_SUMMARY_RE.match(line):
            continue
        if _HIGH_SIGNAL_FAILURE_RE.search(line) and line not in seen:
            seen.add(line)
            prioritized.append(line)

    selected = prioritized[:max_lines] if prioritized else non_empty[-max_lines:]
    summary = "; ".join(selected)
    if len(summary) > max_chars:
        if max_chars <= 3:
            return summary[:max_chars]
        return summary[: max_chars - 3].rstrip() + "..."
    return summary


def _format_single_line_bullet(text: str) -> str:
    """
    Normalize text into a clean single-line string suitable for a Markdown list bullet.

    Args:
        text (str): Raw bullet text that may contain ANSI sequences or embedded newlines.

    Returns:
        str: Single-line whitespace-collapsed text.
    """
    cleaned = strip_ansi(text or "")
    return re.sub(r"\s+", " ", cleaned).strip()


def results_to_dict(
    results: list[EcosystemResult], runtime_tfm: tuple[int, int] | None = None
) -> dict:
    """
    Convert a list of `EcosystemResult` instances into a JSON-serializable dictionary.

    Args:
        results (list[EcosystemResult]): Updater results across ecosystems.
        runtime_tfm (tuple[int, int] | None): Discovered .NET target framework version, if any.

    Returns:
        dict: Serialized summary payload.
    """
    return {
        "dotnet_runtime": f"net{runtime_tfm[0]}.{runtime_tfm[1]}"
        if runtime_tfm
        else None,
        "has_changes": any(r.has_changes for r in results),
        "ecosystems": [asdict(r) for r in results],
    }


def failures_to_dict(
    results: list[EcosystemResult], runtime_tfm: tuple[int, int] | None = None
) -> dict:
    """
    Convert failure and error diagnostics across ecosystems into a JSON-serializable dictionary.

    Args:
        results (list[EcosystemResult]): Updater results across ecosystems.
        runtime_tfm (tuple[int, int] | None): Discovered .NET target framework version, if any.

    Returns:
        dict: Structured failure payload containing failing ecosystems, failures, errors, and skipped updates.
    """
    return {
        "dotnet_runtime": f"net{runtime_tfm[0]}.{runtime_tfm[1]}"
        if runtime_tfm
        else None,
        "has_failures": any(r.failures or r.errors for r in results),
        "ecosystems": [
            {
                "ecosystem": r.ecosystem,
                "failures": [asdict(f) for f in r.failures],
                "errors": list(r.errors),
                "skipped": [asdict(s) for s in r.skipped],
            }
            for r in results
            if r.failures or r.errors
        ],
    }


def _markdown_fence(text: str) -> str:
    """
    Compute a Markdown code-fence string longer than any backtick run present in `text`.

    Args:
        text (str): Log or code body that will be enclosed by the fence.

    Returns:
        str: Fence string consisting of at least three backticks.
    """
    max_run = max(
        (len(match.group(0)) for match in re.finditer(r"`+", text)), default=0
    )
    return "`" * max(3, max_run + 1)


def _escape_md_cell(value: str) -> str:
    """
    Escape pipe characters and newlines for safe rendering inside a Markdown table cell.

    Args:
        value (str): Cell text.

    Returns:
        str: Escaped Markdown cell string.
    """
    return value.replace("|", "\\|").replace("\r", " ").replace("\n", " ")


_MD_URL_TRANSLATION: dict[int, str] = str.maketrans(
    {
        "(": "%28",
        ")": "%29",
        "|": "%7C",
        "<": "%3C",
        ">": "%3E",
        "[": "%5B",
        "]": "%5D",
        '"': "%22",
        "'": "%27",
        "`": "%60",
    }
)
"""
Translation mapping for characters that could break out of Markdown link syntax or table cells.
"""


def _sanitize_md_url(url: str | None) -> str | None:
    """
    Sanitize and validate a URL for safe embedding in Markdown link targets and table cells.

    Args:
        url (str | None): Candidate URL string, or None.

    Returns:
        str | None: Sanitized HTTPS URL with Markdown breakout characters escaped,
            or None if invalid, non-HTTPS, or containing control/whitespace characters.
    """
    if not url:
        return None
    stripped = url.strip()
    if not stripped:
        return None
    if any(c.isspace() or ord(c) < 0x20 or ord(c) == 0x7F for c in stripped):
        return None
    try:
        parsed = urllib.parse.urlsplit(stripped)
    except ValueError:
        return None
    if parsed.scheme.lower() != "https" or not parsed.netloc:
        return None
    return stripped.translate(_MD_URL_TRANSLATION)


def format_markdown_report(
    results: list[EcosystemResult],
    runtime_tfm: tuple[int, int] | None = None,
    workflow_run_url: str | None = None,
) -> str:
    """
    Format one or more ecosystem update results into a Pull Request Markdown body.

    Args:
        results (list[EcosystemResult]): Results to include in the Markdown body.
        runtime_tfm (tuple[int, int] | None): Discovered .NET runtime TFM, if applicable.
        workflow_run_url (str | None): Optional workflow run URL linked when failures or errors exist.

    Returns:
        str: Formatted Markdown report suitable for a GitHub Pull Request description.
    """
    lines: list[str] = ["## Dependency Updates", ""]
    if runtime_tfm is not None:
        lines.append(
            f"- **Active .NET Runtime Target:** `net{runtime_tfm[0]}.{runtime_tfm[1]}` (runtime-aligned packages capped at major `{runtime_tfm[0]}`)"
        )
        lines.append("")

    has_failures = any(r.failures or r.errors for r in results)
    safe_run_url = _sanitize_md_url(workflow_run_url) if has_failures else None
    if safe_run_url:
        lines.append("> [!WARNING]")
        lines.append(
            f"> Verification or update failures were recorded. Inspect the [workflow run logs]({safe_run_url}) for full diagnostics."
        )
        lines.append("")

    ecosystem_titles = {
        "dotnet": ".NET / NuGet",
        "python": "Python / uv",
        "docker": "Docker",
        "actions": "GitHub Actions",
    }

    any_content = False
    for result in results:
        if not (
            result.updates
            or result.skipped
            or result.errors
            or result.verification
            or result.failures
        ):
            continue
        any_content = True
        title = ecosystem_titles.get(result.ecosystem, result.ecosystem)
        lines.append(f"### {title}")
        lines.append("")

        if result.updates:
            lines.append("| Dependency | From | To | File | Notes |")
            lines.append("| :--- | :--- | :--- | :--- | :--- |")
            for upd in result.updates:
                safe_url = _sanitize_md_url(upd.release_url)
                name_cell = (
                    f"[{_escape_md_cell(upd.name)}]({safe_url})"
                    if safe_url
                    else f"`{_escape_md_cell(upd.name)}`"
                )
                notes_cell = _escape_md_cell(upd.notes) if upd.notes else ""
                lines.append(
                    f"| {name_cell} | `{_escape_md_cell(upd.old_version)}` | `{_escape_md_cell(upd.new_version)}` | `{_escape_md_cell(upd.source_file)}` | {notes_cell} |"
                )
            lines.append("")
        else:
            lines.append("_No dependency updates applied for this ecosystem._")
            lines.append("")

        if result.skipped:
            lines.append("<details>")
            lines.append(
                f"<summary>Skipped or held-back updates ({len(result.skipped)})</summary>"
            )
            lines.append("")
            lines.append("| Dependency | Current | Candidate | File | Reason |")
            lines.append("| :--- | :--- | :--- | :--- | :--- |")
            for skip in result.skipped:
                lines.append(
                    f"| `{_escape_md_cell(skip.name)}` | `{_escape_md_cell(skip.current_version)}` | `{_escape_md_cell(skip.candidate_version)}` | `{_escape_md_cell(skip.source_file)}` | {_escape_md_cell(skip.reason)} |"
                )
            lines.append("")
            lines.append("</details>")
            lines.append("")

        if result.verification:
            lines.append("**Verification:**")
            for check in result.verification:
                lines.append(f"- {_format_single_line_bullet(check)}")
            lines.append("")

        if result.errors:
            lines.append("**Errors:**")
            for err in result.errors:
                lines.append(f"- {_format_single_line_bullet(err)}")
            lines.append("")

    if not any_content:
        lines.append("_No dependency updates available._")
        lines.append("")

    lines.append("---")
    lines.append(
        "_Automated by `DependencyUpdater` via GitHub Actions. Security advisories continue to be handled by Dependabot._"
    )
    return "\n".join(lines) + "\n"


def format_failures_markdown(
    results: list[EcosystemResult],
    runtime_tfm: tuple[int, int] | None = None,
    workflow_run_url: str | None = None,
) -> str:
    """
    Format structured verification failures and errors across ecosystems into Markdown diagnostics.

    Uses dynamic code-fence lengths so triple or longer backtick sequences inside captured tool logs
    cannot break the enclosing Markdown block.

    Args:
        results (list[EcosystemResult]): Results to inspect for failures and errors.
        runtime_tfm (tuple[int, int] | None): Discovered .NET runtime TFM, if applicable.
        workflow_run_url (str | None): Optional workflow run URL linked when failures or errors exist.

    Returns:
        str: Formatted Markdown failure report.
    """
    lines: list[str] = ["## Dependency Update Verification Failures", ""]
    if runtime_tfm is not None:
        lines.append(
            f"- **Active .NET Runtime Target:** `net{runtime_tfm[0]}.{runtime_tfm[1]}`"
        )
        lines.append("")

    has_failures = any(r.failures or r.errors for r in results)
    safe_run_url = _sanitize_md_url(workflow_run_url) if has_failures else None
    if safe_run_url:
        lines.append("> [!WARNING]")
        lines.append(f"> Inspect the full logs in the [workflow run]({safe_run_url}).")
        lines.append("")

    ecosystem_titles = {
        "dotnet": ".NET / NuGet",
        "python": "Python / uv",
        "docker": "Docker",
        "actions": "GitHub Actions",
    }

    any_content = False
    for result in results:
        if not (result.failures or result.errors):
            continue
        any_content = True
        title = ecosystem_titles.get(result.ecosystem, result.ecosystem)
        lines.append(f"### {title}")
        lines.append("")

        if result.errors:
            lines.append("**Errors:**")
            for err in result.errors:
                lines.append(f"- {_format_single_line_bullet(err)}")
            lines.append("")

        for idx, failure in enumerate(result.failures, start=1):
            lines.append(
                f"#### Failure {idx}: `{_format_single_line_bullet(failure.stage)}` ({failure.scope}, exit code {failure.exit_code})"
            )
            lines.append("")
            if failure.command:
                cmd_text = _format_single_line_bullet(" ".join(failure.command))
                cmd_fence = _markdown_fence(cmd_text)
                lines.append(f"- **Command:** {cmd_fence}{cmd_text}{cmd_fence}")
            if failure.summary:
                lines.append(
                    f"- **Summary:** {_format_single_line_bullet(failure.summary)}"
                )
            if failure.packages:
                lines.append("")
                lines.append("| Package | From | To | File |")
                lines.append("| :--- | :--- | :--- | :--- |")
                for pkg in failure.packages:
                    lines.append(
                        f"| `{_escape_md_cell(pkg.get('name', ''))}` | `{_escape_md_cell(pkg.get('from', ''))}` | `{_escape_md_cell(pkg.get('to', ''))}` | `{_escape_md_cell(pkg.get('source_file', ''))}` |"
                    )

            clean_stdout = strip_ansi(failure.stdout or "").strip()
            clean_stderr = strip_ansi(failure.stderr or "").strip()
            if clean_stdout or clean_stderr:
                log_sections: list[str] = []
                if clean_stdout and clean_stderr:
                    log_sections.append(
                        f"[stdout]\n{clean_stdout}\n\n[stderr]\n{clean_stderr}"
                    )
                elif clean_stdout:
                    log_sections.append(clean_stdout)
                else:
                    log_sections.append(clean_stderr)
                log_body = "\n".join(log_sections)
                fence = _markdown_fence(log_body)
                lines.append("")
                lines.append("<details>")
                lines.append("<summary>Captured command output</summary>")
                lines.append("")
                lines.append(f"{fence}text")
                lines.append(log_body)
                lines.append(fence)
                lines.append("</details>")
            lines.append("")

    if not any_content:
        lines.append("_No verification failures or errors recorded._")
        lines.append("")

    return "\n".join(lines) + "\n"
