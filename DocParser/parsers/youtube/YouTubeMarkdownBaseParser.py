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

"""
Shared base class and Markdown helpers for YouTube and Google Identity documentation parsers.
"""

import re
import sys
from collections.abc import Iterator
from pathlib import Path
from typing import Any

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
_YOUTUBE_DIR = str(Path(__file__).resolve().parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)
if _YOUTUBE_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_DIR)

import BaseParser as _base_parser_module
from BaseParser import BaseParser


class YouTubeMarkdownBaseParser(BaseParser):
    """
    Base class for YouTube and Google Devsite Markdown (.md) documentation parsers.
    """

    _HEADING_RE = re.compile(
        r"^(#{1,6})\s+(.+?)(?:\s+\{(?::\s*)?#([a-zA-Z0-9_.-]+)\})?\s*$"
    )
    _FENCE_OPEN_RE = re.compile(r"^\s*(`{3,}|~{3,})(.*)$")
    _LINK_RE = re.compile(r"\[([^\]]+)\]\(([^)]+)\)")
    _TABLE_SEP_RE = re.compile(r"^\|[\s:|-]+\|?\s*$")
    _UNESCAPED_PIPE_RE = re.compile(r"(?<!\\)\|")

    @staticmethod
    def toMarkdownUrl(url: str) -> str:
        """
        Normalize a Google Devsite documentation URL to its corresponding .md URL.

        Strips any ``#fragment`` and trailing ``/``, then appends ``.md`` unless
        the path already ends with ``.md`` or ``.md.txt``.

        Args:
            url (str): The input documentation URL.

        Returns:
            str: The normalized Markdown URL.
        """
        base, _, _ = url.partition("#")
        base = base.rstrip("/")
        if not base.endswith((".md", ".md.txt")):
            base += ".md"
        return base

    def fetchUrl(self, url: str) -> str:
        """
        Normalize a Google Devsite URL to ``.md`` and fetch its printable text.

        Args:
            url (str): The URL to fetch.

        Returns:
            str: The printable response text.
        """
        return super().fetchUrl(self.toMarkdownUrl(url))

    def tryFetchUrl(self, url: str) -> str | None:
        """
        Optionally fetch a normalized Markdown URL without exiting on failure.

        Args:
            url (str): The URL to fetch.

        Returns:
            str | None: Printable response text on HTTP 200, or ``None`` on
                non-200 status codes or request errors.
        """
        normalized = self.toMarkdownUrl(url)
        try:
            resp = _base_parser_module.requests.get(
                normalized,
                headers={"User-Agent": "streamactions.doc.parser/1"},
            )
        except _base_parser_module.requests.RequestException:
            return None
        if resp.status_code != 200:
            return None
        return "".join(c for c in resp.text if c in self.printable)

    @classmethod
    def slugify(cls, title: str) -> str:
        """
        Generate a URL fragment anchor from a Markdown heading title.

        Args:
            title (str): The raw or stripped heading text.

        Returns:
            str: A ``#``-prefixed anchor slug, or an empty string if blank.
        """
        clean = cls.stripMarkdown(title).lower()
        clean = re.sub(r"[^a-z0-9\s_-]", "", clean)
        clean = re.sub(r"[\s]+", "-", clean.strip())
        return f"#{clean}" if clean else ""

    @classmethod
    def parseHeading(cls, line: str) -> tuple[int, str, str] | None:
        """
        Parse a single Markdown heading line into ``(level, title, slug)``.

        Args:
            line (str): A single line of Markdown text.

        Returns:
            tuple[int, str, str] | None: ``(level, title, slug)`` if the line
                is a heading, or ``None`` otherwise.
        """
        m = cls._HEADING_RE.match(line)
        if not m:
            return None
        level = len(m.group(1))
        title = cls.stripMarkdown(m.group(2))
        slug = f"#{m.group(3)}" if m.group(3) else cls.slugify(title)
        return (level, title, slug)

    @classmethod
    def _matchFenceOpen(cls, line: str) -> tuple[str, int, str] | None:
        """
        Check whether a line opens a fenced code block.

        Args:
            line (str): The current line of Markdown text.

        Returns:
            tuple[str, int, str] | None: ``(fence_char, fence_len, lang)`` if the
                line opens a fenced code block, or ``None`` otherwise.
        """
        match = cls._FENCE_OPEN_RE.match(line)
        if not match:
            return None
        fence = match.group(1)
        fence_char = fence[0]
        info = match.group(2).strip()
        if fence_char == "`" and "`" in info:
            return None
        return (fence_char, len(fence), info.lower())

    @classmethod
    def _matchFenceClose(cls, line: str, fence_char: str, fence_len: int) -> bool:
        """
        Check whether a line closes an open fenced code block.

        Args:
            line (str): The current line of Markdown text.
            fence_char (str): The opening fence character (`` ` `` or ``~``).
            fence_len (int): The opening fence character count.

        Returns:
            bool: ``True`` if the line closes the active code fence.
        """
        stripped = line.lstrip()
        if not stripped.startswith(fence_char * fence_len):
            return False
        rest = stripped.rstrip()
        return len(rest) >= fence_len and set(rest) == {fence_char}

    @classmethod
    def iterHeadings(
        cls,
        md: str,
        levels: tuple[int, ...] | None = None,
    ) -> Iterator[dict[str, Any]]:
        """
        Iterate over Markdown headings outside fenced code blocks.

        Args:
            md (str): The Markdown document text.
            levels (tuple[int, ...] | None): Optional heading levels to include.

        Yields:
            dict[str, Any]: Dictionaries with ``level``, ``title``, ``slug``,
                and ``line_index`` keys.
        """
        in_code = False
        fence_char = ""
        fence_len = 0

        for idx, line in enumerate(md.splitlines()):
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    continue
                parsed = cls.parseHeading(line)
                if parsed is not None:
                    h_level, title, slug = parsed
                    if levels is None or h_level in levels:
                        yield {
                            "level": h_level,
                            "title": title,
                            "slug": slug,
                            "line_index": idx,
                        }
            elif cls._matchFenceClose(line, fence_char, fence_len):
                in_code = False
                fence_char = ""
                fence_len = 0

    @classmethod
    def splitSections(cls, md: str, level: int = 2) -> list[dict[str, Any]]:
        """
        Split Markdown text into sections at the given heading level.

        Args:
            md (str): The Markdown document text.
            level (int): The heading level to split on.

        Returns:
            list[dict[str, Any]]: Section dictionaries with ``level``,
                ``title``, ``slug``, and ``body`` keys.
        """
        return cls.splitSectionsMulti(md, levels=(level,), stop_at_higher=True)

    @classmethod
    def splitSectionsMulti(
        cls,
        md: str,
        levels: tuple[int, ...] = (2, 3),
        stop_at_higher: bool = True,
    ) -> list[dict[str, Any]]:
        """
        Split Markdown text into sections at any heading in ``levels``,
        ignoring headings inside fenced code blocks.

        Args:
            md (str): The Markdown document text.
            levels (tuple[int, ...]): Heading levels that start new sections.
            stop_at_higher (bool): Whether headings above ``min(levels)`` close
                the current section.

        Returns:
            list[dict[str, Any]]: Section dictionaries with ``level``,
                ``title``, ``slug``, and ``body`` keys.
        """
        sections: list[dict[str, Any]] = []
        current: dict[str, Any] | None = None
        body_lines: list[str] = []
        in_code = False
        fence_char = ""
        fence_len = 0
        min_level = min(levels)

        for line in md.splitlines():
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    if current is not None:
                        body_lines.append(line)
                    continue

                parsed = cls.parseHeading(line)
                if parsed is not None:
                    h_level, title, slug = parsed
                    if h_level in levels:
                        if current is not None:
                            current["body"] = "\n".join(body_lines).strip()
                            sections.append(current)
                        current = {
                            "level": h_level,
                            "title": title,
                            "slug": slug,
                            "body": "",
                        }
                        body_lines = []
                        continue
                    if stop_at_higher and h_level < min_level and current is not None:
                        current["body"] = "\n".join(body_lines).strip()
                        sections.append(current)
                        current = None
                        body_lines = []
                        continue
            else:
                if cls._matchFenceClose(line, fence_char, fence_len):
                    in_code = False
                    fence_char = ""
                    fence_len = 0
                if current is not None:
                    body_lines.append(line)
                continue

            if current is not None:
                body_lines.append(line)

        if current is not None:
            current["body"] = "\n".join(body_lines).strip()
            sections.append(current)

        return sections

    @classmethod
    def stripMarkdown(cls, text: str) -> str:
        """
        Strip inline Markdown formatting and normalize whitespace.

        Args:
            text (str): Input text containing inline Markdown.

        Returns:
            str: Cleaned plain text with normalized single-space separation.
        """
        s = re.sub(r"<br\s*/?>", " ", text, flags=re.IGNORECASE)
        s = cls._LINK_RE.sub(r"\1", s)
        s = s.replace("**", "").replace("__", "").replace("`", "")
        s = s.replace("\\_", "_")
        s = re.sub(r"(?<!\w)\*([^*]+)\*(?!\w)", r"\1", s)
        s = re.sub(r"(?<!\w)_([^_]+)_(?!\w)", r"\1", s)
        return " ".join(s.split()).strip()

    @classmethod
    def stripCodeBlocks(cls, text: str) -> str:
        """
        Remove fenced code blocks from Markdown text.

        Args:
            text (str): The Markdown text to clean.

        Returns:
            str: Text with all fenced code blocks removed.
        """
        kept: list[str] = []
        in_code = False
        fence_char = ""
        fence_len = 0

        for line in text.splitlines():
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    continue
                kept.append(line)
            elif cls._matchFenceClose(line, fence_char, fence_len):
                in_code = False
                fence_char = ""
                fence_len = 0

        return "\n".join(kept).strip()

    @classmethod
    def extractCodeBlocks(cls, text: str) -> list[tuple[str, str]]:
        """
        Extract fenced code blocks outside nested fences as ``(language, content)`` tuples.

        Args:
            text (str): Markdown text containing fenced code blocks.

        Returns:
            list[tuple[str, str]]: Extracted ``(language, content)`` pairs.
        """
        blocks: list[tuple[str, str]] = []
        in_code = False
        fence_char = ""
        fence_len = 0
        lang = ""
        lines: list[str] = []

        for line in text.splitlines():
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, lang = fence_open
                    lines = []
            elif cls._matchFenceClose(line, fence_char, fence_len):
                in_code = False
                blocks.append((lang, "\n".join(lines).strip()))
                fence_char = ""
                fence_len = 0
                lang = ""
                lines = []
            else:
                lines.append(line)

        return blocks

    @classmethod
    def splitTableRow(cls, line: str) -> list[str]:
        """
        Split a GFM Markdown table row into trimmed cell strings.

        Args:
            line (str): A single pipe-delimited table row.

        Returns:
            list[str]: Trimmed cell strings.
        """
        s = line.strip()
        s = s.removeprefix("|")
        if s.endswith("|") and not s.endswith("\\|"):
            s = s[:-1]
        return [
            cell.replace("\\|", "|").strip() for cell in cls._UNESCAPED_PIPE_RE.split(s)
        ]

    @classmethod
    def extractRawTables(
        cls,
        text: str,
        strip_cells: bool = True,
    ) -> list[dict[str, Any]]:
        """
        Extract all GFM Markdown tables outside fenced code blocks as raw header and row lists.

        Args:
            text (str): The Markdown text to inspect.
            strip_cells (bool): Whether to strip inline Markdown from table cells.

        Returns:
            list[dict[str, Any]]: Table dictionaries containing ``headers``
                (``list[str]``) and ``rows`` (``list[list[str]]``).
        """
        tables: list[dict[str, Any]] = []
        lines = text.splitlines()
        i = 0
        in_code = False
        fence_char = ""
        fence_len = 0

        while i < len(lines):
            line = lines[i]
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    i += 1
                    continue
            else:
                if cls._matchFenceClose(line, fence_char, fence_len):
                    in_code = False
                    fence_char = ""
                    fence_len = 0
                i += 1
                continue

            if line.lstrip().startswith("|") and i + 1 < len(lines):
                sep_line = lines[i + 1].strip()
                if (
                    sep_line.startswith("|")
                    and "-" in sep_line
                    and cls._TABLE_SEP_RE.match(sep_line)
                ):
                    raw_headers = cls.splitTableRow(line)
                    headers = (
                        [cls.stripMarkdown(c) for c in raw_headers]
                        if strip_cells
                        else raw_headers
                    )
                    rows: list[list[str]] = []
                    i += 2
                    while i < len(lines) and lines[i].lstrip().startswith("|"):
                        raw_cells = cls.splitTableRow(lines[i])
                        cells = (
                            [cls.stripMarkdown(c) for c in raw_cells]
                            if strip_cells
                            else raw_cells
                        )
                        if cells:
                            rows.append(cells)
                        i += 1
                    tables.append({"headers": headers, "rows": rows})
                    continue
            i += 1

        return tables

    @classmethod
    def parseMarkdownTables(cls, text: str) -> list[list[dict[str, str]]]:
        """
        Parse all GFM Markdown tables in ``text`` into lists of row dicts keyed by header name.

        Args:
            text (str): The Markdown text containing GFM tables.

        Returns:
            list[list[dict[str, str]]]: Parsed tables, each a list of row dictionaries.
        """
        parsed_tables: list[list[dict[str, str]]] = []
        for table in cls.extractRawTables(text, strip_cells=True):
            headers: list[str] = table["headers"]
            rows: list[dict[str, str]] = []
            for cells in table["rows"]:
                row: dict[str, str] = {}
                for idx, header in enumerate(headers):
                    row[header] = cells[idx] if idx < len(cells) else ""
                rows.append(row)
            parsed_tables.append(rows)
        return parsed_tables
