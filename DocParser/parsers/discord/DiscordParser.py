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
Unified parser for Discord Mintlify Markdown (.md) developer documentation pages.
"""

import re
import sys
from pathlib import Path
from typing import Any

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
_DISCORD_DIR = str(Path(__file__).resolve().parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)
if _DISCORD_DIR not in sys.path:
    sys.path.insert(0, _DISCORD_DIR)

from BaseParser import BaseParser


class DiscordParser(BaseParser):
    """
    Unified parser for Discord Mintlify Markdown (``.md``) documentation pages,
    covering REST endpoints, Gateway events, OAuth2, permissions, rate limits,
    opcodes, and general reference pages.
    """

    _LEGACY_PREFIX = "https://discord.com/developers/docs"
    _CANONICAL_PREFIX = "https://docs.discord.com/developers"
    _HEADING_RE = re.compile(
        r"^(#{1,6})\s+(.+?)(?:\s+\{(?::\s*)?#([a-zA-Z0-9_.-]+)\})?\s*$"
    )
    _FENCE_OPEN_RE = re.compile(r"^\s*(`{3,}|~{3,})(.*)$")
    _LINK_RE = re.compile(r"\[([^\]]+)\]\(([^)]+)\)")
    _TABLE_SEP_RE = re.compile(r"^\|[\s:|-]+\|?\s*$")
    _UNESCAPED_PIPE_RE = re.compile(r"(?<!\\)\|")
    _SINGLE_ROUTE_RE = re.compile(
        r"^`?(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+(/.*?)`?$"
    )
    _METHOD_ONLY_RE = re.compile(r"^`?(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)`?$")
    _DOC_INDEX_RE = re.compile(
        r"^>\s*##\s+Documentation Index\s*$",
        re.IGNORECASE,
    )

    @classmethod
    def toMarkdownUrl(cls, url: str) -> str:
        """
        Normalize a Discord documentation URL to its canonical Mintlify ``.md`` URL.

        Strips any ``#fragment`` and trailing ``/``, maps legacy
        ``https://discord.com/developers/docs/`` URLs to
        ``https://docs.discord.com/developers/``, and appends ``.md`` unless the
        path already ends with ``.md``.

        Args:
            url (str): The input Discord documentation URL.

        Returns:
            str: The normalized canonical Markdown URL.
        """
        base, _, _ = url.strip().partition("#")
        base = base.rstrip("/")
        if base == cls._LEGACY_PREFIX or base.startswith(cls._LEGACY_PREFIX + "/"):
            base = cls._CANONICAL_PREFIX + base[len(cls._LEGACY_PREFIX) :]
        if base and not base.endswith(".md"):
            base += ".md"
        return base

    def fetchUrl(self, url: str) -> str:
        """
        Normalize a Discord documentation URL to ``.md`` and fetch its printable text.

        Args:
            url (str): The URL to fetch.

        Returns:
            str: The printable response text.
        """
        return super().fetchUrl(self.toMarkdownUrl(url))

    def parseFromUrl(self, url: str, out: str | None = None) -> dict:
        """
        Normalize a Discord documentation URL to canonical ``.md`` and parse it.

        Args:
            url (str): The Discord documentation URL.
            out (str, optional): Output path used for error logging on non-200 responses.

        Returns:
            dict: The parsed documentation dictionary containing ``toc`` and ``endpoints``.
        """
        return super().parseFromUrl(self.toMarkdownUrl(url), out)

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a Discord Mintlify Markdown page into ``toc`` and ``endpoints``.

        Args:
            data (str): The Markdown content of the Discord documentation page.

        Returns:
            dict[str, Any]: Dictionary following the ``BaseParser`` contract with
                ``toc`` and ``endpoints`` keys.
        """
        ret: dict[str, Any] = {
            "toc": {},
            "endpoints": {},
        }

        cleaned_md = self._preprocessMarkdown(data)
        h2_sections = self._splitSectionsMulti(
            cleaned_md,
            levels=(2,),
            stop_at_higher=False,
        )

        if not h2_sections:
            for sub in self._splitSectionsMulti(
                cleaned_md, levels=(3,), stop_at_higher=False
            ):
                self._addSectionEntry(
                    ret=ret,
                    category=sub["title"],
                    title=sub["title"],
                    parent_title=None,
                    slug=sub["slug"],
                    level=sub["level"],
                    body=sub["body"],
                )
            return ret

        for h2 in h2_sections:
            h2_title: str = h2["title"]
            h2_slug: str = h2["slug"]
            h2_body: str = h2["body"]

            if h2_title.strip().lower() in ("send events", "receive events"):
                self._parseGatewayEventGroup(ret, h2_title, h2_slug, h2_body)
                continue

            intro_body, h3_sections = self._splitParentIntroAndChildren(
                h2_body, child_level=3
            )
            if not h3_sections or self._hasMeaningfulContent(intro_body):
                self._addSectionEntry(
                    ret=ret,
                    category=h2_title,
                    title=h2_title,
                    parent_title=None,
                    slug=h2_slug,
                    level=2,
                    body=intro_body if h3_sections else h2_body,
                )

            for h3 in h3_sections:
                self._addSectionEntry(
                    ret=ret,
                    category=h2_title,
                    title=h3["title"],
                    parent_title=h2_title,
                    slug=h3["slug"],
                    level=3,
                    body=h3["body"],
                )

        return ret

    @classmethod
    def _preprocessMarkdown(cls, md: str) -> str:
        """
        Strip optional YAML frontmatter and Mintlify ``Documentation Index`` callouts.

        Args:
            md (str): The raw Markdown document text.

        Returns:
            str: Cleaned Markdown text ready for section splitting.
        """
        lines = md.splitlines()
        lines = cls._stripFrontmatter(lines)
        lines = cls._stripDocumentationIndexCallout(lines)
        return "\n".join(lines).strip()

    @classmethod
    def _stripFrontmatter(cls, lines: list[str]) -> list[str]:
        """
        Remove optional leading YAML frontmatter delimited by ``---`` lines.

        Args:
            lines (list[str]): Document lines.

        Returns:
            list[str]: Lines with leading YAML frontmatter removed, if present.
        """
        idx = 0
        while idx < len(lines) and not lines[idx].strip():
            idx += 1
        if idx < len(lines) and lines[idx].strip() == "---":
            end_idx = idx + 1
            while end_idx < len(lines):
                if lines[end_idx].strip() in ("---", "..."):
                    return lines[end_idx + 1 :]
                end_idx += 1
        return lines

    @classmethod
    def _stripDocumentationIndexCallout(cls, lines: list[str]) -> list[str]:
        """
        Remove the Mintlify ``> ## Documentation Index`` blockquote callout outside
        fenced code blocks.

        Args:
            lines (list[str]): Document lines.

        Returns:
            list[str]: Lines with the Documentation Index blockquote callout removed.
        """
        result: list[str] = []
        in_code = False
        fence_char = ""
        fence_len = 0
        in_doc_index = False

        for line in lines:
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_doc_index = False
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    result.append(line)
                    continue

                stripped = line.lstrip()
                if in_doc_index:
                    if stripped.startswith(">"):
                        continue
                    in_doc_index = False
                    if not stripped:
                        continue

                if cls._DOC_INDEX_RE.match(stripped):
                    in_doc_index = True
                    continue
            elif cls._matchFenceClose(line, fence_char, fence_len):
                in_code = False
                fence_char = ""
                fence_len = 0

            result.append(line)

        return result

    @classmethod
    def slugify(cls, title: str) -> str:
        """
        Generate a Mintlify-compatible URL fragment anchor from a Markdown heading title.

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
        s = re.sub(r"(?<!\w)\*([^*]+)\*(?!\w)", r"\1", s)
        s = re.sub(r"(?<!\w)_([^_]+)_(?!\w)", r"\1", s)
        s = s.replace("\\_", "_").replace("\\*", "*")
        return " ".join(s.split()).strip()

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
    def _parseHeading(cls, line: str) -> tuple[int, str, str] | None:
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
    def _splitSectionsMulti(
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

                parsed = cls._parseHeading(line)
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
    def _splitParentIntroAndChildren(
        cls,
        body: str,
        child_level: int,
    ) -> tuple[str, list[dict[str, Any]]]:
        """
        Separate a parent section's intro body from its direct ``child_level`` subsections.

        Args:
            body (str): The body text inside a parent section.
            child_level (int): The child heading level to split on.

        Returns:
            tuple[str, list[dict[str, Any]]]: ``(intro_body, child_sections)``.
        """
        intro_lines: list[str] = []
        in_code = False
        fence_char = ""
        fence_len = 0

        for line in body.splitlines():
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    intro_lines.append(line)
                    continue
                parsed = cls._parseHeading(line)
                if parsed is not None and parsed[0] == child_level:
                    break
            elif cls._matchFenceClose(line, fence_char, fence_len):
                in_code = False
                fence_char = ""
                fence_len = 0
            intro_lines.append(line)

        children = cls._splitSectionsMulti(
            body, levels=(child_level,), stop_at_higher=False
        )
        return ("\n".join(intro_lines).strip(), children)

    @classmethod
    def _hasMeaningfulContent(cls, body: str) -> bool:
        """
        Check whether a Markdown section body contains route, table, or prose content.

        Args:
            body (str): The section body text.

        Returns:
            bool: ``True`` if non-empty prose, route, or table content is present.
        """
        if cls._extractRoute(body) is not None:
            return True
        if cls.extractRawTables(body, strip_cells=True):
            return True
        return bool(cls.stripMarkdown(cls._stripCodeBlocks(body)))

    @classmethod
    def _stripCodeBlocks(cls, text: str) -> str:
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
    def _splitTableRow(cls, line: str) -> list[str]:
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
        Extract all GFM Markdown tables outside fenced code blocks as header and row lists.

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
                    raw_headers = cls._splitTableRow(line)
                    headers = (
                        [cls.stripMarkdown(c) for c in raw_headers]
                        if strip_cells
                        else raw_headers
                    )
                    rows: list[list[str]] = []
                    i += 2
                    while i < len(lines) and lines[i].lstrip().startswith("|"):
                        raw_cells = cls._splitTableRow(lines[i])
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
    def _unwrapRoutePath(cls, raw_path: str) -> str:
        """
        Unwrap Markdown links and inline formatting inside an endpoint route path.

        Args:
            raw_path (str): The raw path string from a route block.

        Returns:
            str: Cleaned path such as ``/channels/{channel.id}/messages``.
        """
        path = raw_path.strip().strip("`").strip()
        path = cls._LINK_RE.sub(r"\1", path)
        path = path.replace("\\_", "_")
        return path

    @classmethod
    def _extractRoute(cls, body: str) -> tuple[str, str, set[int]] | None:
        """
        Extract the first HTTP route block outside fenced code blocks in a section.

        Supports both two-line ``METHOD\\n/path`` and single-line ``METHOD /path`` formats.

        Args:
            body (str): Section body Markdown text.

        Returns:
            tuple[str, str, set[int]] | None: ``(method, path, consumed_line_indices)``
                if a route block is found, or ``None`` otherwise.
        """
        lines = body.splitlines()
        in_code = False
        fence_char = ""
        fence_len = 0

        for idx, line in enumerate(lines):
            if not in_code:
                fence_open = cls._matchFenceOpen(line)
                if fence_open is not None:
                    in_code = True
                    fence_char, fence_len, _ = fence_open
                    continue
            else:
                if cls._matchFenceClose(line, fence_char, fence_len):
                    in_code = False
                    fence_char = ""
                    fence_len = 0
                continue

            stripped = line.strip()
            if not stripped:
                continue

            single = cls._SINGLE_ROUTE_RE.match(stripped)
            if single:
                method = single.group(1)
                path = cls._unwrapRoutePath(single.group(2))
                if path.startswith("/") and not any(ch.isspace() for ch in path):
                    return (method, path, {idx})

            method_only = cls._METHOD_ONLY_RE.match(stripped)
            if method_only:
                next_idx = idx + 1
                if next_idx < len(lines) and not lines[next_idx].strip():
                    next_idx += 1
                if next_idx < len(lines):
                    candidate = lines[next_idx].strip()
                    if candidate.lstrip("`").startswith("/"):
                        path = cls._unwrapRoutePath(candidate)
                        if path.startswith("/") and not any(
                            ch.isspace() for ch in path
                        ):
                            return (method_only.group(1), path, {idx, next_idx})

        return None

    @classmethod
    def _extractDescription(
        cls,
        body: str,
        excluded_lines: set[int] | None = None,
    ) -> str:
        """
        Extract leading plain-text prose before the first table, subheading, or
        fenced code block.

        Args:
            body (str): The section body Markdown text.
            excluded_lines (set[int] | None): Line indices (such as a route block)
                to omit from the description.

        Returns:
            str: Cleaned plain-text description string.
        """
        lines = body.splitlines()
        excluded = excluded_lines or set()
        prose_lines: list[str] = []

        for idx, line in enumerate(lines):
            if idx in excluded:
                continue
            if cls._matchFenceOpen(line) is not None:
                break
            if cls._parseHeading(line) is not None:
                break
            if line.lstrip().startswith("|") and idx + 1 < len(lines):
                sep_line = lines[idx + 1].strip()
                if (
                    sep_line.startswith("|")
                    and "-" in sep_line
                    and cls._TABLE_SEP_RE.match(sep_line)
                ):
                    break
            stripped = line.strip()
            if not stripped:
                if prose_lines:
                    prose_lines.append("")
                continue
            prose_lines.append(stripped)

        return cls.stripMarkdown(" ".join(prose_lines))

    @staticmethod
    def _extractFieldsFromTables(tables: list[dict[str, Any]]) -> list[dict[str, str]]:
        """
        Extract normalized field dictionaries from parsed GFM tables.

        Args:
            tables (list[dict[str, Any]]): Tables extracted from a Gateway event section.

        Returns:
            list[dict[str, str]]: List of field dictionaries with ``name``, ``type``,
                and ``description`` keys where available.
        """
        if not tables:
            return []

        name_headers = {"field", "name", "parameter", "key", "property", "attribute"}
        type_headers = {"type", "value"}
        desc_headers = {"description", "details", "meaning"}

        target_table = tables[0]
        for table in tables:
            headers = table.get("headers", [])
            if headers and headers[0].strip().lower() in name_headers:
                target_table = table
                break

        headers = target_table.get("headers", [])
        lowered = [h.strip().lower() for h in headers]

        name_idx = next((i for i, h in enumerate(lowered) if h in name_headers), 0)
        type_idx = next((i for i, h in enumerate(lowered) if h in type_headers), None)
        desc_idx = next((i for i, h in enumerate(lowered) if h in desc_headers), None)

        if type_idx is None and len(headers) >= 3 and desc_idx != 1:
            type_idx = 1
        if desc_idx is None:
            if len(headers) >= 3:
                desc_idx = 2
            elif len(headers) == 2 and type_idx != 1:
                desc_idx = 1

        used_indices = {
            idx for idx in (name_idx, type_idx, desc_idx) if idx is not None
        }
        fields: list[dict[str, str]] = []

        for row in target_table.get("rows", []):
            if not row:
                continue
            entry: dict[str, str] = {
                "name": row[name_idx] if name_idx < len(row) else "",
            }
            if type_idx is not None:
                entry["type"] = row[type_idx] if type_idx < len(row) else ""
            if desc_idx is not None:
                entry["description"] = row[desc_idx] if desc_idx < len(row) else ""

            for idx, header in enumerate(lowered):
                if idx in used_indices:
                    continue
                key = header.replace(" ", "_")
                if key and key not in entry:
                    entry[key] = row[idx] if idx < len(row) else ""

            fields.append(entry)

        return fields

    @staticmethod
    def _uniqueEndpointName(
        title: str,
        parent_title: str | None,
        existing: dict[str, Any],
    ) -> str:
        """
        Generate a unique endpoint key when a heading title repeats across sections.

        Args:
            title (str): The heading title.
            parent_title (str | None): Optional parent heading title.
            existing (dict[str, Any]): Existing endpoints dictionary.

        Returns:
            str: A unique endpoint key not yet present in ``existing``.
        """
        if title not in existing:
            return title

        base = f"{parent_title} - {title}" if parent_title else title
        if base not in existing:
            return base

        suffix = 2
        while f"{base} ({suffix})" in existing:
            suffix += 1
        return f"{base} ({suffix})"

    def _addSectionEntry(
        self,
        ret: dict[str, Any],
        category: str,
        title: str,
        parent_title: str | None,
        slug: str,
        level: int,
        body: str,
    ) -> None:
        """
        Add a REST route endpoint or generic documentation section to ``ret``.

        Args:
            ret (dict[str, Any]): Output accumulator dictionary.
            category (str): TOC category name.
            title (str): Section heading title.
            parent_title (str | None): Parent heading title for disambiguation.
            slug (str): Mintlify anchor slug.
            level (int): Heading level (2 or 3).
            body (str): Raw Markdown body of the section.
        """
        endpoint_name = self._uniqueEndpointName(title, parent_title, ret["endpoints"])
        tables = self.extractRawTables(body, strip_cells=True)
        route_info = self._extractRoute(body)

        ret["toc"].setdefault(category, []).append({"endpoint": endpoint_name})

        if route_info is not None:
            method, path, route_lines = route_info
            description = self._extractDescription(body, excluded_lines=route_lines)
            ret["endpoints"][endpoint_name] = {
                "slug": slug,
                "method": method,
                "path": path,
                "route": f"{method} {path}",
                "description": description,
                "tables": tables,
            }
            return

        description = self._extractDescription(body)
        cleaned_body = self.stripMarkdown(self._stripCodeBlocks(body))
        ret["endpoints"][endpoint_name] = {
            "slug": slug,
            "level": level,
            "description": description,
            "body": cleaned_body,
            "tables": tables,
        }

    def _parseGatewayEventGroup(
        self,
        ret: dict[str, Any],
        h2_title: str,
        h2_slug: str,
        h2_body: str,
    ) -> None:
        """
        Parse ``## Send Events`` or ``## Receive Events`` Gateway event sections
        organized as ``### <Category>`` -> ``#### <Event Name>``.

        Args:
            ret (dict[str, Any]): Output accumulator dictionary.
            h2_title (str): Top-level direction heading (``Send Events`` or ``Receive Events``).
            h2_slug (str): Anchor slug of the ``##`` heading.
            h2_body (str): Raw Markdown body under ``## Send Events`` or ``## Receive Events``.
        """
        intro_body, h3_sections = self._splitParentIntroAndChildren(
            h2_body, child_level=3
        )
        if not h3_sections:
            direct_events = self._splitSectionsMulti(
                h2_body, levels=(4,), stop_at_higher=False
            )
            if direct_events:
                for event in direct_events:
                    self._addGatewayEventEntry(
                        ret=ret,
                        direction=h2_title,
                        category_name=None,
                        event_title=event["title"],
                        event_slug=event["slug"],
                        event_body=event["body"],
                    )
                return
            self._addSectionEntry(
                ret=ret,
                category=h2_title,
                title=h2_title,
                parent_title=None,
                slug=h2_slug,
                level=2,
                body=intro_body or h2_body,
            )
            return

        for h3 in h3_sections:
            h3_title: str = h3["title"]
            h3_body: str = h3["body"]
            event_sections = self._splitSectionsMulti(
                h3_body, levels=(4,), stop_at_higher=False
            )
            if not event_sections:
                self._addSectionEntry(
                    ret=ret,
                    category=h2_title,
                    title=h3_title,
                    parent_title=h2_title,
                    slug=h3["slug"],
                    level=3,
                    body=h3_body,
                )
                continue

            for event in event_sections:
                self._addGatewayEventEntry(
                    ret=ret,
                    direction=h2_title,
                    category_name=h3_title,
                    event_title=event["title"],
                    event_slug=event["slug"],
                    event_body=event["body"],
                )

    def _addGatewayEventEntry(
        self,
        ret: dict[str, Any],
        direction: str,
        category_name: str | None,
        event_title: str,
        event_slug: str,
        event_body: str,
    ) -> None:
        """
        Add a single Gateway event entry to ``ret["toc"]`` and ``ret["endpoints"]``.

        Args:
            ret (dict[str, Any]): Output accumulator dictionary.
            direction (str): ``Send Events`` or ``Receive Events``.
            category_name (str | None): Optional ``### <Category>`` title.
            event_title (str): ``#### <Event Name>`` title.
            event_slug (str): Anchor slug of the ``####`` heading.
            event_body (str): Raw Markdown body of the Gateway event section.
        """
        toc_category = f"{direction} - {category_name}" if category_name else direction
        parent_hint = category_name or direction
        endpoint_name = self._uniqueEndpointName(
            event_title, parent_hint, ret["endpoints"]
        )
        tables = self.extractRawTables(event_body, strip_cells=True)
        fields = self._extractFieldsFromTables(tables)
        description = self._extractDescription(event_body)

        ret["toc"].setdefault(toc_category, []).append({"endpoint": endpoint_name})
        ret["endpoints"][endpoint_name] = {
            "slug": event_slug,
            "direction": direction,
            "category": category_name or direction,
            "description": description,
            "tables": tables,
            "fields": fields,
        }


if __name__ == "__main__":
    parser = DiscordParser()
    parser.main()
