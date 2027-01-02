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
Parser for Fourthwall Mintlify ``llms.txt`` index files and Markdown or MDX
developer documentation pages.
"""

import json
import re
import sys
from pathlib import Path
from typing import Any
from urllib.parse import urlparse

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class FourthwallParser(BaseParser):
    """
    Parser for Fourthwall Mintlify ``llms.txt`` indexes and Markdown/MDX API or
    webhook documentation pages.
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
    _MDX_IMPORT_EXPORT_RE = re.compile(r"^\s*(?:import|export)\s+")
    _JSX_TAG_RE = re.compile(r"^\s*</?[A-Z][A-Za-z0-9.]*(?:\s+[^>]*)?/?>\s*$")
    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s`\"',;)]+)"
    )
    _STANDALONE_ROUTE_RE = re.compile(
        r"^`?(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://).*?)`?$"
    )
    _UPPER_EVENT_RE = re.compile(r"\b([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)\b")
    _SINGLE_UPPER_EVENT_RE = re.compile(r"^[A-Z][A-Z0-9_]{2,}$")
    _FRONTMATTER_KV_RE = re.compile(r"^([a-zA-Z0-9_-]+):\s*(.+?)\s*$")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a Fourthwall Mintlify ``llms.txt`` index or Markdown/MDX page into
        ``toc`` and ``endpoints``.

        Args:
            data (str): Printable ``llms.txt``, Markdown, or MDX text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        frontmatter, body = self._stripFrontmatter(data)
        lines = body.replace("\r\n", "\n").replace("\r", "\n").split("\n")
        if self._isLlmsIndex(lines):
            return self._parseLlmsIndex(lines)
        return self._parseMarkdownPage(lines, frontmatter)

    def _stripFrontmatter(self, text: str) -> tuple[dict[str, str], str]:
        """
        Remove optional YAML frontmatter and extract key-value metadata.

        Args:
            text (str): Raw document text.

        Returns:
            tuple[dict[str, str], str]: Metadata dictionary and remaining body text.
        """
        normalized = text.replace("\r\n", "\n").replace("\r", "\n")
        if not normalized.startswith("---\n"):
            return {}, normalized
        end_idx = normalized.find("\n---", 4)
        if end_idx == -1:
            return {}, normalized
        after_end = normalized.find("\n", end_idx + 4)
        raw_meta = normalized[4:end_idx]
        body = "" if after_end == -1 else normalized[after_end + 1 :]
        metadata: dict[str, str] = {}
        for line in raw_meta.split("\n"):
            match = self._FRONTMATTER_KV_RE.match(line.strip())
            if match:
                metadata[match.group(1).lower()] = match.group(2).strip().strip("'\"")
        return metadata, body

    def _isLlmsIndex(self, lines: list[str]) -> bool:
        """
        Determine whether document lines follow a Mintlify ``llms.txt`` index layout.

        Args:
            lines (list[str]): Document lines after frontmatter stripping.

        Returns:
            bool: ``True`` when the input matches an ``llms.txt`` link index.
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
        Parse a Mintlify ``llms.txt`` index into categorized endpoint records.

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

            entry: dict[str, Any] = {
                "slug": slug,
                "url": href,
                "category": category,
                "source_type": "llms_index",
            }
            if description:
                entry["description"] = description
            route_match = self._HTTP_ROUTE_RE.search(f"{raw_title} {description}")
            events = sorted(
                set(self._UPPER_EVENT_RE.findall(f"{raw_title} {description}"))
            )
            if route_match:
                entry["method"] = route_match.group(1).upper()
                entry["path"] = route_match.group(2)
                entry["kind"] = "openapi"
            elif events or "webhook" in category.lower() or "webhook" in href.lower():
                entry["kind"] = "webhook"
            elif (
                "open-api" in href.lower()
                or "openapi" in category.lower()
                or "api" in category.lower()
            ):
                entry["kind"] = "openapi"
            else:
                entry["kind"] = "doc"
            if events:
                entry["event_types"] = events
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _parseMarkdownPage(
        self, lines: list[str], frontmatter: dict[str, str]
    ) -> dict[str, Any]:
        """
        Parse a Fourthwall Mintlify Markdown or MDX reference page.

        Args:
            lines (list[str]): Document lines with frontmatter removed.
            frontmatter (dict[str, str]): Parsed YAML frontmatter mapping.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        sections = self._splitSections(lines)
        default_category = frontmatter.get("title") or "Fourthwall Docs"
        fm_openapi = frontmatter.get("openapi")
        fm_route = self._HTTP_ROUTE_RE.search(fm_openapi) if fm_openapi else None

        if not sections:
            endpoint_name = default_category
            slug = (
                fm_route.group(2) if fm_route else f"#{self._slugify(default_category)}"
            )
            description = frontmatter.get("description", "")
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(default_category, []).append(toc_entry)
            entry: dict[str, Any] = {
                "slug": slug,
                "category": default_category,
                "source_type": "markdown",
                "kind": "openapi" if fm_route else "doc",
            }
            if description:
                entry["description"] = description
            if fm_route:
                entry["method"] = fm_route.group(1).upper()
                entry["path"] = fm_route.group(2)
            ret["endpoints"][endpoint_name] = entry
            return ret

        h1_title = next((s["title"] for s in sections if s["level"] == 1), None)
        if h1_title:
            default_category = h1_title
        has_non_h1 = any(s["level"] >= 2 for s in sections)
        current_h2: str | None = None
        discovered_events: list[str] = []

        for section in sections:
            level = section["level"]
            title = section["title"]
            sec_body = section["body"]
            if level == 1:
                default_category = title
                current_h2 = None
                if has_non_h1:
                    continue
                category = default_category
            elif level == 2:
                current_h2 = title
                category = default_category
            else:
                category = current_h2 or default_category

            route = self._extractRoute(title, sec_body)
            tables = self._extractTables(sec_body)
            description = self._extractDescription(sec_body)
            events = self._extractWebhookEvents(title, category, sec_body, tables)
            for ev in events:
                if ev not in discovered_events:
                    discovered_events.append(ev)

            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            entry = {
                "slug": section["slug"],
                "category": category,
                "source_type": "markdown",
            }
            if description:
                entry["description"] = description
            if route:
                entry["method"] = route[0]
                entry["path"] = route[1]
                entry["kind"] = "openapi"
            elif events or "webhook" in category.lower() or "webhook" in title.lower():
                entry["kind"] = "webhook"
            else:
                entry["kind"] = "doc"
            if events:
                entry["event_types"] = events
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        if fm_route and not any(
            e.get("path") == fm_route.group(2) for e in ret["endpoints"].values()
        ):
            endpoint_name = self._uniqueEndpointName(
                frontmatter.get("title")
                or f"{fm_route.group(1).upper()} {fm_route.group(2)}",
                "Open API",
                ret["endpoints"],
            )
            ret["toc"].setdefault("Open API", []).append({"endpoint": endpoint_name})
            ret["endpoints"][endpoint_name] = {
                "slug": fm_route.group(2),
                "category": "Open API",
                "source_type": "markdown",
                "kind": "openapi",
                "method": fm_route.group(1).upper(),
                "path": fm_route.group(2),
            }

        for ev in discovered_events:
            if ev in ret["endpoints"]:
                continue
            ev_category = "Webhook Events"
            ev_name = self._uniqueEndpointName(ev, ev_category, ret["endpoints"])
            ret["toc"].setdefault(ev_category, []).append({"endpoint": ev_name})
            ret["endpoints"][ev_name] = {
                "slug": f"#event-{self._slugify(ev)}",
                "category": ev_category,
                "kind": "webhook_event",
                "event_type": ev,
            }

        return ret

    def _splitSections(self, lines: list[str]) -> list[dict[str, Any]]:
        """
        Split Markdown/MDX lines into heading sections while ignoring fences and JSX tags.

        Args:
            lines (list[str]): Document lines.

        Returns:
            list[dict[str, Any]]: Ordered section descriptors.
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
                if self._MDX_IMPORT_EXPORT_RE.match(line) or self._JSX_TAG_RE.match(
                    line
                ):
                    continue
                heading = self._HEADING_RE.match(line)
                if heading:
                    if current is not None:
                        current["body"] = "\n".join(current["lines"]).strip()
                        del current["lines"]
                        sections.append(current)
                    title = self._cleanText(heading.group(2))
                    explicit_slug = heading.group(3)
                    current = {
                        "level": len(heading.group(1)),
                        "title": title,
                        "slug": f"#{explicit_slug or self._slugify(title)}",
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
        Extract an HTTP method and path from a heading or non-fenced body lines.

        Args:
            title (str): Section heading title.
            body (str): Section Markdown body.

        Returns:
            tuple[str, str] | None: ``(method, path)`` tuple or ``None``.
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

    def _extractWebhookEvents(
        self,
        title: str,
        category: str,
        body: str,
        tables: list[dict[str, Any]],
    ) -> list[str]:
        """
        Extract uppercase Fourthwall webhook event types from tables, JSON, and prose.

        Args:
            title (str): Section heading title.
            category (str): Parent category label.
            body (str): Section Markdown body.
            tables (list[dict[str, Any]]): Extracted section tables.

        Returns:
            list[str]: Sorted unique webhook event type names.
        """
        found: set[str] = set()
        is_webhook_ctx = (
            "webhook" in f"{title} {category}".lower() or "event" in title.lower()
        )

        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if headers_lower and (
                "event" in headers_lower[0]
                or "type" in headers_lower[0]
                or is_webhook_ctx
            ):
                for row in table["rows"]:
                    if not row:
                        continue
                    cell = row[0].strip()
                    if self._SINGLE_UPPER_EVENT_RE.fullmatch(cell):
                        found.add(cell)
                    else:
                        found.update(self._UPPER_EVENT_RE.findall(cell))

        for raw_json in self._extractJsonBlocks(body):
            try:
                payload = json.loads(raw_json)
            except json.JSONDecodeError:
                continue
            if isinstance(payload, dict):
                ev_type = payload.get("type")
                if isinstance(ev_type, str) and self._SINGLE_UPPER_EVENT_RE.fullmatch(
                    ev_type
                ):
                    found.add(ev_type)

        if is_webhook_ctx:
            fence_char = ""
            fence_len = 0
            for line in body.split("\n"):
                fence_char, fence_len, toggled = self._updateFence(
                    line, fence_char, fence_len
                )
                if not toggled and not fence_char:
                    found.update(self._UPPER_EVENT_RE.findall(line))

        return sorted(found)

    def _extractJsonBlocks(self, body: str) -> list[str]:
        """
        Extract fenced JSON code block bodies using stateful fence tracking.

        Args:
            body (str): Section Markdown body.

        Returns:
            list[str]: Extracted code block contents.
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

    def _extractTables(self, body: str) -> list[dict[str, Any]]:
        """
        Extract Markdown pipe tables outside fenced code blocks.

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
            fence_char, fence_len, toggled = self._updateFence(
                lines[idx], fence_char, fence_len
            )
            if toggled or fence_char:
                idx += 1
                continue
            if (
                "|" in lines[idx]
                and idx + 1 < len(lines)
                and self._TABLE_SEP_RE.match(lines[idx + 1].strip())
            ):
                headers = self._splitTableRow(lines[idx])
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
        Split a single Markdown table row on unescaped pipe delimiters.

        Args:
            line (str): Raw table row text.

        Returns:
            list[str]: Cleaned cell strings.
        """
        trimmed = line.strip()
        trimmed = trimmed.removeprefix("|")
        trimmed = trimmed.removesuffix("|")
        return [
            self._cleanText(cell.replace(r"\|", "|"))
            for cell in self._UNESCAPED_PIPE_RE.split(trimmed)
        ]

    def _extractDescription(self, body: str) -> str:
        """
        Extract the first prose paragraph outside tables and code fences.

        Args:
            body (str): Section Markdown body.

        Returns:
            str: Single-line description, or empty string.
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
            if stripped.startswith(("|", "#")) or self._STANDALONE_ROUTE_RE.match(
                stripped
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
        Track opening and closing boundaries for fenced code blocks.

        Args:
            line (str): Current line text.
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
        Construct a category label from the active heading hierarchy.

        Args:
            heading_stack (list[tuple[int, str]]): Active ``(level, title)`` stack.

        Returns:
            str: Category name defaulting to ``"Fourthwall Docs"``.
        """
        if not heading_stack:
            return "Fourthwall Docs"
        titles = [item[1] for item in heading_stack if item[1]]
        if len(titles) <= 2:
            return " - ".join(titles)
        return " - ".join(titles[-2:])

    def _urlToSlug(self, href: str, fallback_title: str) -> str:
        """
        Convert a Mintlify index link URL into a relative path or anchor fragment.

        Args:
            href (str): Link destination URL.
            fallback_title (str): Title used if the URL lacks path and fragment.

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
        Collapse whitespace and strip inline Markdown markers.

        Args:
            text (str): Raw text fragment.

        Returns:
            str: Cleaned single-line string.
        """
        cleaned = re.sub(r"`([^`]+)`", r"\1", text)
        cleaned = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", cleaned)
        cleaned = re.sub(r"\s+", " ", cleaned)
        return cleaned.strip()

    def _slugify(self, value: str) -> str:
        """
        Convert text into a lowercase URL-safe anchor slug.

        Args:
            value (str): Input string.

        Returns:
            str: Normalized slug string.
        """
        lowered = self._NON_SLUG_RE.sub("", value.lower()).strip()
        slug = self._WS_OR_DASH_RE.sub("-", lowered).strip("-")
        return slug or "section"

    def _uniqueEndpointName(
        self, title: str, category: str, existing: dict[str, Any]
    ) -> str:
        """
        Disambiguate duplicate endpoint names using category prefixes and suffixes.

        Args:
            title (str): Candidate endpoint name.
            category (str): Parent category label.
            existing (dict[str, Any]): Registered endpoints dictionary.

        Returns:
            str: Unique endpoint name.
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
    parser = FourthwallParser()
    parser.main()
