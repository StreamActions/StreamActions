"""Offline unit tests for check_coverage_gates.py."""

from __future__ import annotations

import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import check_coverage_gates as gates


def _write_cobertura(path: Path, sources: list[str], packages: list[tuple[str, list[tuple[str, list[str]]]]]) -> None:
    """Write a synthetic Cobertura XML report to path."""
    source_xml = "".join(f"<source>{source}</source>" for source in sources)
    package_parts: list[str] = []
    for package_name, classes in packages:
        class_parts: list[str] = []
        for idx, (filename, line_elements) in enumerate(classes):
            lines_xml = "".join(line_elements)
            class_parts.append(
                f'<class name="{package_name}.Type{idx}" filename="{filename}" '
                f'line-rate="0" branch-rate="0" complexity="1"><lines>{lines_xml}</lines></class>'
            )
        package_parts.append(
            f'<package name="{package_name}" line-rate="0" branch-rate="0" complexity="1">'
            f'<classes>{"".join(class_parts)}</classes></package>'
        )
    content = (
        '<?xml version="1.0" encoding="utf-8"?>'
        f"<coverage><sources>{source_xml}</sources><packages>{''.join(package_parts)}</packages></coverage>"
    )
    path.write_text(content, encoding="utf-8")


class CheckCoverageGatesTests(unittest.TestCase):
    """Verify Cobertura merging, exclusions, diff parsing, thresholds, and Markdown output."""

    def test_merge_multiple_reports_takes_max_line_and_branch_hits(self) -> None:
        """Merge overlapping reports by keeping max line hits and max covered branches."""
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            report_a = root / "a.coverage.cobertura.xml"
            report_b = root / "nested" / "b.coverage.cobertura.xml"
            report_b.parent.mkdir(parents=True)

            _write_cobertura(
                report_a,
                ["/repo/"],
                [
                    (
                        "StreamActions.Core",
                        [
                            (
                                "StreamActions.Core/Service.cs",
                                [
                                    '<line number="10" hits="0" branch="false" />',
                                    '<line number="11" hits="2" branch="true" condition-coverage="50% (1/2)" />',
                                    '<line number="12" hits="0" branch="false" />',
                                ],
                            )
                        ],
                    )
                ],
            )
            _write_cobertura(
                report_b,
                ["/repo/"],
                [
                    (
                        "StreamActions.Core",
                        [
                            (
                                r"StreamActions.Core\Service.cs",
                                [
                                    '<line number="10" hits="3" branch="false" />',
                                    '<line number="11" hits="1" branch="true" condition-coverage="100% (2/2)" />',
                                    '<line number="12" hits="0" branch="false" />',
                                ],
                            )
                        ],
                    )
                ],
            )

            files = gates.discover_cobertura_files(root)
            data = gates.parse_cobertura_files(files, repo_root="/repo")
            summaries = gates.summarize_assemblies(data)

            self.assertEqual(len(summaries), 1)
            self.assertEqual(summaries[0].name, "StreamActions.Core")
            self.assertEqual(summaries[0].lines_covered, 2)
            self.assertEqual(summaries[0].lines_total, 3)
            self.assertEqual(summaries[0].branches_covered, 2)
            self.assertEqual(summaries[0].branches_total, 2)
            self.assertEqual(data.by_file_line[("StreamActions.Core/Service.cs", 10)], 3)
            self.assertEqual(data.by_file_line[("StreamActions.Core/Service.cs", 11)], 2)
            self.assertEqual(data.by_file_line[("StreamActions.Core/Service.cs", 12)], 0)

    def test_exclusions_filter_test_assemblies_migrations_and_generated_files(self) -> None:
        """Exclude *.Tests assemblies, EF Core Migrations, and *.g.cs / *.razor.g.cs files."""
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            report = root / "coverage.cobertura.xml"
            _write_cobertura(
                report,
                ["C:\\repo\\"],
                [
                    (
                        "StreamActions.Common.Tests",
                        [
                            (
                                r"StreamActions.Common.Tests\UnitTests.cs",
                                ['<line number="5" hits="1" branch="false" />'],
                            )
                        ],
                    ),
                    (
                        "StreamActions.Database",
                        [
                            (
                                r"StreamActions.Database\Migrations\20260101_Init.cs",
                                ['<line number="10" hits="0" branch="false" />'],
                            ),
                            (
                                r"StreamActions.Database\Generated\Model.g.cs",
                                ['<line number="15" hits="0" branch="false" />'],
                            ),
                            (
                                r"StreamActions.Web\Pages\Home.razor.g.cs",
                                ['<line number="20" hits="0" branch="false" />'],
                            ),
                            (
                                r"StreamActions.Database\Store.cs",
                                ['<line number="30" hits="1" branch="false" />'],
                            ),
                        ],
                    ),
                ],
            )

            data = gates.parse_cobertura_files([report], repo_root=r"C:\repo")
            summaries = gates.summarize_assemblies(data)

            self.assertEqual([item.name for item in summaries], ["StreamActions.Database"])
            self.assertEqual(summaries[0].lines_covered, 1)
            self.assertEqual(summaries[0].lines_total, 1)
            self.assertEqual(list(data.by_file_line.keys()), [("StreamActions.Database/Store.cs", 30)])

    def test_exclusions_filter_obj_generated_files_from_aggregation_and_diff(self) -> None:
        """Exclude generated files under /obj/ from coverage aggregation and PR-diff gates."""
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            report = root / "coverage.cobertura.xml"
            _write_cobertura(
                report,
                ["C:\\repo\\"],
                [
                    (
                        "StreamActions.YouTube",
                        [
                            (
                                r"StreamActions.YouTube\obj\Debug\net10.0\Protos\StreamList.cs",
                                ['<line number="12" hits="0" branch="false" />'],
                            ),
                            (
                                r"StreamActions.YouTube\Client.cs",
                                ['<line number="20" hits="1" branch="false" />'],
                            ),
                        ],
                    ),
                ],
            )

            data = gates.parse_cobertura_files([report], repo_root=r"C:\repo")
            summaries = gates.summarize_assemblies(data)

            self.assertEqual([item.name for item in summaries], ["StreamActions.YouTube"])
            self.assertEqual(summaries[0].lines_covered, 1)
            self.assertEqual(summaries[0].lines_total, 1)
            self.assertEqual(list(data.by_file_line.keys()), [("StreamActions.YouTube/Client.cs", 20)])

        diff_cases = [
            "StreamActions.YouTube/obj/Debug/net10.0/Protos/StreamList.cs",
            "StreamActions.YouTube/OBJ/Release/net10.0/Protos/StreamList.cs",
            "obj/Debug/net10.0/Generated.cs",
        ]
        coverage_map = {
            ("StreamActions.YouTube/obj/Debug/net10.0/Protos/StreamList.cs", 12): 0,
            ("StreamActions.YouTube/OBJ/Release/net10.0/Protos/StreamList.cs", 12): 0,
            ("obj/Debug/net10.0/Generated.cs", 1): 0,
        }
        for path in diff_cases:
            with self.subTest(path=path):
                result = gates.compute_diff_coverage({path: {1, 12}}, coverage_map, 80.0)
                self.assertTrue(result.passed)
                self.assertEqual(result.covered, 0)
                self.assertEqual(result.total, 0)
                self.assertEqual(result.uncovered_lines, ())

    def test_normalize_repo_path_handles_windows_and_posix_sources(self) -> None:
        """Normalize absolute and source-relative paths consistently across platforms."""
        cases = [
            (
                "home/runner/work/Repo/Repo/StreamActions.Core/Foo.cs",
                ["/"],
                "/home/runner/work/Repo/Repo",
                "StreamActions.Core/Foo.cs",
            ),
            (
                r"Users\dev\Repo\StreamActions.Core\Foo.cs",
                ["C:\\"],
                r"C:\Users\dev\Repo",
                "StreamActions.Core/Foo.cs",
            ),
            (
                r"C:\Users\dev\Repo\StreamActions.Core\Foo.cs",
                [],
                r"c:\Users\dev\Repo",
                "StreamActions.Core/Foo.cs",
            ),
            (
                "StreamActions.Core/Bar.cs",
                ["/unrelated/"],
                "/repo",
                "StreamActions.Core/Bar.cs",
            ),
            (
                "https://raw.githubusercontent.com/StreamActions/StreamActions/e4302a756d160a8b1fbe5ec7338e4bd9a07598f3/StreamActions.Common/Util.cs",
                [],
                "/repo",
                "StreamActions.Common/Util.cs",
            ),
            (
                "https://raw.githubusercontent.com/org/repo/abcdef1234/My%20Dir/File.cs",
                [],
                None,
                "My Dir/File.cs",
            ),
        ]
        for filename, sources, repo_root, expected in cases:
            with self.subTest(filename=filename, repo_root=repo_root):
                self.assertEqual(gates._normalize_repo_path(filename, sources, repo_root), expected)

    def test_parse_unified_diff_added_lines_handles_hunks_deletions_and_plus_prefix_code(self) -> None:
        """Extract added/modified lines accurately, including lines starting with ++ or --."""
        diff_text = "\n".join(
            [
                "diff --git a/StreamActions.Core/Calc.cs b/StreamActions.Core/Calc.cs",
                "index 1111111..2222222 100644",
                "--- a/StreamActions.Core/Calc.cs",
                "+++ b/StreamActions.Core/Calc.cs",
                "@@ -5 +5,3 @@ public class Calc",
                "-var old = 0;",
                "+++counter;",
                "+var x = 1;",
                "+var y = 2;",
                "@@ -20,2 +22,0 @@ public class Calc",
                "-var removed1 = 1;",
                "-var removed2 = 2;",
                "diff --git a/StreamActions.Core/Deleted.cs b/StreamActions.Core/Deleted.cs",
                "deleted file mode 100644",
                "--- a/StreamActions.Core/Deleted.cs",
                "+++ /dev/null",
                "@@ -1,2 +0,0 @@",
                "-class Deleted {}",
                "-",
                "diff --git a/StreamActions.Core/Context.cs b/StreamActions.Core/Context.cs",
                "--- a/StreamActions.Core/Context.cs",
                "+++ b/StreamActions.Core/Context.cs",
                "@@ -10,3 +10,3 @@",
                " var keep = 1;",
                "-var before = 2;",
                "+var after = 3;",
                " var tail = 4;",
            ]
        )

        parsed = gates.parse_unified_diff_added_lines(diff_text)

        self.assertEqual(
            parsed,
            {
                "StreamActions.Core/Calc.cs": {5, 6, 7},
                "StreamActions.Core/Context.cs": {11},
            },
        )

    def test_diff_coverage_thresholds_and_zero_coverable_lines(self) -> None:
        """Enforce pass, fail, boundary, and zero-coverable-line PR-diff gate outcomes."""
        coverage_map = {
            ("A.cs", 1): 1,
            ("A.cs", 2): 1,
            ("A.cs", 3): 1,
            ("A.cs", 4): 1,
            ("A.cs", 5): 0,
        }
        cases = [
            ("exact_threshold_pass", {"A.cs": {1, 2, 3, 4, 5}}, 80.0, True, 4, 5, (("A.cs", 5),)),
            ("below_threshold_fail", {"A.cs": {1, 2, 3, 4, 5}}, 80.1, False, 4, 5, (("A.cs", 5),)),
            ("zero_coverable_lines_pass", {"A.cs": {99}}, 80.0, True, 0, 0, ()),
            (
                "excluded_diff_file_pass",
                {"StreamActions.Database/Migrations/001.cs": {1}},
                80.0,
                True,
                0,
                0,
                (),
            ),
        ]
        for label, added, min_pct, expected_pass, expected_cov, expected_tot, expected_uncov in cases:
            with self.subTest(case=label):
                result = gates.compute_diff_coverage(added, coverage_map, min_pct)
                self.assertEqual(result.passed, expected_pass)
                self.assertEqual(result.covered, expected_cov)
                self.assertEqual(result.total, expected_tot)
                self.assertEqual(result.uncovered_lines, expected_uncov)

    def test_cli_writes_markdown_summary_and_returns_expected_exit_codes(self) -> None:
        """Write Markdown table and PR-diff gate details to summary file and enforce exit codes."""
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            report = root / "StreamActions.Common.coverage.cobertura.xml"
            summary = root / "summary.md"
            summary.write_text("# Existing\n", encoding="utf-8")
            _write_cobertura(
                report,
                ["/repo/"],
                [
                    (
                        "StreamActions.Common",
                        [
                            (
                                "StreamActions.Common/Helper.cs",
                                [
                                    '<line number="1" hits="1" branch="false" />',
                                    '<line number="2" hits="0" branch="false" />',
                                ],
                            )
                        ],
                    )
                ],
            )

            failing_diff = "\n".join(
                [
                    "diff --git a/StreamActions.Common/Helper.cs b/StreamActions.Common/Helper.cs",
                    "--- a/StreamActions.Common/Helper.cs",
                    "+++ b/StreamActions.Common/Helper.cs",
                    "@@ -1,2 +1,2 @@",
                    "-old1",
                    "-old2",
                    "+new1",
                    "+new2",
                ]
            )
            with (
                patch.object(gates, "_run_git_diff", return_value=failing_diff),
                patch("sys.stdout", new_callable=io.StringIO) as stdout,
            ):
                exit_code = gates.main(
                    [
                        "--cobertura-dir",
                        str(root),
                        "--summary-file",
                        str(summary),
                        "--base-ref",
                        "origin/main",
                        "--pr-diff-min",
                        "80.0",
                        "--repo-root",
                        "/repo",
                    ]
                )

            self.assertEqual(exit_code, 1)
            output = stdout.getvalue()
            self.assertIn("| StreamActions.Common | 1/2 | 50.0% | 0/0 | N/A |", output)
            self.assertIn("| **Total** | **1/2** | **50.0%** | **0/0** | **N/A** |", output)
            self.assertIn("PR diff line coverage: **50.0%** (1/2 coverable lines, threshold >= 80.0%) - **failed**.", output)
            self.assertIn("`StreamActions.Common/Helper.cs:2`", output)
            summary_text = summary.read_text(encoding="utf-8")
            self.assertTrue(summary_text.startswith("# Existing\n\n## Code Coverage Gate Summary"))

            zero_diff = "\n".join(
                [
                    "diff --git a/StreamActions.Common/Helper.cs b/StreamActions.Common/Helper.cs",
                    "--- a/StreamActions.Common/Helper.cs",
                    "+++ b/StreamActions.Common/Helper.cs",
                    "@@ -99,0 +100,1 @@",
                    "+// comment only",
                ]
            )
            with (
                patch.object(gates, "_run_git_diff", return_value=zero_diff),
                patch("sys.stdout", new_callable=io.StringIO) as stdout_zero,
            ):
                exit_code_zero = gates.main(
                    [
                        "--cobertura-dir",
                        str(root),
                        "--base-ref",
                        "origin/main",
                        "--pr-diff-min",
                        "80.0",
                        "--repo-root",
                        "/repo",
                    ]
                )

            self.assertEqual(exit_code_zero, 0)
            self.assertIn("No coverable C# lines were modified in the diff.", stdout_zero.getvalue())

    def test_cli_returns_nonzero_when_no_cobertura_files_exist(self) -> None:
        """Fail cleanly with exit code 1 when no Cobertura XML reports are found."""
        with tempfile.TemporaryDirectory() as tmp, patch("sys.stderr", new_callable=io.StringIO) as stderr:
            exit_code = gates.main(["--cobertura-dir", tmp])
        self.assertEqual(exit_code, 1)
        self.assertIn("No *.cobertura.xml files found", stderr.getvalue())


if __name__ == "__main__":
    unittest.main()
