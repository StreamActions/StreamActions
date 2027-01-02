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
Dual-format parser for Mastodon Hugo HTML documentation pages and Markdown
sources.
"""

import json
import re
import sys
from pathlib import Path
from typing import Any

from bs4 import BeautifulSoup, Tag

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class MastodonParser(BaseParser):
    """
    Parser for Mastodon Hugo HTML and Markdown documentation extracting
    ``/api/v1/...``, ``/api/v2/...``, and
    ``/.well-known/oauth-authorization-server`` endpoints, OAuth scopes,
    parameters, and response entity fields.
    """

    _HTML_TAG_RE = re.compile(
        r"<\s*(?:!doctype|html|head|body|main|article|div|section|h[1-6])\b",
        re.IGNORECASE,
    )
    _HEADING_RE = re.compile(r"^(#{1,6})\s+(.+?)\s*#*\s*$")
    _FENCE_RE = re.compile(r"^\s*(`{3,}|~{3,})")
    _HTTP_ROUTE_RE = re.compile(
        r"(?:(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+)?"
        r"((?:/api/v[12]/[^\s<\"'`),;]+|/\.well-known/oauth-authorization-server[^\s<\"'`),;]*|/oauth/[^\s<\"'`),;]+))"
    )
    _SCOPE_TOKEN_RE = re.compile(
        r"\b((?:read|write|admin(?::read|:write)?)(?::[a-z][a-z0-9_]*)*|follow|push|profile|crypto)\b"
    )
    _SCOPE_LINE_RE = re.compile(r"\boauth\s*(?:scope)?s?\b", re.IGNORECASE)
    _TABLE_SEP_RE = re.compile(r"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)+\|?\s*$")
    _BULLET_FIELD_RE = re.compile(r"^\s*[-*]\s+`([^`]+)`\s*(?:[:\-–]\s*(.*))?$")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse Mastodon Hugo HTML or Markdown documentation into ``toc`` and
        ``endpoints``.

        Args:
            data (str): Printable HTML or Markdown document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        if self._HTML_TAG_RE.search(data):
            return self._parseHtml(data)
        return self._parseMarkdown(data)

    def _parseHtml(self, html: str) -> dict[str, Any]:
        """
        Parse Mastodon Hugo HTML pages using ``html5lib`` and BeautifulSoup
        ``find``/``find_all`` queries.

        Args:
            html (str): Printable HTML document text.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(
            ["script", "style", "noscript", "nav", "footer", "svg"]
        ):
            tag.decompose()
        for anchor in soup.find_all("a", class_="anchor"):
            anchor.decompose()

        root = (
            soup.find("article")
            or soup.find("main")
            or soup.find(class_="td-content")
            or soup.find(class_="book-post")
            or soup.find(class_="content")
            or soup.find("body")
            or soup
        )
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        has_non_h1 = any(h.name != "h1" for h in headings)
        default_category = "Mastodon"
        current_h2: str | None = None

        for heading in headings:
            level = int(heading.name[1])
            title = self._cleanHeadingTitle(heading.get_text(" ", strip=True))
            if not title:
                continue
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

            siblings = self._collectSiblings(heading)
            raw_text = "\n".join(s.get_text(" ", strip=True) for s in siblings)
            code_blocks = [
                code.get_text("\n", strip=True)
                for sibling in siblings
                for code in (
                    [sibling] if sibling.name == "pre" else sibling.find_all("pre")
                )
            ]
            tables = self._extractHtmlTables(siblings)
            dl_items = self._extractDefinitionLists(siblings)
            description = self._extractHtmlDescription(siblings)
            combined_text = f"{title}\n{raw_text}\n" + "\n".join(code_blocks)
            route_match = self._HTTP_ROUTE_RE.search(combined_text)
            oauth_scopes = self._extractScopes(raw_text, tables)
            parameters, entity_fields = self._classifyFields(
                title, category, tables, dl_items, code_blocks
            )
            slug_id = heading.get("id")
            slug = (
                f"#{slug_id.strip()}"
                if isinstance(slug_id, str) and slug_id.strip()
                else f"#{self._slugify(title)}"
            )
            self._registerEntry(
                ret,
                title=title,
                category=category,
                slug=slug,
                source_type="hugo-html",
                description=description,
                route_match=route_match,
                oauth_scopes=oauth_scopes,
                parameters=parameters,
                entity_fields=entity_fields,
                tables=tables,
            )

        return ret

    def _parseMarkdown(self, data: str) -> dict[str, Any]:
        """
        Parse Mastodon Markdown sources, stripping YAML or TOML frontmatter.

        Args:
            data (str): Printable Markdown text.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        front_title, content = self._stripFrontmatter(data)
        sections = self._splitMarkdownSections(content)
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not sections:
            return ret

        has_non_h1 = any(section["level"] > 1 for section in sections)
        default_category = front_title or "Mastodon"
        current_h2: str | None = None

        for section in sections:
            level = section["level"]
            title = self._cleanHeadingTitle(section["title"])
            if not title:
                continue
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

            body_lines: list[str] = section["lines"]
            code_blocks = self._extractMarkdownCodeBlocks(body_lines)
            body_text = "\n".join(body_lines)
            tables = self._extractMarkdownTables(body_lines)
            bullet_items = self._extractMarkdownBullets(body_lines)
            description = self._extractMarkdownDescription(body_lines)
            combined_text = f"{title}\n{body_text}"
            route_match = self._HTTP_ROUTE_RE.search(combined_text)
            oauth_scopes = self._extractScopes(body_text, tables)
            parameters, entity_fields = self._classifyFields(
                title, category, tables, bullet_items, code_blocks
            )
            self._registerEntry(
                ret,
                title=title,
                category=category,
                slug=f"#{self._slugify(title)}",
                source_type="markdown",
                description=description,
                route_match=route_match,
                oauth_scopes=oauth_scopes,
                parameters=parameters,
                entity_fields=entity_fields,
                tables=tables,
            )

        return ret

    def _registerEntry(
        self,
        ret: dict[str, Any],
        title: str,
        category: str,
        slug: str,
        source_type: str,
        description: str,
        route_match: re.Match[str] | None,
        oauth_scopes: list[str],
        parameters: list[dict[str, str]],
        entity_fields: list[dict[str, str]],
        tables: list[dict[str, Any]],
    ) -> None:
        """
        Insert a normalized Mastodon endpoint record into ``toc`` and
        ``endpoints``.

        Args:
            ret (dict[str, Any]): Output accumulator dictionary.
            title (str): Raw heading title.
            category (str): Parent category label.
            slug (str): Anchor fragment starting with ``#``.
            source_type (str): Source format tag.
            description (str): Section summary text.
            route_match (re.Match[str] | None): Matched HTTP route if present.
            oauth_scopes (list[str]): Extracted OAuth scope strings.
            parameters (list[dict[str, str]]): Request parameters.
            entity_fields (list[dict[str, str]]): Response entity fields.
            tables (list[dict[str, Any]]): Raw parsed tables.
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
        if route_match:
            method = (route_match.group(1) or "GET").upper()
            path_val = route_match.group(2).rstrip(".,;:)")
            entry["method"] = method
            entry["path"] = path_val
            if "/.well-known/" in path_val:
                entry["api_version"] = "oauth-discovery"
                entry["kind"] = "oauth"
            elif path_val.startswith("/api/v2/"):
                entry["api_version"] = "v2"
                entry["kind"] = "rest"
            elif path_val.startswith("/api/v1/"):
                entry["api_version"] = "v1"
                entry["kind"] = "rest"
            else:
                entry["kind"] = "oauth"
        elif entity_fields and not parameters:
            entry["kind"] = "entity"
        else:
            entry["kind"] = "doc"
        if oauth_scopes:
            entry["oauth_scopes"] = oauth_scopes
        if parameters:
            entry["parameters"] = parameters
        if entity_fields:
            entry["entity_fields"] = entity_fields
        if tables:
            entry["tables"] = tables
        ret["endpoints"][endpoint_name] = entry

    def _stripFrontmatter(self, data: str) -> tuple[str | None, str]:
        """
        Remove leading YAML (``---``) or TOML (``+++``) frontmatter and capture
        an optional ``title`` value.

        Args:
            data (str): Raw Markdown document text.

        Returns:
            tuple[str | None, str]: Tuple of ``(frontmatter_title, body)``.
        """
        normalized = data.replace("\r\n", "\n").replace("\r", "\n")
        for delimiter in ("---", "+++"):
            prefix = f"{delimiter}\n"
            marker = f"\n{delimiter}\n"
            if normalized.startswith(prefix):
                end_idx = normalized.find(marker, len(prefix))
                if end_idx != -1:
                    front = normalized[len(prefix) : end_idx]
                    title_match = re.search(
                        r'^\s*title\s*[:=]\s*["\']?([^"\'\n]+)["\']?\s*$',
                        front,
                        re.MULTILINE,
                    )
                    title = (
                        self._cleanText(title_match.group(1)) if title_match else None
                    )
                    return title, normalized[end_idx + len(marker) :]
        return None, normalized

    def _splitMarkdownSections(self, markdown: str) -> list[dict[str, Any]]:
        """
        Split Markdown text into heading-scoped sections while ignoring
        headings inside fenced code blocks.

        Args:
            markdown (str): Normalized Markdown text.

        Returns:
            list[dict[str, Any]]: Ordered section records.
        """
        sections: list[dict[str, Any]] = []
        current: dict[str, Any] | None = None
        fence_char: str | None = None
        fence_len = 0

        for line in markdown.split("\n"):
            fence_match = self._FENCE_RE.match(line)
            if fence_match:
                marker = fence_match.group(1)
                if fence_char is None:
                    fence_char = marker[0]
                    fence_len = len(marker)
                elif marker[0] == fence_char and len(marker) >= fence_len:
                    fence_char = None
                    fence_len = 0
                if current is not None:
                    current["lines"].append(line)
                continue

            if fence_char is None:
                heading_match = self._HEADING_RE.match(line)
                if heading_match:
                    current = {
                        "level": len(heading_match.group(1)),
                        "title": heading_match.group(2),
                        "lines": [],
                    }
                    sections.append(current)
                    continue

            if current is not None:
                current["lines"].append(line)

        return sections

    def _extractMarkdownCodeBlocks(self, lines: list[str]) -> list[str]:
        """
        Extract fenced code block contents from Markdown section lines.

        Args:
            lines (list[str]): Section body lines.

        Returns:
            list[str]: Code block text payloads.
        """
        blocks: list[str] = []
        buffer: list[str] = []
        fence_char: str | None = None
        fence_len = 0
        for line in lines:
            fence_match = self._FENCE_RE.match(line)
            if fence_match:
                marker = fence_match.group(1)
                if fence_char is None:
                    fence_char = marker[0]
                    fence_len = len(marker)
                    buffer = []
                elif marker[0] == fence_char and len(marker) >= fence_len:
                    blocks.append("\n".join(buffer))
                    fence_char = None
                    fence_len = 0
                continue
            if fence_char is not None:
                buffer.append(line)
        return blocks

    def _extractMarkdownTables(self, lines: list[str]) -> list[dict[str, Any]]:
        """
        Extract Markdown pipe tables from section lines.

        Args:
            lines (list[str]): Section body lines.

        Returns:
            list[dict[str, Any]]: Parsed tables with ``headers`` and ``rows``.
        """
        tables: list[dict[str, Any]] = []
        idx = 0
        total = len(lines)
        while idx + 1 < total:
            if "|" in lines[idx] and self._TABLE_SEP_RE.match(lines[idx + 1]):
                headers = self._splitTableRow(lines[idx])
                rows: list[list[str]] = []
                idx += 2
                while idx < total and "|" in lines[idx] and lines[idx].strip():
                    rows.append(self._splitTableRow(lines[idx]))
                    idx += 1
                if headers or rows:
                    tables.append({"headers": headers, "rows": rows})
                continue
            idx += 1
        return tables

    def _splitTableRow(self, row: str) -> list[str]:
        """
        Split a Markdown pipe table row into trimmed cells.

        Args:
            row (str): Single pipe-delimited row.

        Returns:
            list[str]: Cleaned cell strings.
        """
        stripped = row.strip()
        stripped = stripped.removeprefix("|")
        stripped = stripped.removesuffix("|")
        return [self._cleanText(cell.strip("` ")) for cell in stripped.split("|")]

    def _extractMarkdownBullets(self, lines: list[str]) -> list[dict[str, str]]:
        """
        Extract code-labeled bullet entries from Markdown sections.

        Args:
            lines (list[str]): Section body lines.

        Returns:
            list[dict[str, str]]: Parsed field entries with ``name`` and optional
            ``description``.
        """
        items: list[dict[str, str]] = []
        in_fence = False
        for line in lines:
            if self._FENCE_RE.match(line):
                in_fence = not in_fence
                continue
            if in_fence:
                continue
            match = self._BULLET_FIELD_RE.match(line)
            if match:
                record: dict[str, str] = {"name": self._cleanText(match.group(1))}
                if match.group(2):
                    record["description"] = self._cleanText(match.group(2))
                items.append(record)
        return items

    def _extractMarkdownDescription(self, lines: list[str]) -> str:
        """
        Extract the first prose paragraph line from a Markdown section.

        Args:
            lines (list[str]): Section body lines.

        Returns:
            str: Cleaned description text, or an empty string.
        """
        in_fence = False
        for raw_line in lines:
            stripped = raw_line.strip()
            if self._FENCE_RE.match(stripped):
                in_fence = not in_fence
                continue
            if in_fence or not stripped or stripped.startswith(("|", "-", "*", ">")):
                continue
            if self._HTTP_ROUTE_RE.fullmatch(stripped.strip("` ")):
                continue
            return self._cleanText(stripped.replace("`", ""))
        return ""

    def _extractScopes(self, text: str, tables: list[dict[str, Any]]) -> list[str]:
        """
        Extract Mastodon OAuth scopes from scope-labeled lines and tables.

        Args:
            text (str): Section body text.
            tables (list[dict[str, Any]]): Parsed section tables.

        Returns:
            list[str]: Sorted unique OAuth scope strings.
        """
        scopes: set[str] = set()
        for line in text.splitlines():
            if self._SCOPE_LINE_RE.search(line):
                for match in self._SCOPE_TOKEN_RE.finditer(line):
                    scopes.add(match.group(1))
        for table in tables:
            headers = [h.lower() for h in table["headers"]]
            for idx, header in enumerate(headers):
                if "scope" in header:
                    for row in table["rows"]:
                        if idx < len(row):
                            for match in self._SCOPE_TOKEN_RE.finditer(row[idx]):
                                scopes.add(match.group(1))
        return sorted(scopes)

    def _classifyFields(
        self,
        title: str,
        category: str,
        tables: list[dict[str, Any]],
        listed_items: list[dict[str, str]],
        code_blocks: list[str],
    ) -> tuple[list[dict[str, str]], list[dict[str, str]]]:
        """
        Separate extracted tables, list items, and JSON samples into request
        parameters and response entity fields.

        Args:
            title (str): Section heading title.
            category (str): Parent category label.
            tables (list[dict[str, Any]]): Parsed tables.
            listed_items (list[dict[str, str]]): Definition list or bullet items.
            code_blocks (list[str]): Preformatted or fenced code blocks.

        Returns:
            tuple[list[dict[str, str]], list[dict[str, str]]]: Tuple of
            ``(parameters, entity_fields)``.
        """
        parameters: list[dict[str, str]] = []
        entity_fields: list[dict[str, str]] = []
        seen_params: set[str] = set()
        seen_fields: set[str] = set()
        context = f"{category} {title}".lower()
        default_is_entity = any(
            token in context for token in ("attribute", "response", "entity", "returns")
        )

        for table in tables:
            headers = [h.lower() for h in table["headers"]]
            if not headers:
                continue
            target_is_entity = (
                any(token in headers[0] for token in ("attribute", "field", "property"))
                or default_is_entity
            )
            target_is_param = any(
                token in headers[0]
                for token in ("parameter", "param", "header", "query")
            )
            for row in table["rows"]:
                if not row or not row[0]:
                    continue
                record: dict[str, str] = {"name": row[0]}
                for idx, header in enumerate(headers[1:], start=1):
                    if idx < len(row) and row[idx]:
                        if "type" in header:
                            record["type"] = row[idx]
                        elif "desc" in header:
                            record["description"] = row[idx]
                if target_is_param or not target_is_entity:
                    if record["name"] not in seen_params:
                        seen_params.add(record["name"])
                        parameters.append(record)
                else:
                    if record["name"] not in seen_fields:
                        seen_fields.add(record["name"])
                        entity_fields.append(record)

        for item in listed_items:
            name = item["name"]
            if default_is_entity:
                if name not in seen_fields:
                    seen_fields.add(name)
                    entity_fields.append(item)
            else:
                if name not in seen_params:
                    seen_params.add(name)
                    parameters.append(item)

        for block in code_blocks:
            stripped = block.strip()
            if not stripped.startswith("{"):
                continue
            try:
                payload = json.loads(stripped)
            except json.JSONDecodeError:
                continue
            if isinstance(payload, dict):
                for key in sorted(payload):
                    if key not in seen_fields:
                        seen_fields.add(key)
                        entity_fields.append(
                            {
                                "name": str(key),
                                "type": type(payload[key]).__name__,
                            }
                        )

        return parameters, entity_fields

    def _collectSiblings(self, heading: Tag) -> list[Tag]:
        """
        Collect HTML sibling tags following a heading up to the next heading.

        Args:
            heading (Tag): Starting heading tag.

        Returns:
            list[Tag]: Section sibling tags.
        """
        siblings: list[Tag] = []
        for sibling in heading.find_next_siblings():
            if not isinstance(sibling, Tag):
                continue
            if sibling.name in ("h1", "h2", "h3", "h4", "h5", "h6"):
                break
            siblings.append(sibling)
        return siblings

    def _extractDefinitionLists(self, siblings: list[Tag]) -> list[dict[str, str]]:
        """
        Extract term/description pairs from HTML ``<dl>`` elements.

        Args:
            siblings (list[Tag]): Section sibling tags.

        Returns:
            list[dict[str, str]]: Extracted item dictionaries.
        """
        items: list[dict[str, str]] = []
        for sibling in siblings:
            dl_tags = [sibling] if sibling.name == "dl" else sibling.find_all("dl")
            for dl in dl_tags:
                current_term: str | None = None
                for child in dl.find_all(["dt", "dd"]):
                    text = self._cleanText(child.get_text(" ", strip=True))
                    if child.name == "dt":
                        current_term = text
                    elif child.name == "dd" and current_term:
                        items.append({"name": current_term, "description": text})
                        current_term = None
        return items

    def _extractHtmlTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from section sibling tags.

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
        Extract the first non-empty prose paragraph from section siblings.

        Args:
            siblings (list[Tag]): Section sibling tags.

        Returns:
            str: Cleaned description text, or an empty string.
        """
        for sibling in siblings:
            if sibling.name == "p":
                text = self._cleanText(sibling.get_text(" ", strip=True))
                if text:
                    return text
        return ""

    def _cleanHeadingTitle(self, title: str) -> str:
        """
        Clean heading text and strip trailing permalink markers.

        Args:
            title (str): Raw heading string.

        Returns:
            str: Cleaned heading title.
        """
        cleaned = self._cleanText(title)
        return cleaned.rstrip("#¶").strip()

    def _cleanText(self, text: str) -> str:
        """
        Collapse consecutive whitespace in text values.

        Args:
            text (str): Raw text fragment.

        Returns:
            str: Single-line trimmed text.
        """
        return re.sub(r"\s+", " ", text).strip()

    def _slugify(self, value: str) -> str:
        """
        Convert text into a lowercase URL-safe anchor slug.

        Args:
            value (str): Input string.

        Returns:
            str: Normalized slug value.
        """
        lowered = self._NON_SLUG_RE.sub("", value.lower()).strip()
        slug = self._WS_OR_DASH_RE.sub("-", lowered).strip("-")
        return slug or "section"

    def _uniqueEndpointName(
        self, title: str, category: str, existing: dict[str, Any]
    ) -> str:
        """
        Disambiguate duplicate endpoint names using category prefixes and
        numeric suffixes.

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
    parser = MastodonParser()
    parser.main()
