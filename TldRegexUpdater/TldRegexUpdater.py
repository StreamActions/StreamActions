# coding=utf-8
#
# This file is part of StreamActions.
# Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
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

"""Generate backtracking-safe IANA and anti-workaround TLD trie regex patterns."""

from __future__ import annotations

import argparse
import itertools
import json
import sys
from collections.abc import Callable, Iterable, Mapping, Sequence
from pathlib import Path

import idna
import requests

IANA_TLDS_URL = "https://data.iana.org/TLD/tlds-alpha-by-domain.txt"
USER_AGENT = "StreamActions.TldRegexUpdater/1.0 (+https://github.com/StreamActions/StreamActions)"
EOP_MARK = "_"
REGEX_METACHARACTERS = frozenset(r"().\[]^$*+?{}|")
CHAR_CLASS_SPECIALS = REGEX_METACHARACTERS | frozenset("-")
MIN_ANTI_WORKAROUND_LENGTH = 2
SCRIPT_DIR = Path(__file__).resolve().parent

CSHARP_LICENSE_HEADER = """/*
 * This file is part of StreamActions.
 * Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */"""


def escape(text: str) -> str:
    """Escape regex metacharacters in literal text outside a character class."""
    return "".join(f"\\{ch}" if ch in REGEX_METACHARACTERS else ch for ch in text)


def _escape_char_class(ch: str) -> str:
    """Escape regex metacharacters and hyphens for use inside a character class."""
    if ch in CHAR_CLASS_SPECIALS:
        return f"\\{ch}"
    return ch


def _add_tld_recursive(tld_suffix: str, node: dict) -> dict:
    """Insert the remaining characters of a TLD string into a trie node recursively."""
    head = tld_suffix[0]
    child = node.setdefault(head, {})
    if len(tld_suffix) > 1:
        _add_tld_recursive(tld_suffix[1:], child)
    else:
        child[EOP_MARK] = {}
    return node


def add_tld(tld_map: dict, tld_s: str) -> None:
    """Insert a non-empty TLD string into the root trie dictionary."""
    if not tld_s:
        return
    _add_tld_recursive(tld_s, tld_map)


def load_replacements(path: str | Path) -> dict[str, list[str]]:
    """Load character replacement and omission rules from a text file."""
    replacements: dict[str, list[str]] = {}
    with open(path, encoding="utf8") as replacement_file:
        for raw_line in replacement_file:
            line = raw_line.strip()
            if not line or line.startswith("#"):
                continue
            parts = line.split()
            key_spec = parts[0]
            omittable = key_spec.endswith("!")
            ch = (key_spec[:-1] if omittable else key_spec).lower()
            options = [ch]
            if omittable:
                options.append("")
            for rep in parts[1:]:
                rep_lower = rep.lower()
                if rep_lower not in options:
                    options.append(rep_lower)
            replacements[ch] = options
    return replacements


def generate_anti_workaround_tlds(
    tlds_path: str | Path,
    replacements: Mapping[str, Sequence[str]],
    iana_tlds: Iterable[str] | None = None,
    min_length: int = MIN_ANTI_WORKAROUND_LENGTH,
) -> list[str]:
    """Generate sorted, filtered non-IANA leetspeak TLD variants from seed TLDs and rules."""
    excluded = {tld.lower() for tld in iana_tlds} if iana_tlds is not None else set()
    seen: set[str] = set()
    with open(tlds_path, encoding="utf8") as tlds_file:
        for raw_line in tlds_file:
            line = raw_line.strip()
            if not line or line.startswith("#"):
                continue
            tld = line.lower()
            char_options = [replacements.get(ch, [ch]) for ch in tld]
            for combo in itertools.product(*char_options):
                variant = "".join(combo)
                if (
                    len(variant) >= min_length
                    and any(ch.isalpha() for ch in variant)
                    and variant not in excluded
                ):
                    seen.add(variant)
    return sorted(seen)


def fetch_iana_tlds(
    url: str = IANA_TLDS_URL,
    timeout: int = 30,
    session: requests.Session | None = None,
) -> str:
    """Fetch the IANA root-zone TLD list text using a reusable HTTP session."""
    headers = {"User-Agent": USER_AGENT}
    if session is not None:
        response = session.get(url, headers=headers, timeout=timeout)
        if response.status_code != 200:
            raise RuntimeError(
                f"Failed to fetch IANA TLD list: HTTP {response.status_code}"
            )
        return response.text

    with requests.Session() as managed_session:
        response = managed_session.get(url, headers=headers, timeout=timeout)
        if response.status_code != 200:
            raise RuntimeError(
                f"Failed to fetch IANA TLD list: HTTP {response.status_code}"
            )
        return response.text


def parse_iana_tlds(tlds_response: str) -> tuple[list[str], dict[str, str]]:
    """Parse IANA root-zone text into sorted lowercase ASCII/Unicode TLDs and a punycode map."""
    iana_set: set[str] = set()
    xntlds: dict[str, str] = {}
    for raw_line in tlds_response.splitlines():
        line = raw_line.strip()
        if not line or line.startswith("#"):
            continue
        tld_s = line.lower()
        if tld_s.startswith("xn--"):
            decoded = idna.decode(tld_s).lower()
            xntlds[tld_s] = decoded
            iana_set.add(decoded)
        iana_set.add(tld_s)
    return sorted(iana_set), dict(sorted(xntlds.items()))


def build_tld_trie(tlds: Iterable[str]) -> dict:
    """Build a deterministic character trie from an iterable of TLD strings."""
    trie: dict = {}
    for tld in sorted(set(tlds)):
        add_tld(trie, tld)
    return trie


def combine_tlds_recursive(tlds: dict) -> dict:
    """Compress single-child chains in a TLD trie while preserving deterministic key ordering."""
    compressed: dict = {}
    for tld in sorted(tlds):
        if tld == EOP_MARK:
            compressed[tld] = tlds[tld]
            continue
        child = combine_tlds_recursive(tlds[tld])
        first_key = next(iter(child))
        if len(child) == 1 and first_key != EOP_MARK:
            compressed[tld + first_key] = child[first_key]
        else:
            compressed[tld] = child
    return compressed


def _format_single_run(curval: str) -> list[str]:
    """Format a contiguous single-character run for inclusion inside a regex character class."""
    if len(curval) == 1:
        return [_escape_char_class(curval)]
    if len(curval) == 2:
        return [_escape_char_class(curval[0]), _escape_char_class(curval[1])]
    return [f"{_escape_char_class(curval[0])}-{_escape_char_class(curval[-1])}"]


def combine_singles(singles: Iterable[str]) -> list[str]:
    """Sort, deduplicate, and compact consecutive single characters into character-class entries."""
    sorted_singles = sorted(set(singles))
    result: list[str] = []
    curval = ""
    for single in sorted_singles:
        if not curval:
            curval = single
        elif ord(single) != ord(curval[-1]) + 1:
            result.extend(_format_single_run(curval))
            curval = single
        else:
            curval += single
    if curval:
        result.extend(_format_single_run(curval))
    return result


def compile_regex_recursive(tlds: dict) -> str:
    """Compile a compressed TLD trie into a deterministic, quantifier-free regex fragment."""
    singles: dict[str, list[str]] = {}
    nonsingles: list[str] = []
    for tld in sorted(tlds):
        if tld == EOP_MARK:
            continue
        suffix = compile_regex_recursive(tlds[tld])
        if len(tld) == 1:
            singles.setdefault(suffix, []).append(tld)
        else:
            nonsingles.append(f"{escape(tld)}{suffix}")

    if not singles and not nonsingles:
        return ""

    parts = ["(?:"]
    first = True
    if EOP_MARK in tlds:
        parts.append("|")

    for suffix in sorted(singles):
        if not first:
            parts.append("|")
        first = False
        chars = sorted(singles[suffix])
        if len(chars) > 1:
            parts.append("[")
            parts.extend(combine_singles(chars))
            parts.append("]")
        else:
            parts.append(escape(chars[0]))
        parts.append(suffix)

    for nonsingle in sorted(nonsingles):
        if not first:
            parts.append("|")
        first = False
        parts.append(nonsingle)

    parts.append(")")
    return "".join(parts)


def build_tld_regex(tlds: Iterable[str]) -> tuple[dict, dict, str]:
    """Build the raw trie, compressed trie, and named TLD regex group for the given TLDs."""
    raw_trie = build_tld_trie(tlds)
    compressed_trie = combine_tlds_recursive(raw_trie)
    pattern = f"(?<tld>{compile_regex_recursive(compressed_trie)})"
    return raw_trie, compressed_trie, pattern


def _escape_csharp_verbatim_string(value: str) -> str:
    """Escape double quotes for embedding text inside a C# verbatim string literal."""
    return value.replace('"', '""')


def format_csharp_source(iana_pattern: str, anti_workaround_pattern: str) -> str:
    """Format the generated C# partial class containing separated IANA and anti-workaround patterns."""
    escaped_iana = _escape_csharp_verbatim_string(iana_pattern)
    escaped_anti = _escape_csharp_verbatim_string(anti_workaround_pattern)
    lines = [
        *CSHARP_LICENSE_HEADER.splitlines(),
        "",
        "// <auto-generated />",
        "",
        "#nullable enable",
        "",
        "namespace StreamActions.Core.Moderation;",
        "",
        "/// <summary>",
        "/// Contains generated regular expression patterns for IANA and anti-workaround TLD matching.",
        "/// </summary>",
        "public sealed partial class TldLinkFilter",
        "{",
        "    /// <summary>",
        "    /// Built-in comprehensive IANA TLD trie regex pattern generated from the IANA root zone database.",
        "    /// </summary>",
        "    public const string DefaultIanaTldPattern =",
        f'        @"{escaped_iana}";',
        "",
        "    /// <summary>",
        "    /// Built-in bounded anti-workaround leetspeak TLD trie regex pattern generated from non-IANA obfuscation variants.",
        "    /// </summary>",
        "    public const string AntiWorkaroundTldPattern =",
        f'        @"{escaped_anti}";',
        "}",
    ]
    return "\r\n".join(lines) + "\r\n"


def _write_verbose_artifacts(
    verbose_dir: Path,
    tlds: dict,
    itlds: dict,
    xntlds: Mapping[str, str],
    tlds_response: str,
) -> None:
    """Write intermediate trie, punycode mapping, and combined TLD list files for diagnostics."""
    verbose_dir.mkdir(parents=True, exist_ok=True)
    with open(verbose_dir / "tld_tree.json", "w", encoding="utf8") as tld_file:
        json.dump(tlds, tld_file)
    with open(verbose_dir / "tld_itree.json", "w", encoding="utf8") as tld_file:
        json.dump(itlds, tld_file)
    with open(verbose_dir / "xntlds.json", "w", encoding="utf8") as tld_file:
        json.dump(xntlds, tld_file)
    with open(verbose_dir / "tlds.txt", "w", encoding="utf8") as tld_file:
        lines = [tlds_response, *(xntlds[key] for key in sorted(xntlds))]
        tld_file.write("\n".join(lines))


def build_argument_parser() -> argparse.ArgumentParser:
    """Construct the command-line argument parser for the TLD regex generator."""
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "-v",
        action="store_true",
        help="Verbose (Creates syntax tree files and tld text file)",
    )
    parser.add_argument(
        "--out",
        default="tldregex.txt",
        help="Output file path for the generated regex or C# file (default: tldregex.txt)",
    )
    parser.add_argument(
        "--replacements",
        default=str(SCRIPT_DIR / "tlds-anti-workaround-replacements.txt"),
        help="Path to anti-workaround replacements file",
    )
    parser.add_argument(
        "--anti-workaround-tlds",
        default=str(SCRIPT_DIR / "tlds-anti-workaround-tlds.txt"),
        help="Path to anti-workaround TLDs file",
    )
    return parser


def main(
    argv: Sequence[str] | None = None,
    fetch_tlds: Callable[[], str] | None = None,
    verbose_dir: str | Path | None = None,
) -> int:
    """Run the TLD regex generator CLI and return a process exit code."""
    parser = build_argument_parser()
    args = parser.parse_args(argv)

    try:
        tlds_response = fetch_tlds() if fetch_tlds is not None else fetch_iana_tlds()
    except RuntimeError as ex:
        print(str(ex), file=sys.stderr)
        return 1

    iana_tlds, xntlds = parse_iana_tlds(tlds_response)
    tlds, itlds, iana_pattern = build_tld_regex(iana_tlds)

    replacements = load_replacements(args.replacements)
    anti_workaround_tlds = generate_anti_workaround_tlds(
        args.anti_workaround_tlds,
        replacements,
        iana_tlds=iana_tlds,
    )
    _, _, anti_workaround_pattern = build_tld_regex(anti_workaround_tlds)

    if args.v:
        target_verbose_dir = (
            Path(verbose_dir) if verbose_dir is not None else Path.cwd()
        )
        _write_verbose_artifacts(target_verbose_dir, tlds, itlds, xntlds, tlds_response)

    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    if out_path.suffix.lower() == ".cs":
        content = format_csharp_source(iana_pattern, anti_workaround_pattern)
    else:
        content = iana_pattern

    with open(out_path, "w", encoding="utf8", newline="") as out_file:
        out_file.write(content)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
