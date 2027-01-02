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

"""Unit tests verifying TldRegexUpdater generation, separation, escaping, and CLI modes."""

from __future__ import annotations

import io
import json
import random
import re
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import TldRegexUpdater as updater

SAMPLE_IANA_RESPONSE = (
    "# Version 2026010100, Last Updated Wed Jan 01 00:00:00 2026 UTC\n"
    "\n"
    "COM\n"
    "ORG\n"
    "NET\n"
    "INFO\n"
    "LY\n"
    "CO\n"
    "BE\n"
    "OM\n"
    "ET\n"
    "CM\n"
    "IN\n"
    "IO\n"
    "NF\n"
    "NO\n"
    "FO\n"
    "DEV\n"
    "XN--P1AI\n"
    "XN--C1AVG"
)

REPO_DIR = Path(__file__).resolve().parent.parent
REPLACEMENTS_FILE = REPO_DIR / "tlds-anti-workaround-replacements.txt"
ANTI_WORKAROUND_TLDS_FILE = REPO_DIR / "tlds-anti-workaround-tlds.txt"


def _to_python_regex(test_case: unittest.TestCase, pattern: str) -> str:
    """Convert the generated .NET named group prefix to Python regex syntax for validation."""
    test_case.assertTrue(
        pattern.startswith("(?<tld>"), f"Expected (?<tld> prefix in {pattern!r}."
    )
    return f"(?P<tld>{pattern[len('(?<tld>') :]}"


def _assert_non_backtracking_safe(test_case: unittest.TestCase, pattern: str) -> None:
    """Assert that a pattern uses no quantifiers, lookarounds, or backreferences."""
    in_char_class = False
    index = 0
    length = len(pattern)
    while index < length:
        ch = pattern[index]
        if ch == "\\":
            test_case.assertLess(
                index + 1, length, "Dangling backslash in generated regex."
            )
            next_ch = pattern[index + 1]
            if not in_char_class:
                test_case.assertFalse(
                    next_ch.isdigit(),
                    f"Backreference \\{next_ch} is not allowed in {pattern!r}.",
                )
            index += 2
            continue
        if in_char_class:
            if ch == "]":
                in_char_class = False
            index += 1
            continue
        if ch == "[":
            in_char_class = True
            index += 1
            continue
        test_case.assertNotIn(
            ch, {"*", "+", "{", "}"}, f"Quantifier {ch!r} found in {pattern!r}."
        )
        if ch == "?":
            is_non_capturing = index > 0 and pattern[index - 1 : index + 2] == "(?:"
            is_named_tld = index > 0 and pattern[index - 1 : index + 6] == "(?<tld>"
            test_case.assertTrue(
                is_non_capturing or is_named_tld,
                f"Disallowed '?' construct at index {index} in {pattern!r}.",
            )
        index += 1
    test_case.assertFalse(in_char_class, "Unclosed character class in generated regex.")


class TldRegexUpdaterTests(unittest.TestCase):
    """Test suite for pure IANA parsing, anti-workaround separation, escaping, and output."""

    def test_parse_iana_tlds_skips_comments_and_decodes_punycode(self) -> None:
        """Comments and blank lines are skipped, and xn-- TLDs include Unicode decoded forms."""
        tlds, xntlds = updater.parse_iana_tlds(SAMPLE_IANA_RESPONSE)

        self.assertNotIn(
            "# version 2026010100, last updated wed jan 01 00:00:00 2026 utc", tlds
        )
        self.assertEqual(xntlds["xn--p1ai"], "рф")
        self.assertEqual(xntlds["xn--c1avg"], "орг")
        for expected in ("com", "dev", "xn--p1ai", "рф", "xn--c1avg", "орг"):
            with self.subTest(expected=expected):
                self.assertIn(expected, tlds)

    def test_pure_iana_pattern_matches_exact_tlds_and_url_boundaries(self) -> None:
        """Pure IANA pattern matches ASCII, punycode, and Unicode TLDs case-insensitively."""
        tlds, _ = updater.parse_iana_tlds(SAMPLE_IANA_RESPONSE)
        _, _, pattern = updater.build_tld_regex(tlds)
        _assert_non_backtracking_safe(self, pattern)

        python_pattern = _to_python_regex(self, pattern)
        exact_regex = re.compile(rf"^{python_pattern}$", re.IGNORECASE)
        for tld in tlds:
            with self.subTest(tld=tld):
                self.assertIsNotNone(exact_regex.fullmatch(tld))
                self.assertIsNotNone(exact_regex.fullmatch(tld.upper()))

        for rejected in (
            "c0m",
            "n3t",
            "1nf0",
            "0rg",
            "b3",
            "c0",
            "0m",
            "3t",
            "nf0",
            "1y",
            "invalid",
        ):
            with self.subTest(rejected=rejected):
                self.assertIsNone(exact_regex.fullmatch(rejected))

        boundary_regex = re.compile(
            rf"[a-z0-9-]+\.{python_pattern}(?=$|[.),:/])", re.IGNORECASE
        )
        for sample in (
            "example.COM",
            "example.com.",
            "example.com)",
            "example.com,",
            "example.com:8080",
            "example.com/path",
            "example.рф/test",
            "example.xn--p1ai:443",
        ):
            with self.subTest(sample=sample):
                self.assertIsNotNone(boundary_regex.search(sample))

    def test_anti_workaround_variants_are_separated_and_strictly_filtered(self) -> None:
        """Anti-workaround pattern excludes 1-char, pure-digit, and pure IANA duplicates."""
        iana_tlds, _ = updater.parse_iana_tlds(SAMPLE_IANA_RESPONSE)
        replacements = updater.load_replacements(REPLACEMENTS_FILE)
        variants = updater.generate_anti_workaround_tlds(
            ANTI_WORKAROUND_TLDS_FILE,
            replacements,
            iana_tlds=iana_tlds,
        )

        self.assertTrue(variants)
        for variant in variants:
            with self.subTest(variant=variant):
                self.assertGreaterEqual(len(variant), 2)
                self.assertTrue(any(ch.isalpha() for ch in variant))
                self.assertNotIn(variant, iana_tlds)

        self.assertNotIn("10", variants)
        for expected in (
            "c0m",
            "n3t",
            "1nf0",
            "0rg",
            "b3",
            "c0",
            "0m",
            "3t",
            "nf0",
            "1y",
        ):
            with self.subTest(expected=expected):
                self.assertIn(expected, variants)

        _, _, anti_pattern = updater.build_tld_regex(variants)
        _assert_non_backtracking_safe(self, anti_pattern)
        anti_regex = re.compile(
            rf"^{_to_python_regex(self, anti_pattern)}$", re.IGNORECASE
        )

        for expected in (
            "c0m",
            "n3t",
            "1nf0",
            "0rg",
            "b3",
            "c0",
            "0m",
            "3t",
            "nf0",
            "1y",
        ):
            with self.subTest(match=expected):
                self.assertIsNotNone(anti_regex.fullmatch(expected))
                self.assertIsNotNone(anti_regex.fullmatch(expected.upper()))

        for excluded in (*iana_tlds, "", "m", "0", "1", "y", "10"):
            with self.subTest(excluded=excluded):
                self.assertIsNone(anti_regex.fullmatch(excluded))

    def test_generate_anti_workaround_tlds_custom_files_and_min_length(self) -> None:
        """Custom replacement and seed files honor min_length and IANA exclusion."""
        with tempfile.TemporaryDirectory() as tmp_dir:
            tmp_path = Path(tmp_dir)
            repl_path = tmp_path / "repl.txt"
            tlds_path = tmp_path / "tlds.txt"
            repl_path.write_text("# comment\nO! 0\nA! 4\n", encoding="utf8")
            tlds_path.write_text("# comment\nOA\n", encoding="utf8")

            replacements = updater.load_replacements(repl_path)
            variants = updater.generate_anti_workaround_tlds(
                tlds_path,
                replacements,
                iana_tlds={"oa"},
                min_length=2,
            )

        self.assertEqual(variants, ["0a", "o4"])

    def test_output_is_deterministic_across_input_orders(self) -> None:
        """Shuffled or reversed TLD input orders produce identical regex patterns."""
        iana_tlds, _ = updater.parse_iana_tlds(SAMPLE_IANA_RESPONSE)
        _, _, baseline = updater.build_tld_regex(iana_tlds)

        rng = random.Random(42)
        shuffled = list(iana_tlds)
        rng.shuffle(shuffled)
        _, _, from_shuffled = updater.build_tld_regex(shuffled)
        _, _, from_reversed = updater.build_tld_regex(reversed(iana_tlds))

        self.assertEqual(from_shuffled, baseline)
        self.assertEqual(from_reversed, baseline)

    def test_combine_singles_sorts_deduplicates_and_compacts_ranges(self) -> None:
        """Single-character branches are sorted, deduplicated, and compacted predictably."""
        self.assertEqual(updater.combine_singles(["c", "a", "b", "a"]), ["a-c"])
        self.assertEqual(updater.combine_singles(["b", "a"]), ["a", "b"])
        self.assertEqual(updater.combine_singles(["-", "z"]), [r"\-", "z"])
        self.assertEqual(updater.combine_singles(["[", "\\", "]"]), [r"\[-\]"])

    def test_escape_and_regex_metacharacters_are_matched_literally(self) -> None:
        """All regex metacharacters are escaped in escape() and in compiled regexes."""
        metacharacters = r"().\[]^$*+?{}|"
        escaped = updater.escape(metacharacters)
        self.assertEqual(escaped, "".join(f"\\{ch}" for ch in metacharacters))
        self.assertEqual(updater.escape("xn--"), "xn--")

        literal_tlds = [
            "a.b",
            "a(b",
            "a)b",
            "a[b",
            "a]b",
            "a\\b",
            "a^b",
            "a$b",
            "a*b",
            "a+b",
            "a?b",
            "a{b",
            "a}b",
            "a|b",
            "a-b",
        ]
        _, _, pattern = updater.build_tld_regex(literal_tlds)
        _assert_non_backtracking_safe(self, pattern)
        compiled = re.compile(rf"^{_to_python_regex(self, pattern)}$")

        for literal in literal_tlds:
            with self.subTest(literal=literal):
                self.assertIsNotNone(compiled.fullmatch(literal))
        self.assertIsNone(compiled.fullmatch("axb"))
        self.assertIsNone(compiled.fullmatch("ab"))
        self.assertIsNone(compiled.fullmatch("aab"))

    def test_format_csharp_source_includes_header_constants_and_crlf(self) -> None:
        """Generated C# source matches license header, constants, escaping, and CRLF endings."""
        iana_pattern = "(?<tld>(?:com|dev))"
        anti_pattern = '(?<tld>(?:c0m|a"b))'
        source = updater.format_csharp_source(iana_pattern, anti_pattern)

        self.assertTrue(
            source.startswith(updater.CSHARP_LICENSE_HEADER.replace("\n", "\r\n"))
        )
        self.assertNotIn("\r\r\n", source)
        self.assertEqual(source.replace("\r\n", "").find("\n"), -1)
        self.assertTrue(source.endswith("\r\n"))
        self.assertIn("// <auto-generated />\r\n", source)
        self.assertIn("#nullable enable\r\n", source)
        self.assertIn("namespace StreamActions.Core.Moderation;\r\n", source)
        self.assertIn("public sealed partial class TldLinkFilter\r\n", source)
        self.assertIn("/// <summary>", source)
        self.assertIn(
            f'public const string DefaultIanaTldPattern =\r\n        @"{iana_pattern}";\r\n',
            source,
        )
        self.assertIn(
            'public const string AntiWorkaroundTldPattern =\r\n        @"(?<tld>(?:c0m|a""b))";\r\n',
            source,
        )

    def test_main_writes_txt_and_csharp_and_verbose_artifacts(self) -> None:
        """CLI main() emits raw IANA .txt, dual-constant .cs, and -v artifacts offline."""
        with tempfile.TemporaryDirectory() as tmp_dir:
            tmp_path = Path(tmp_dir)
            txt_out = tmp_path / "tldregex.txt"
            cs_out = tmp_path / "out" / "GeneratedTldRegex.g.cs"
            verbose_dir = tmp_path / "verbose"

            txt_exit = updater.main(
                ["--out", str(txt_out)],
                fetch_tlds=lambda: SAMPLE_IANA_RESPONSE,
            )
            self.assertEqual(txt_exit, 0)
            txt_pattern = txt_out.read_text(encoding="utf8")
            self.assertTrue(txt_pattern.startswith("(?<tld>"))
            py_txt_pattern = _to_python_regex(self, txt_pattern)
            self.assertIsNone(re.fullmatch(py_txt_pattern, "c0m", re.IGNORECASE))
            self.assertIsNotNone(re.fullmatch(py_txt_pattern, "com", re.IGNORECASE))
            self.assertIsNotNone(re.fullmatch(py_txt_pattern, "рф", re.IGNORECASE))

            cs_exit = updater.main(
                ["-v", "--out", str(cs_out)],
                fetch_tlds=lambda: SAMPLE_IANA_RESPONSE,
                verbose_dir=verbose_dir,
            )
            self.assertEqual(cs_exit, 0)
            cs_bytes = cs_out.read_bytes()
            self.assertNotIn(b"\r\r\n", cs_bytes)
            cs_text = cs_bytes.decode("utf8")
            self.assertIn("DefaultIanaTldPattern", cs_text)
            self.assertIn("AntiWorkaroundTldPattern", cs_text)

            for name in ("tld_tree.json", "tld_itree.json", "xntlds.json", "tlds.txt"):
                with self.subTest(artifact=name):
                    self.assertTrue((verbose_dir / name).is_file())

            xntlds = json.loads(
                (verbose_dir / "xntlds.json").read_text(encoding="utf8")
            )
            self.assertEqual(xntlds["xn--p1ai"], "рф")

    def test_fetch_iana_tlds_uses_session_and_handles_http_errors(self) -> None:
        """fetch_iana_tlds reuses requests.Session with the expected User-Agent and fails cleanly."""
        ok_response = mock.Mock(status_code=200, text="COM\n")
        session_instance = mock.Mock()
        session_instance.get.return_value = ok_response
        session_ctx = mock.MagicMock()
        session_ctx.__enter__.return_value = session_instance
        session_ctx.__exit__.return_value = False

        with mock.patch.object(
            updater.requests, "Session", return_value=session_ctx
        ) as session_cls:
            text = updater.fetch_iana_tlds()

        self.assertEqual(text, "COM\n")
        session_cls.assert_called_once()
        session_instance.get.assert_called_once_with(
            updater.IANA_TLDS_URL,
            headers={"User-Agent": updater.USER_AGENT},
            timeout=30,
        )

        fail_response = mock.Mock(status_code=503, text="")
        fail_session = mock.Mock()
        fail_session.get.return_value = fail_response
        with self.assertRaises(RuntimeError):
            updater.fetch_iana_tlds(session=fail_session)

        stderr_buffer = io.StringIO()
        with (
            mock.patch.object(
                updater, "fetch_iana_tlds", side_effect=RuntimeError("HTTP 503")
            ),
            mock.patch("sys.stderr", stderr_buffer),
        ):
            exit_code = updater.main([])

        self.assertEqual(exit_code, 1)
        self.assertIn("HTTP 503", stderr_buffer.getvalue())


if __name__ == "__main__":
    unittest.main()
