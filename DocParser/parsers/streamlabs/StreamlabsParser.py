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
Parser for Streamlabs ReadMe.io ``llms.txt`` index files and Markdown (``.md``)
developer documentation pages.
"""

import json
from pathlib import Path
import re
import sys
from typing import Any
from urllib.parse import urlparse

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class StreamlabsParser(BaseParser):
    """
    Parser for Streamlabs ReadMe.io ``llms.txt`` indexes and ``.md`` API or
    Socket event documentation pages.
    """

    _HEADING_RE = re.compile(
        r"^(#{1,6})\s+(.+?)(?:\s+\{(?::\s*)?#([a-zA-Z0-9_.-]+)\})?\s*$"
    )
    _FENCE_OPEN_RE = re.compile(r"^\s*(`{3,}|~{3,})(.*)$")
    _LIST_LINK_RE = re.compile(
        r"^\s*[-*]\s+\[([^\]]+)\]\(([^)]+)\)(?:\s*[:\-\u2014]\s*(.+))?\s*$"
    )
    _TABLE_SEP_RE = re.compile(r"^\|[\s:|-]+\|?\s*$")
    _UNESCAPED_PIPE_RE = re.compile(r"(?<!\\)\|")
    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s`\"',;)]+)"
    )
    _STANDALONE_ROUTE_RE = re.compile(
        r"^`?(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://).*?)`?$"
    )
    _FRONTMATTER_KV_RE = re.compile(r"^([a-zA-Z0-9_-]+):\s*(.+?)\s*$")
    _INLINE_EVENT_RE = re.compile(
        r"\bevent\s*[:=]\s*['\"]([a-zA-Z0-9_.:-]+)['\"]",
        re.IGNORECASE,
    )
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a Streamlabs ReadMe.io ``llms.txt`` index or ``.md`` page into
        ``toc`` and ``endpoints``.

        Args:
            data (str): Printable Markdown or ``llms.txt`` documentation text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary with ``toc`` and
            ``endpoints`` keys.
        """
        frontmatter, body = self._stripFrontmatter(data)
        lines = body.replace("\r\n", "\n").replace("\r", "\n").split("\n")
        if self._isLlmsIndex(lines):
            return self._parseLlmsIndex(lines)
        return self._parseMarkdownPage(lines, frontmatter)

    def _stripFrontmatter(self, text: str) -> tuple[dict[str, str], str]:
        """
        Remove optional YAML frontmatter and return simple key-value metadata.

        Args:
            text (str): Raw Markdown document text.

        Returns:
            tuple[dict[str, str], str]: Frontmatter mapping and remaining body.
        """
        normalized = text.replace("\r\n", "\n").replace("\r", "\n")
        if not normalized.startswith("---\n"):
            return {}, normalized
        end_idx = normalized.find("\n---", 4)
        if end_idx == -1:
            return {}, normalized
        after_end = normalized.find("\n", end_idx + 4)
        if after_end == -1:
            raw_meta = normalized[4:end_idx]
            body = ""
        else:
            raw_meta = normalized[4:end_idx]
            body = normalized[after_end + 1 :]
        metadata: dict[str, str] = {}
        for line in raw_meta.split("\n"):
            match = self._FRONTMATTER_KV_RE.match(line.strip())
            if match:
                value = match.group(2).strip().strip("'\"")
                metadata[match.group(1).lower()] = value
        return metadata, body

    def _isLlmsIndex(self, lines: list[str]) -> bool:
        """
        Determine whether document lines represent a ReadMe.io ``llms.txt``
        index rather than a full Markdown reference page.

        Args:
            lines (list[str]): Document lines with frontmatter removed.

        Returns:
            bool: ``True`` if the document matches an ``llms.txt`` index layout.
        """
        list_links = 0
        has_table = False
        has_standalone_route = False
        fence_char = ""
        fence_len = 0
        for line in lines:
            fence_char, fence_len, toggled = self._updateFence(
                line, fence_char, fence_len
            )
            if toggled or fence_char:
                continue
            if self._LIST_LINK_RE.match(line):
                list_links += 1
            elif self._TABLE_SEP_RE.match(line.strip()):
                has_table = True
            elif self._STANDALONE_ROUTE_RE.match(line.strip()):
                has_standalone_route = True
        return list_links > 0 and not has_table and not has_standalone_route

    def _parseLlmsIndex(self, lines: list[str]) -> dict[str, Any]:
        """
        Parse a ReadMe.io ``llms.txt`` index into categorized endpoint entries.

        Args:
            lines (list[str]): Index document lines.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        heading_stack: list[tuple[int, str]] = []
        fence_char = ""
        fence_len = 0

        for line in lines:
            fence_char, fence_len, toggled = self._updateFence(
                line, fence_char, fence_len
            )
            if toggled or fence_char:
                continue

            heading = self._HEADING_RE.match(line)
            if heading:
                level = len(heading.group(1))
                title = self._cleanText(heading.group(2))
                while heading_stack and heading_stack[-1][0] >= level:
                    heading_stack.pop()
                heading_stack.append((level, title))
                continue

            link_match = self._LIST_LINK_RE.match(line)
            if not link_match:
                continue

            raw_title = self._cleanText(link_match.group(1))
            href = link_match.group(2).strip()
            description = self._cleanText(link_match.group(3) or "")
            category = self._buildCategory(heading_stack)
            endpoint_name = self._uniqueEndpointName(
                raw_title, category, ret["endpoints"]
            )
            slug = self._urlToSlug(href, raw_title)

            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            endpoint_data: dict[str, Any] = {
                "slug": slug,
                "url": href,
                "category": category,
                "source_type": "llms_index",
            }
            if description:
                endpoint_data["description"] = description
            route_match = self._HTTP_ROUTE_RE.search(f"{raw_title} {description}")
            if route_match:
                endpoint_data["method"] = route_match.group(1).upper()
                endpoint_data["path"] = route_match.group(2)
                endpoint_data["kind"] = "rest"
            elif "socket" in category.lower() or "event" in category.lower():
                endpoint_data["kind"] = "socket"
            else:
                endpoint_data["kind"] = "doc"
            ret["endpoints"][endpoint_name] = endpoint_data

        return ret

    def _parseMarkdownPage(
        self, lines: list[str], frontmatter: dict[str, str]
    ) -> dict[str, Any]:
        """
        Parse a ReadMe.io Markdown reference page into ``toc`` and ``endpoints``.

        Args:
            lines (list[str]): Document lines with frontmatter removed.
            frontmatter (dict[str, str]): Extracted frontmatter metadata.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        sections = self._splitSections(lines)
        default_category = frontmatter.get("title") or "Documentation"

        if not sections:
            slug = f"#{self._slugify(default_category)}"
            ret["toc"].setdefault(default_category, []).append(
                {"endpoint": default_category}
            )
            ret["endpoints"][default_category] = {
                "slug": slug,
                "category": default_category,
                "source_type": "markdown",
                "kind": "doc",
            }
            return ret

        h1_title = next((s["title"] for s in sections if s["level"] == 1), None)
        if h1_title:
            default_category = h1_title

        has_non_h1 = any(s["level"] >= 2 for s in sections)
        current_h2: str | None = None

        for section in sections:
            level = section["level"]
            title = section["title"]
            body = section["body"]

            if level == 1:
                default_category = title
                current_h2 = None
                if has_non_h1 and not body.strip():
                    continue
                if has_non_h1:
                    continue
                category = default_category
            elif level == 2:
                current_h2 = title
                category = default_category
            else:
                category = current_h2 or default_category

            route = self._extractRoute(title, body)
            tables = self._extractTables(body)
            events = self._extractSocketEvents(title, category, body)
            description = self._extractDescription(body)
            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])

            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            endpoint_data: dict[str, Any] = {
                "slug": section["slug"],
                "category": category,
                "source_type": "markdown",
            }
            if description:
                endpoint_data["description"] = description
            if route:
                endpoint_data["method"] = route[0]
                endpoint_data["path"] = route[1]
                endpoint_data["kind"] = "rest"
            elif events or "socket" in category.lower() or "socket" in title.lower():
                endpoint_data["kind"] = "socket"
            else:
                endpoint_data["kind"] = "doc"
            if events:
                endpoint_data["events"] = events
            if tables:
                endpoint_data["tables"] = tables
            ret["endpoints"][endpoint_name] = endpoint_data

        return ret

    def _splitSections(self, lines: list[str]) -> list[dict[str, Any]]:
        """
        Split Markdown lines into heading sections while respecting code fences.

        Args:
            lines (list[str]): Markdown lines.

        Returns:
            list[dict[str, Any]]: Ordered heading section descriptors.
        """
        sections: list[dict[str, Any]] = []
        current: dict[str, Any] | None = None
        fence_char = ""
        fence_len = 0

        for line in lines:
            fence_char, fence_len, toggled = self._updateFence(
                line, fence_char, fence_len
            )
            if not toggled and not fence_char:
                heading = self._HEADING_RE.match(line)
                if heading:
                    if current is not None:
                        current["body"] = "\n".join(current["lines"]).strip()
                        del current["lines"]
                        sections.append(current)
                    title = self._cleanText(heading.group(2))
                    explicit_slug = heading.group(3)
                    slug = f"#{explicit_slug or self._slugify(title)}"
                    current = {
                        "level": len(heading.group(1)),
                        "title": title,
                        "slug": slug,
                        "lines": [],
                    }
                    continue
            if current is not None:
                current["lines"].append(line)

        if current is not None:
            current["body"] = "\n".join(current["lines"]).strip()
            del current["lines"]
            sections.append(current)

        return sections

    def _extractRoute(self, title: str, body: str) -> tuple[str, str] | None:
        """
        Extract an HTTP method and endpoint path from a section heading or body.

        Args:
            title (str): Section heading title.
            body (str): Section Markdown body.

        Returns:
            tuple[str, str] | None: ``(method, path)`` when found, otherwise ``None``.
        """
        match = self._HTTP_ROUTE_RE.search(title)
        if match:
            return match.group(1).upper(), match.group(2)
        fence_char = ""
        fence_len = 0
        for line in body.split("\n"):
            fence_char, fence_len, toggled = self._updateFence(
                line, fence_char, fence_len
            )
            if toggled or fence_char:
                continue
            standalone = self._STANDALONE_ROUTE_RE.match(line.strip())
            if standalone:
                return standalone.group(1).upper(), standalone.group(2)
            inline = self._HTTP_ROUTE_RE.search(line)
            if inline:
                return inline.group(1).upper(), inline.group(2)
        return None

    def _extractSocketEvents(
        self, title: str, category: str, body: str
    ) -> list[str]:
        """
        Extract Streamlabs Socket event names from JSON examples and inline prose.

        Args:
            title (str): Section heading title.
            category (str): Parent category title.
            body (str): Section Markdown body.

        Returns:
            list[str]: Unique sorted Socket event identifiers.
        """
        events: set[str] = set()
        for raw_json in self._extractJsonBlocks(body):
            try:
                payload = json.loads(raw_json)
            except json.JSONDecodeError:
                continue
            self._collectEventTypes(payload, events)
        if "socket" in category.lower() or "event" in title.lower():
            for match in self._INLINE_EVENT_RE.finditer(body):
                events.add(match.group(1))
        return sorted(events)

    def _extractJsonBlocks(self, body: str) -> list[str]:
        """
        Extract fenced JSON or JavaScript code block bodies using stateful fence
        tracking so closing fences are never treated as opening fences.

        Args:
            body (str): Section Markdown body.

        Returns:
            list[str]: Extracted code block bodies.
        """
        blocks: list[str] = []
        fence_char = ""
        fence_len = 0
        capture = False
        buffer: list[str] = []
        for line in body.split("\n"):
            new_char, new_len, toggled = self._updateFence(line, fence_char, fence_len)
            if toggled:
                if new_char:
                    match = self._FENCE_OPEN_RE.match(line)
                    info = match.group(2).strip().lower() if match else ""
                    capture = info in ("", "json", "javascript", "js")
                    buffer = []
                else:
                    if capture and buffer:
                        blocks.append("\n".join(buffer).strip())
                    capture = False
                    buffer = []
                fence_char, fence_len = new_char, new_len
                continue
            if capture:
                buffer.append(line)
        return blocks

    def _collectEventTypes(self, node: Any, events: set[str]) -> None:
        """
        Recursively gather event ``type`` values from a JSON Socket payload.

        Args:
            node (Any): Parsed JSON value.
            events (set[str]): Output accumulator for event names.
        """
        if isinstance(node, dict):
            event_type = node.get("type")
            if isinstance(event_type, str) and re.fullmatch(
                r"[a-zA-Z0-9_.:-]+", event_type
            ):
                events.add(event_type)
            for key, value in node.items():
                if key in ("message", "data", "events", "payload"):
                    self._collectEventTypes(value, events)
        elif isinstance(node, list):
            for item in node:
                self._collectEventTypes(item, events)

    def _extractTables(self, body: str) -> list[dict[str, Any]]:
        """
        Extract Markdown pipe tables from a section body outside code fences.

        Args:
            body (str): Section Markdown body.

        Returns:
            list[dict[str, Any]]: Parsed tables with ``headers`` and ``rows``.
        """
        lines = body.split("\n")
        tables: list[dict[str, Any]] = []
        fence_char = ""
        fence_len = 0
        idx = 0
        while idx < len(lines):
            line = lines[idx]
            fence_char, fence_len, toggled = self._updateFence(
                line, fence_char, fence_len
            )
            if toggled or fence_char:
                idx += 1
                continue
            if (
                "|" in line
                and idx + 1 < len(lines)
                and self._TABLE_SEP_RE.match(lines[idx + 1].strip())
            ):
                headers = self._splitTableRow(line)
                rows: list[list[str]] = []
                idx += 2
                while idx < len(lines) and "|" in lines[idx] and lines[idx].strip():
                    rows.append(self._splitTableRow(lines[idx]))
                    idx += 1
                tables.append({"headers": headers, "rows": rows})
                continue
            idx += 1
        return tables

    def _splitTableRow(self, line: str) -> list[str]:
        """
        Split a single Markdown table row on unescaped pipe characters.

        Args:
            line (str): Raw table row text.

        Returns:
            list[str]: Cleaned cell strings.
        """
        trimmed = line.strip()
        if trimmed.startswith("|"):
            trimmed = trimmed[1:]
        if trimmed.endswith("|"):
            trimmed = trimmed[:-1]
        return [
            self._cleanText(cell.replace(r"\|", "|"))
            for cell in self._UNESCAPED_PIPE_RE.split(trimmed)
        ]

    def _extractDescription(self, body: str) -> str:
        """
        Extract the first non-table, non-code prose paragraph from a section.

        Args:
            body (str): Section Markdown body.

        Returns:
            str: Concise single-line description string, or empty string.
        """
        paragraph: list[str] = []
        fence_char = ""
        fence_len = 0
        for line in body.split("\n"):
            fence_char, fence_len, toggled = self._updateFence(
                line, fence_char, fence_len
            )
            if toggled or fence_char:
                if paragraph:
                    break
                continue
            stripped = line.strip()
            if not stripped:
                if paragraph:
                    break
                continue
            if (
                stripped.startswith("|")
                or stripped.startswith("#")
                or self._STANDALONE_ROUTE_RE.match(stripped)
            ):
                if paragraph:
                    break
                continue
            paragraph.append(stripped)
        return self._cleanText(" ".join(paragraph))

    def _updateFence(
        self, line: str, fence_char: str, fence_len: int
    ) -> tuple[str, int, bool]:
        """
        Track fenced code block boundaries for backtick or tilde fences.

        Args:
            line (str): Current Markdown line.
            fence_char (str): Active fence delimiter character, or empty string.
            fence_len (int): Active fence opening length.

        Returns:
            tuple[str, int, bool]: Updated ``(fence_char, fence_len, toggled)``.
        """
        match = self._FENCE_OPEN_RE.match(line)
        if not match:
            return fence_char, fence_len, False
        marker = match.group(1)
        rest = match.group(2).strip()
        if not fence_char:
            return marker[0], len(marker), True
        if marker[0] == fence_char and len(marker) >= fence_len and not rest:
            return "", 0, True
        return fence_char, fence_len, False

    def _buildCategory(self, heading_stack: list[tuple[int, str]]) -> str:
        """
        Build a readable category label from the active heading stack.

        Args:
            heading_stack (list[tuple[int, str]]): Active ``(level, title)`` stack.

        Returns:
            str: Category label defaulting to ``"Documentation"``.
        """
        if not heading_stack:
            return "Documentation"
        titles = [item[1] for item in heading_stack if item[1]]
        if len(titles) <= 2:
            return " - ".join(titles)
        return " - ".join(titles[-2:])

    def _urlToSlug(self, href: str, fallback_title: str) -> str:
        """
        Convert a link URL into a relative path or fragment slug.

        Args:
            href (str): Raw link destination from ``llms.txt``.
            fallback_title (str): Title used when the URL has no path or fragment.

        Returns:
            str: Relative path (with optional fragment) or ``#slug``.
        """
        parsed = urlparse(href)
        path = parsed.path or ""
        fragment = f"#{parsed.fragment}" if parsed.fragment else ""
        if path:
            return f"{path}{fragment}"
        if fragment:
            return fragment
        return f"#{self._slugify(fallback_title)}"

    def _cleanText(self, text: str) -> str:
        """
        Collapse whitespace and remove simple inline Markdown delimiters.

        Args:
            text (str): Raw text fragment.

        Returns:
            str: Normalized plain text.
        """
        cleaned = re.sub(r"`([^`]+)`", r"\1", text)
        cleaned = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", cleaned)
        cleaned = re.sub(r"\s+", " ", cleaned)
        return cleaned.strip()

    def _slugify(self, title: str) -> str:
        """
        Generate a URL-safe anchor slug from heading text.

        Args:
            title (str): Heading text.

        Returns:
            str: Lowercased slug string.
        """
        lowered = self._NON_SLUG_RE.sub("", title.lower()).strip()
        slug = self._WS_OR_DASH_RE.sub("-", lowered).strip("-")
        return slug or "section"

    def _uniqueEndpointName(
        self, title: str, category: str, existing: dict[str, Any]
    ) -> str:
        """
        Disambiguate duplicate endpoint names using category prefixes and suffixes.

        Args:
            title (str): Candidate endpoint title.
            category (str): Parent category label.
            existing (dict[str, Any]): Already registered endpoints dictionary.

        Returns:
            str: Unique endpoint name not currently present in ``existing``.
        """
        if title not in existing:
            return title
        if category and category != title:
            qualified = f"{category} - {title}"
            if qualified not in existing:
                return qualified
            base = qualified
        else:
            base = title
        counter = 2
        while f"{base} ({counter})" in existing:
            counter += 1
        return f"{base} ({counter})"


if __name__ == "__main__":
    parser = StreamlabsParser()
    parser.main()
