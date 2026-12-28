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
Parser for StreamElements Astro Starlight HTML and Markdown or MDX developer
documentation pages, including WebSocket message frames.
"""

import json
from pathlib import Path
import re
import sys
from typing import Any

from bs4 import BeautifulSoup, Tag

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class StreamElementsParser(BaseParser):
    """
    Parser for StreamElements Astro Starlight HTML pages and Markdown or MDX
    documentation sources, capturing REST endpoints, tables, and WebSocket frames.
    """

    _HEADING_RE = re.compile(
        r"^(#{1,6})\s+(.+?)(?:\s+\{(?::\s*)?#([a-zA-Z0-9_.-]+)\})?\s*$"
    )
    _FENCE_OPEN_RE = re.compile(r"^\s*(`{3,}|~{3,})(.*)$")
    _TABLE_SEP_RE = re.compile(r"^\|[\s:|-]+\|?\s*$")
    _UNESCAPED_PIPE_RE = re.compile(r"(?<!\\)\|")
    _MDX_IMPORT_EXPORT_RE = re.compile(r"^\s*(?:import|export)\s+")
    _JSX_TAG_RE = re.compile(r"^\s*</?[A-Z][A-Za-z0-9.]*(?:\s+[^>]*)?/?>\s*$")
    _TAB_ITEM_RE = re.compile(r"<TabItem[^>]*\blabel=['\"]([^'\"]+)['\"][^>]*>")
    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s`\"',;)]+)"
    )
    _TOPIC_RE = re.compile(r"\bchannel\.[a-z][a-z0-9_.-]*\b")
    _FRAME_NAMES = ("welcome", "subscribe", "unsubscribe", "message", "error", "ping", "pong")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse StreamElements Starlight HTML or Markdown/MDX documentation into
        ``toc`` and ``endpoints``.

        Args:
            data (str): Printable HTML, Markdown, or MDX documentation content.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        if self._looksLikeHtml(data):
            return self._parseStarlightHtml(data)
        return self._parseMarkdown(data)

    def _looksLikeHtml(self, data: str) -> bool:
        """
        Determine whether input text is HTML rather than Markdown or MDX.

        Args:
            data (str): Input document text.

        Returns:
            bool: ``True`` when the text appears to be an HTML document or fragment.
        """
        stripped = data.lstrip()
        if stripped.startswith("<!DOCTYPE") or stripped.startswith("<html"):
            return True
        if re.search(r"<(?:main|article|body|h[1-6]|div)\b", data, re.IGNORECASE):
            return True
        return False

    def _parseStarlightHtml(self, html: str) -> dict[str, Any]:
        """
        Parse an Astro Starlight HTML documentation page with ``html5lib``.

        Args:
            html (str): HTML document text.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(["script", "style", "noscript", "svg"]):
            tag.decompose()
        for anchor in soup.find_all("a", class_="sl-anchor-link"):
            anchor.decompose()
        for sr_only in soup.find_all(class_="sr-only"):
            sr_only.decompose()

        main_tag = soup.find("main")
        root = (
            (main_tag.find(class_="sl-markdown-content") if main_tag else None)
            or soup.find(class_="sl-markdown-content")
            or soup.find("article")
            or main_tag
            or soup.find("body")
            or soup
        )

        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        default_category = "Documentation"
        h1_tag = next((h for h in headings if h.name == "h1"), None)
        if h1_tag:
            default_category = self._cleanText(h1_tag.get_text(" ", strip=True))

        has_non_h1 = any(h.name != "h1" for h in headings)
        current_h2: str | None = None

        for heading in headings:
            level = int(heading.name[1])
            title = self._cleanText(heading.get_text(" ", strip=True))
            if not title:
                continue

            slug_id = self._extractHeadingId(heading)
            slug = f"#{slug_id or self._slugify(title)}"
            siblings = self._collectHtmlSiblings(heading)
            text_body = " ".join(s.get_text(" ", strip=True) for s in siblings)
            code_blocks = [
                code.get_text("\n", strip=True)
                for s in siblings
                for code in ([s] if s.name == "pre" else s.find_all("pre"))
            ]
            tables = self._extractHtmlTables(siblings)
            description = self._extractHtmlDescription(siblings)
            route = self._extractRoute(f"{title} {text_body}")
            frames, topics = self._extractWsFrames(
                title, text_body, code_blocks
            )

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

            self._addEndpoint(
                ret=ret,
                category=category,
                title=title,
                slug=slug,
                description=description,
                route=route,
                tables=tables,
                frames=frames,
                topics=topics,
                source_type="starlight_html",
            )

        return ret

    def _extractHeadingId(self, heading: Tag) -> str | None:
        """
        Read an anchor ``id`` from a heading or its Starlight heading wrapper.

        Args:
            heading (Tag): BeautifulSoup heading tag.

        Returns:
            str | None: Element ``id`` when available, otherwise ``None``.
        """
        heading_id = heading.get("id")
        if isinstance(heading_id, str) and heading_id.strip():
            return heading_id.strip()
        parent = heading.parent
        if isinstance(parent, Tag):
            classes = parent.get("class") or []
            if "sl-heading-wrapper" in classes:
                parent_id = parent.get("id")
                if isinstance(parent_id, str) and parent_id.strip():
                    return parent_id.strip()
        return None

    def _collectHtmlSiblings(self, heading: Tag) -> list[Tag]:
        """
        Collect HTML sibling elements following a heading until the next heading.

        When Starlight wraps a heading in ``.sl-heading-wrapper``, traversal begins
        from that wrapper so body siblings are captured accurately.

        Args:
            heading (Tag): Heading tag starting the section.

        Returns:
            list[Tag]: Sibling tags belonging to the heading section.
        """
        start: Tag = heading
        parent = heading.parent
        if isinstance(parent, Tag) and "sl-heading-wrapper" in (parent.get("class") or []):
            start = parent

        siblings: list[Tag] = []
        for sibling in start.find_next_siblings():
            if not isinstance(sibling, Tag):
                continue
            if sibling.name in ("h1", "h2", "h3", "h4", "h5", "h6"):
                break
            if "sl-heading-wrapper" in (sibling.get("class") or []):
                break
            siblings.append(sibling)
        return siblings

    def _extractHtmlTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract structured tables from HTML section siblings.

        Args:
            siblings (list[Tag]): Section sibling tags.

        Returns:
            list[dict[str, Any]]: Parsed tables with ``headers`` and ``rows``.
        """
        tables: list[dict[str, Any]] = []
        for sibling in siblings:
            table_tags = (
                [sibling] if sibling.name == "table" else sibling.find_all("table")
            )
            for table in table_tags:
                headers: list[str] = []
                thead = table.find("thead")
                if thead:
                    headers = [
                        self._cleanText(cell.get_text(" ", strip=True))
                        for cell in thead.find_all(["th", "td"])
                    ]
                rows: list[list[str]] = []
                row_container = table.find("tbody") or table
                for tr in row_container.find_all("tr"):
                    cells = tr.find_all(["th", "td"])
                    if not cells:
                        continue
                    values = [
                        self._cleanText(cell.get_text(" ", strip=True))
                        for cell in cells
                    ]
                    if not headers and all(cell.name == "th" for cell in cells):
                        headers = values
                        continue
                    rows.append(values)
                if headers or rows:
                    tables.append({"headers": headers, "rows": rows})
        return tables

    def _extractHtmlDescription(self, siblings: list[Tag]) -> str:
        """
        Extract the first non-empty paragraph description from HTML siblings.

        Args:
            siblings (list[Tag]): Section sibling tags.

        Returns:
            str: Concise description text, or empty string.
        """
        for sibling in siblings:
            if sibling.name == "p":
                text = self._cleanText(sibling.get_text(" ", strip=True))
                if text:
                    return text
            if sibling.name in ("div", "aside", "section"):
                p = sibling.find("p")
                if p:
                    text = self._cleanText(p.get_text(" ", strip=True))
                    if text:
                        return text
        return ""

    def _parseMarkdown(self, data: str) -> dict[str, Any]:
        """
        Parse StreamElements Markdown or MDX documentation text.

        Args:
            data (str): Markdown or MDX content.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        frontmatter, body = self._stripFrontmatter(data)
        lines = body.replace("\r\n", "\n").replace("\r", "\n").split("\n")
        sections = self._splitMarkdownSections(lines)
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        default_category = frontmatter.get("title") or "Documentation"
        if not sections:
            return ret

        h1_title = next((s["title"] for s in sections if s["level"] == 1), None)
        if h1_title:
            default_category = h1_title
        has_non_h1 = any(s["level"] >= 2 for s in sections)
        current_h2: str | None = None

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

            code_blocks = self._extractJsonBlocks(sec_body)
            tables = self._extractMarkdownTables(sec_body)
            description = self._extractMarkdownDescription(sec_body)
            route = self._extractRoute(f"{title}\n{sec_body}")
            frames, topics = self._extractWsFrames(title, sec_body, code_blocks)

            self._addEndpoint(
                ret=ret,
                category=category,
                title=title,
                slug=section["slug"],
                description=description,
                route=route,
                tables=tables,
                frames=frames,
                topics=topics,
                source_type="markdown",
            )

        return ret

    def _stripFrontmatter(self, text: str) -> tuple[dict[str, str], str]:
        """
        Strip optional YAML frontmatter from a Markdown or MDX document.

        Args:
            text (str): Raw document text.

        Returns:
            tuple[dict[str, str], str]: Frontmatter key-value pairs and body text.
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
        meta: dict[str, str] = {}
        for line in raw_meta.split("\n"):
            if ":" in line:
                key, _, value = line.partition(":")
                meta[key.strip().lower()] = value.strip().strip("'\"")
        return meta, body

    def _splitMarkdownSections(self, lines: list[str]) -> list[dict[str, Any]]:
        """
        Split Markdown/MDX lines into heading sections, skipping MDX boilerplate.

        Args:
            lines (list[str]): Document lines with frontmatter removed.

        Returns:
            list[dict[str, Any]]: Ordered list of section dictionaries.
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
                if self._MDX_IMPORT_EXPORT_RE.match(line):
                    continue
                tab_match = self._TAB_ITEM_RE.search(line)
                if tab_match and current is not None:
                    current["lines"].append(tab_match.group(1))
                    continue
                if self._JSX_TAG_RE.match(line):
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

    def _extractJsonBlocks(self, body: str) -> list[str]:
        """
        Extract fenced JSON code block bodies using stateful fence tracking.

        Args:
            body (str): Section Markdown/MDX body.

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
                    capture = info in ("", "json", "javascript", "js", "jsonc")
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

    def _extractMarkdownTables(self, body: str) -> list[dict[str, Any]]:
        """
        Extract Markdown pipe tables outside fenced code blocks.

        Args:
            body (str): Section Markdown body.

        Returns:
            list[dict[str, Any]]: Parsed table objects.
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
        Split a Markdown table row on unescaped pipe delimiters.

        Args:
            line (str): Raw table row.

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

    def _extractMarkdownDescription(self, body: str) -> str:
        """
        Extract the first prose paragraph from a Markdown/MDX section body.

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
            if stripped.startswith("|") or stripped.startswith("#"):
                if paragraph:
                    break
                continue
            paragraph.append(stripped)
        return self._cleanText(" ".join(paragraph))

    def _extractRoute(self, text: str) -> tuple[str, str] | None:
        """
        Extract an HTTP method and path from text when present.

        Args:
            text (str): Section heading and body text.

        Returns:
            tuple[str, str] | None: ``(method, path)`` tuple or ``None``.
        """
        match = self._HTTP_ROUTE_RE.search(text)
        if not match:
            return None
        return match.group(1).upper(), match.group(2)

    def _extractWsFrames(
        self, title: str, text_body: str, code_blocks: list[str]
    ) -> tuple[list[str], list[str]]:
        """
        Identify WebSocket message frame types and ``channel.*`` topics.

        Args:
            title (str): Section title.
            text_body (str): Plain section text.
            code_blocks (list[str]): Code block contents from the section.

        Returns:
            tuple[list[str], list[str]]: Sorted ``(frame_types, topics)`` lists.
        """
        frames: set[str] = set()
        topics: set[str] = set()

        combined = f"{title}\n{text_body}\n" + "\n".join(code_blocks)
        for topic_match in self._TOPIC_RE.finditer(combined):
            topics.add(topic_match.group(0))

        title_lower = title.lower()
        for frame in self._FRAME_NAMES:
            if re.search(rf"\b{re.escape(frame)}\b", title_lower):
                if (
                    "frame" in combined.lower()
                    or "websocket" in combined.lower()
                    or "type" in combined.lower()
                    or topics
                ):
                    frames.add(frame)

        for block in code_blocks:
            stripped = block.strip()
            if not stripped.startswith("{"):
                continue
            try:
                payload = json.loads(stripped)
            except json.JSONDecodeError:
                continue
            if isinstance(payload, dict):
                frame_type = payload.get("type")
                if isinstance(frame_type, str) and frame_type.strip():
                    frames.add(frame_type.strip())
                topic = payload.get("topic")
                if isinstance(topic, str) and topic.strip():
                    topics.add(topic.strip())
                data_obj = payload.get("data")
                if isinstance(data_obj, dict):
                    nested_topic = data_obj.get("topic")
                    if isinstance(nested_topic, str) and nested_topic.strip():
                        topics.add(nested_topic.strip())

        return sorted(frames), sorted(topics)

    def _addEndpoint(
        self,
        ret: dict[str, Any],
        category: str,
        title: str,
        slug: str,
        description: str,
        route: tuple[str, str] | None,
        tables: list[dict[str, Any]],
        frames: list[str],
        topics: list[str],
        source_type: str,
    ) -> None:
        """
        Insert a normalized endpoint entry into ``ret["toc"]`` and ``ret["endpoints"]``.

        Args:
            ret (dict[str, Any]): Output accumulator dictionary.
            category (str): TOC category name.
            title (str): Raw heading title.
            slug (str): Anchor slug.
            description (str): Section summary text.
            route (tuple[str, str] | None): Optional HTTP ``(method, path)``.
            tables (list[dict[str, Any]]): Extracted tables.
            frames (list[str]): Detected WebSocket frame types.
            topics (list[str]): Detected WebSocket topic names.
            source_type (str): Source format marker.
        """
        endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
        toc_entry: dict[str, str] = {"endpoint": endpoint_name}
        if description:
            toc_entry["description"] = description
        ret["toc"].setdefault(category, []).append(toc_entry)

        entry: dict[str, Any] = {
            "slug": slug,
            "category": category,
            "source_type": source_type,
        }
        if description:
            entry["description"] = description
        if route:
            entry["method"] = route[0]
            entry["path"] = route[1]
            entry["kind"] = "rest"
        elif frames or topics:
            entry["kind"] = "websocket"
        else:
            entry["kind"] = "doc"
        if frames:
            entry["ws_frames"] = frames
        if topics:
            entry["ws_topics"] = topics
        if tables:
            entry["tables"] = tables
        ret["endpoints"][endpoint_name] = entry

    def _updateFence(
        self, line: str, fence_char: str, fence_len: int
    ) -> tuple[str, int, bool]:
        """
        Track fenced code block boundaries for Markdown/MDX lines.

        Args:
            line (str): Current line text.
            fence_char (str): Active fence delimiter character or empty string.
            fence_len (int): Opening fence length.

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

    def _cleanText(self, text: str) -> str:
        """
        Collapse whitespace and remove inline Markdown formatting markers.

        Args:
            text (str): Raw text fragment.

        Returns:
            str: Cleaned single-line text.
        """
        cleaned = re.sub(r"`([^`]+)`", r"\1", text)
        cleaned = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", cleaned)
        cleaned = re.sub(r"\s+", " ", cleaned)
        return cleaned.strip()

    def _slugify(self, title: str) -> str:
        """
        Build a URL-safe anchor slug from heading text.

        Args:
            title (str): Heading title.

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
    parser = StreamElementsParser()
    parser.main()
