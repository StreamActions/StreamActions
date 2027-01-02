"""Download, SHA-256 verify, and install pinned CLI tools declared in ``.github/tools-manifest.json``."""

from __future__ import annotations

import argparse
from collections.abc import Sequence
import hashlib
import hmac
import json
import os
from pathlib import Path
import re
import shutil
import stat
import sys
import tarfile
import tempfile
import urllib.parse
import urllib.request
import zipfile

_SHA256_HEX_RE = re.compile(r"^[0-9a-f]{64}$")
_SAFE_BINARY_NAME_RE = re.compile(r"^[A-Za-z0-9._-]+$")
_DEFAULT_MANIFEST = Path(__file__).resolve().parents[1] / "tools-manifest.json"
_USER_AGENT = "StreamActions-CI-ToolInstaller/1.0"


def _compute_sha256(file_path: Path) -> str:
    """Compute the lowercase hexadecimal SHA-256 digest of ``file_path``."""
    digest = hashlib.sha256()
    with file_path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _validate_manifest_entry(
    manifest_data: dict[str, object],
    tool_name: str,
    platform: str,
) -> tuple[str, str]:
    """Validate and return ``(url, expected_sha256)`` for ``tool_name`` and ``platform``."""
    tools = manifest_data.get("tools")
    if not isinstance(tools, dict):
        raise ValueError("Manifest is missing a 'tools' object.")

    entry = tools.get(tool_name)
    if not isinstance(entry, dict):
        raise KeyError(f"Tool '{tool_name}' was not found in manifest.")

    if entry.get("kind") != "binary":
        raise ValueError(f"Tool '{tool_name}' is not a binary tool entry.")

    artifacts = entry.get("artifacts")
    if not isinstance(artifacts, dict):
        raise ValueError(f"Tool '{tool_name}' is missing an 'artifacts' object.")

    artifact = artifacts.get(platform)
    if not isinstance(artifact, dict):
        raise KeyError(f"Tool '{tool_name}' has no artifact defined for platform '{platform}'.")

    url = artifact.get("url")
    if not isinstance(url, str) or not url:
        raise ValueError(f"Tool '{tool_name}' ({platform}) is missing a download URL.")

    parsed = urllib.parse.urlparse(url)
    if parsed.scheme != "https" or not parsed.netloc:
        raise ValueError(f"Tool '{tool_name}' ({platform}) URL must use https://: {url}")

    expected_sha256 = artifact.get("sha256")
    if not isinstance(expected_sha256, str) or not _SHA256_HEX_RE.fullmatch(expected_sha256.lower()):
        raise ValueError(
            f"Tool '{tool_name}' ({platform}) does not have a verified 64-char SHA-256 checksum."
        )

    return url, expected_sha256.lower()


def _download_file(url: str, destination: Path) -> None:
    """Download ``url`` over HTTPS into ``destination``."""
    request = urllib.request.Request(url, headers={"User-Agent": _USER_AGENT})
    with urllib.request.urlopen(request, timeout=120) as response, destination.open("wb") as handle:
        shutil.copyfileobj(response, handle)


def _ensure_safe_relative_member(member_name: str, extract_root: Path) -> Path:
    """Validate that an archive member resolves strictly inside ``extract_root``."""
    normalized = member_name.replace("\\", "/")
    if not normalized or normalized.startswith("/") or ".." in normalized.split("/"):
        raise ValueError(f"Refusing to extract archive member with unsafe path: {member_name}")
    target = (extract_root / normalized).resolve()
    root_resolved = extract_root.resolve()
    if target != root_resolved and root_resolved not in target.parents:
        raise ValueError(f"Refusing to extract archive member outside destination: {member_name}")
    return target


def _extract_archive(archive_path: Path, extract_root: Path) -> None:
    """Safely extract a ``.tar.gz``/``.tgz`` or ``.zip`` archive into ``extract_root``."""
    lower_name = archive_path.name.lower()
    if lower_name.endswith((".tar.gz", ".tgz")):
        with tarfile.open(archive_path, mode="r:gz") as tar:
            for member in tar.getmembers():
                if member.issym() or member.islnk() or member.isdev():
                    raise ValueError(f"Refusing to extract unsupported archive entry: {member.name}")
                _ensure_safe_relative_member(member.name, extract_root)
                tar.extract(member, path=extract_root, filter="data")
        return

    if lower_name.endswith(".zip"):
        with zipfile.ZipFile(archive_path, mode="r") as zf:
            for info in zf.infolist():
                _ensure_safe_relative_member(info.filename, extract_root)
                mode = (info.external_attr >> 16) & 0o170000
                if mode == stat.S_IFLNK:
                    raise ValueError(f"Refusing to extract symlink entry from zip: {info.filename}")
                zf.extract(info, path=extract_root)
        return

    raise ValueError(f"Unsupported archive format: {archive_path.name}")


def _find_extracted_binary(extract_root: Path, binary_name: str) -> Path:
    """Locate the extracted executable file matching ``binary_name`` inside ``extract_root``."""
    candidates = [
        path
        for path in sorted(extract_root.rglob("*"))
        if path.is_file() and path.name in {binary_name, f"{binary_name}.exe"}
    ]
    if not candidates:
        raise FileNotFoundError(
            f"Executable '{binary_name}' was not found inside the extracted archive."
        )
    return candidates[0]


def install_pinned_tool(
    tool_name: str,
    dest_dir: Path,
    *,
    manifest_path: Path = _DEFAULT_MANIFEST,
    platform: str = "linux-x64",
    binary_name: str | None = None,
) -> Path:
    """Download, verify SHA-256, extract, and install ``tool_name`` into ``dest_dir``."""
    target_binary = binary_name if binary_name is not None else tool_name
    if not _SAFE_BINARY_NAME_RE.fullmatch(target_binary):
        raise ValueError(f"Invalid binary name: {target_binary}")

    manifest_data = json.loads(manifest_path.read_text(encoding="utf-8"))
    if not isinstance(manifest_data, dict):
        raise ValueError("Manifest root must be a JSON object.")

    url, expected_sha256 = _validate_manifest_entry(manifest_data, tool_name, platform)
    archive_name = Path(urllib.parse.urlparse(url).path).name
    if not archive_name:
        raise ValueError(f"Could not determine archive filename from URL: {url}")

    with tempfile.TemporaryDirectory(prefix=f"sa-tool-{tool_name}-") as tmp_dir:
        tmp_path = Path(tmp_dir)
        archive_path = tmp_path / archive_name
        extract_root = tmp_path / "extracted"
        extract_root.mkdir(parents=True, exist_ok=True)

        _download_file(url, archive_path)
        actual_sha256 = _compute_sha256(archive_path)
        if not hmac.compare_digest(actual_sha256, expected_sha256):
            raise ValueError(
                f"SHA-256 mismatch for '{tool_name}' ({platform}): "
                f"expected {expected_sha256}, got {actual_sha256}"
            )

        _extract_archive(archive_path, extract_root)
        extracted_binary = _find_extracted_binary(extract_root, target_binary)

        dest_dir.mkdir(parents=True, exist_ok=True)
        installed_path = dest_dir / extracted_binary.name
        shutil.copy2(extracted_binary, installed_path)
        os.chmod(installed_path, 0o755)
        return installed_path


def build_parser() -> argparse.ArgumentParser:
    """Construct the command-line argument parser for installing pinned tools."""
    parser = argparse.ArgumentParser(
        description="Download, verify SHA-256, and install a pinned CLI tool from tools-manifest.json."
    )
    parser.add_argument("tool", help="Tool key in tools-manifest.json (for example, gitleaks).")
    parser.add_argument(
        "--dest-dir",
        type=Path,
        required=True,
        help="Target directory where the verified binary will be installed.",
    )
    parser.add_argument(
        "--platform",
        default="linux-x64",
        help="Artifact platform key in tools-manifest.json (default: linux-x64).",
    )
    parser.add_argument(
        "--manifest",
        type=Path,
        default=_DEFAULT_MANIFEST,
        help="Path to tools-manifest.json.",
    )
    parser.add_argument(
        "--binary-name",
        default=None,
        help="Expected executable filename inside the archive (defaults to tool key).",
    )
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    """CLI entry point returning 0 on verified install or 1 on error."""
    args = build_parser().parse_args(argv)
    try:
        installed = install_pinned_tool(
            args.tool,
            args.dest_dir,
            manifest_path=args.manifest,
            platform=args.platform,
            binary_name=args.binary_name,
        )
    except Exception as ex:  # noqa: BLE001
        print(f"[FAIL] install_pinned_tool: {ex}", file=sys.stderr)
        return 1

    print(f"[PASS] Installed verified '{args.tool}' ({args.platform}) to {installed}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
