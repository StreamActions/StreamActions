---
trigger: glob
globs: "**/*.py, **/pyproject.toml, **/uv.lock"
---

# Python / uv Standards

## Execution
- Always run Python through `uv` from the repository root with `--project`, for example `uv run --project DocParser DocParser/parsers/twitch/TwitchReferenceParser.py --url <url>`. Standard-library modules run the same way (`uv run --project <Folder> python -m unittest ...`). Never call `python` or `pip` directly, and never activate a virtual environment
- `uv` always runs outside the sandbox (see `05-sandbox-execution.md`). `uv run` and `uv sync` are auto-approved in the synced allowlist; `uv add`, `uv remove`, and `uv lock` prompt the operator and must be skipped in unattended runs
- Manage dependencies only with `uv add --project <folder> <package>` or `uv remove --project <folder> <package>`, so that `pyproject.toml` and `uv.lock` change together. Never hand-edit `uv.lock`. CI runs `uv sync --locked`, so a stale lock fails the workflow
- Keep `requires-python = ">=3.13"`. `.py` files use the `.py` section of `StreamActions.sln.licenseheader`
- Add Python docstrings (pyDoc) for all modules, classes, functions, and methods, including non-public/internal (`_name`, `__name`) helpers

## Doc parsers (`/DocParser`)
- `DocParser/parsers/BaseParser.py` must remain 100% website-agnostic (providing `fetchUrl(url)` for multi-page parsers and `parseFromUrl(url, out)`). Platform-specific parsers live in `DocParser/parsers/<platform>/<Name>Parser.py` (e.g., `DocParser/parsers/twitch/`, `DocParser/parsers/youtube/`, `DocParser/parsers/discord/`), subclass `BaseParser` (or a platform base like `TwitchMarkdownBaseParser`), implement `parse(data) -> dict`, and call `main()` when run as a script
- The output contract is consumed by `.github/workflows/update-issues.yml`. Never rename these keys:
  `{"toc": {"<Category>": [{"endpoint": "<Friendly Name>", "description"?: "..."}]}, "endpoints": {"<Friendly Name>": {"slug": "#fragment-or-relative-path", ...}}}`
- Diff output keys entries under `endpoints` and marks changes with `_operation`. Keep the existing diff semantics of `BaseParser`
- The parser path relative to `DocParser/parsers/` (without `.py`) must equal the `parser` argument of `[DocParser("friendlyName", issueNumber, "url", "<platform>/ParserName")]` in C#. `DocParserFinder.py` matches that exact attribute shape with a regex, so do not change the attribute's argument order or quoting
- On a non-200 HTTP response, exit with status 1 and write `<out>.stderr.txt`. The workflow reads that file, so preserve this behavior
- Write JSON as UTF-8 with `json.dump`. Indent only with `--pretty` or `--diffpretty`. Write to stdout when `--out` or `--diffout` is omitted
- Strip non-printable characters with `BaseParser.printable` before parsing. Keep the `streamactions.doc.parser/1` User-Agent
- When agents use the parsers for research, either omit `--out` (stdout) or write only under `.agents/scratch/docparser/`

## Tests (`unittest`)
- Python tests use the standard-library `unittest` only (no `pytest`). Suites live in `<Folder>/tests/test_*.py` with a `tests/__init__.py`, as in `DependencyUpdater/tests/`. `/DocParser` and `/TldRegexUpdater` follow the same layout when they add tests
- Run from the repository root: `uv run --project <Folder> python -m unittest discover -s <Folder>/tests -t <Folder>`
- Tests are offline and isolated: patch network, `subprocess`, and filesystem side effects with `unittest.mock.patch` scoped to the test, use `tempfile.TemporaryDirectory` for file I/O, and use `self.subTest()` for boundary tables

## Dependency updater (`/DependencyUpdater`)
- `DependencyUpdater/DependencyUpdater.py` is the CLI entry point used by `.github/workflows/update-dependencies.yml`. Ecosystem modules live in `DependencyUpdater/updaters/<Ecosystem>Updater.py` (`DotNetUpdater`, `PythonUpdater`, `DockerUpdater`, `GitHubActionsUpdater`) and subclass `updaters/BaseUpdater.py`
- Tests mock every external CLI and network call; never perform a real update from a test

## Agent helper scripts (`.agents/skills/*/scripts/`)
- Standalone PEP 723 scripts that use only the standard library, run with `uv run --script <path>`. They have no `pyproject.toml`/`uv.lock`, and the `.agents` license-header exemption applies. Docstrings are still required

## TLD regex generator (`/TldRegexUpdater`)
- The source is `https://data.iana.org/TLD/tlds-alpha-by-domain.txt`. The output is a single named group `(?<tld>...)` written to `tldregex.txt`
- Generated regexes must stay backtracking-safe:
	- Only use non-capturing groups `(?:...)`, alternation factored as a prefix trie, and character classes (with ranges) for single-character branches
	- Never emit quantifiers (`*`, `+`, `?` used as a quantifier, `{n,m}`) inside the generated group
	- Escape `( ) . \ [ ]`
- Include IDN TLDs in both punycode (`xn--`) and Unicode form (`idna.decode`)
- Generated files (`tldregex.txt`, and with `-v`: `tld_tree.json`, `tld_itree.json`, `xntlds.json`, `tlds.txt`) are build outputs. Never commit them

