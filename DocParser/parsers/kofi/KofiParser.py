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
Parser for Ko-fi Zendesk Help Center HTML webhook documentation pages.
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


class KofiParser(BaseParser):
    """
    Parser for Ko-fi Zendesk Help Center HTML documentation, extracting webhook
    event types, payload field definitions, and section summaries.
    """

    _KNOWN_EVENTS = ("Donation", "Subscription", "Shop Order", "Commission")
    _FIELD_BULLET_RE = re.compile(
        r"^([a-zA-Z_][a-zA-Z0-9_]*)\s*(?:\(([^)]+)\))?\s*[:\-\u2014]\s*(.+)$"
    )
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, html: str) -> dict[str, Any]:
        """
        Parse a Ko-fi Zendesk Help Center HTML page into ``toc`` and ``endpoints``.

        Args:
            html (str): Printable HTML document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(["script", "style", "noscript", "nav", "footer", "svg"]):
            tag.decompose()

        article_title_tag = soup.find(class_="article-title") or soup.find("h1")
        default_category = (
            self._cleanText(article_title_tag.get_text(" ", strip=True))
            if article_title_tag
            else "Ko-fi Webhooks"
        )
        article_tag = soup.find("article")
        root = (
            soup.find(class_="article-body")
            or (article_tag.find(class_="article-content") if article_tag else None)
            or article_tag
            or soup.find("main")
            or soup.find("body")
            or soup
        )

        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        discovered_events: list[str] = []

        if headings:
            current_h2: str | None = None
            has_non_h1 = any(h.name != "h1" for h in headings)
            for heading in headings:
                level = int(heading.name[1])
                title = self._cleanText(heading.get_text(" ", strip=True))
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
                tables = self._extractTables(siblings)
                fields = self._extractFields(siblings, tables)
                description = self._extractDescription(siblings)
                events = self._extractEventTypes(title, siblings, tables)
                for ev in events:
                    if ev not in discovered_events:
                        discovered_events.append(ev)

                slug_id = heading.get("id")
                slug = (
                    f"#{slug_id.strip()}"
                    if isinstance(slug_id, str) and slug_id.strip()
                    else f"#{self._slugify(title)}"
                )
                endpoint_name = self._uniqueEndpointName(
                    title, category, ret["endpoints"]
                )
                toc_entry: dict[str, str] = {"endpoint": endpoint_name}
                if description:
                    toc_entry["description"] = description
                ret["toc"].setdefault(category, []).append(toc_entry)

                entry: dict[str, Any] = {
                    "slug": slug,
                    "category": category,
                }
                if description:
                    entry["description"] = description
                if fields:
                    entry["fields"] = fields
                if tables:
                    entry["tables"] = tables
                if events:
                    entry["event_types"] = events
                ret["endpoints"][endpoint_name] = entry
        else:
            children = [child for child in root.children if isinstance(child, Tag)]
            tables = self._extractTables(children)
            fields = self._extractFields(children, tables)
            description = self._extractDescription(children)
            discovered_events = self._extractEventTypes(
                default_category, children, tables
            )
            ret["toc"].setdefault(default_category, []).append(
                {"endpoint": default_category}
            )
            entry = {"slug": f"#{self._slugify(default_category)}", "category": default_category}
            if description:
                entry["description"] = description
            if fields:
                entry["fields"] = fields
            if tables:
                entry["tables"] = tables
            if discovered_events:
                entry["event_types"] = discovered_events
            ret["endpoints"][default_category] = entry

        for event_name in discovered_events:
            if event_name in ret["endpoints"]:
                continue
            ev_category = "Webhook Event Types"
            endpoint_name = self._uniqueEndpointName(
                event_name, ev_category, ret["endpoints"]
            )
            ret["toc"].setdefault(ev_category, []).append({"endpoint": endpoint_name})
            ret["endpoints"][endpoint_name] = {
                "slug": f"#event-{self._slugify(event_name)}",
                "category": ev_category,
                "kind": "webhook_event",
                "event_type": event_name,
            }

        return ret

    def _collectSiblings(self, heading: Tag) -> list[Tag]:
        """
        Collect sibling elements following a heading until the next heading.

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

    def _extractTables(self, nodes: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from a list of section tags.

        Args:
            nodes (list[Tag]): Section sibling tags.

        Returns:
            list[dict[str, Any]]: Parsed table objects with ``headers`` and ``rows``.
        """
        tables: list[dict[str, Any]] = []
        for node in nodes:
            table_tags = [node] if node.name == "table" else node.find_all("table")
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

    def _extractFields(
        self, nodes: list[Tag], tables: list[dict[str, Any]]
    ) -> list[dict[str, str]]:
        """
        Extract webhook payload field definitions from tables, lists, and JSON blocks.

        Args:
            nodes (list[Tag]): Section sibling tags.
            tables (list[dict[str, Any]]): Previously extracted HTML tables.

        Returns:
            list[dict[str, str]]: Ordered list of field definition mappings.
        """
        fields: list[dict[str, str]] = []
        seen: set[str] = set()

        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if not headers_lower or not any(
                key in headers_lower[0] for key in ("field", "key", "parameter", "name")
            ):
                continue
            for row in table["rows"]:
                if not row or not row[0]:
                    continue
                field_name = row[0]
                if field_name in seen:
                    continue
                seen.add(field_name)
                item: dict[str, str] = {"name": field_name}
                if len(row) >= 3 and "type" in headers_lower[1]:
                    item["type"] = row[1]
                    item["description"] = row[2]
                elif len(row) >= 2:
                    item["description"] = row[1]
                fields.append(item)

        for node in nodes:
            if node.name in ("ul", "ol"):
                for li in node.find_all("li", recursive=False):
                    parsed = self._parseFieldListItem(li)
                    if parsed and parsed["name"] not in seen:
                        seen.add(parsed["name"])
                        fields.append(parsed)
            elif node.name == "dl":
                for dt in node.find_all("dt", recursive=False):
                    dd = dt.find_next_sibling("dd")
                    field_name = self._cleanText(dt.get_text(" ", strip=True))
                    if field_name and field_name not in seen:
                        seen.add(field_name)
                        fields.append(
                            {
                                "name": field_name,
                                "description": self._cleanText(
                                    dd.get_text(" ", strip=True)
                                )
                                if dd
                                else "",
                            }
                        )

        for node in nodes:
            pre_tags = [node] if node.name == "pre" else node.find_all("pre")
            for pre in pre_tags:
                raw_json = pre.get_text("\n", strip=True)
                try:
                    payload = json.loads(raw_json)
                except json.JSONDecodeError:
                    continue
                if isinstance(payload, dict):
                    for key, value in payload.items():
                        if key not in seen:
                            seen.add(key)
                            fields.append(
                                {"name": key, "type": self._jsonTypeName(value)}
                            )

        return fields

    def _parseFieldListItem(self, li: Tag) -> dict[str, str] | None:
        """
        Parse a bullet list item into a payload field definition when structured.

        Args:
            li (Tag): HTML list item tag.

        Returns:
            dict[str, str] | None: Field descriptor or ``None`` if not a field item.
        """
        text = self._cleanText(li.get_text(" ", strip=True))
        lead = li.find(["code", "strong"])
        if lead:
            candidate_name = self._cleanText(lead.get_text(" ", strip=True))
            if (
                re.fullmatch(r"[a-zA-Z_][a-zA-Z0-9_]*", candidate_name)
                and candidate_name.lower() not in {ev.lower() for ev in self._KNOWN_EVENTS}
            ):
                remainder = text[len(candidate_name) :].lstrip(" :-\u2014")
                return {"name": candidate_name, "description": remainder}
        match = self._FIELD_BULLET_RE.match(text)
        if not match or "_" not in match.group(1):
            return None
        item: dict[str, str] = {
            "name": match.group(1),
            "description": match.group(3).strip(),
        }
        if match.group(2):
            item["type"] = match.group(2).strip()
        return item

    def _extractEventTypes(
        self, title: str, nodes: list[Tag], tables: list[dict[str, Any]]
    ) -> list[str]:
        """
        Extract Ko-fi webhook event types from headings, prose, tables, and JSON.

        Args:
            title (str): Section heading title.
            nodes (list[Tag]): Section sibling tags.
            tables (list[dict[str, Any]]): Extracted section tables.

        Returns:
            list[str]: Ordered unique event type labels.
        """
        events: list[str] = []
        combined_text = f"{title} " + " ".join(
            node.get_text(" ", strip=True) for node in nodes
        )
        for known in self._KNOWN_EVENTS:
            if re.search(rf"\b{re.escape(known)}\b", combined_text, re.IGNORECASE):
                events.append(known)

        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if not headers_lower:
                continue
            if "event" in headers_lower[0] or "type" in headers_lower[0]:
                for row in table["rows"]:
                    if row and row[0] and row[0] not in events:
                        events.append(row[0])

        for node in nodes:
            pre_tags = [node] if node.name == "pre" else node.find_all("pre")
            for pre in pre_tags:
                try:
                    payload = json.loads(pre.get_text("\n", strip=True))
                except json.JSONDecodeError:
                    continue
                if isinstance(payload, dict):
                    ev_type = payload.get("type")
                    if isinstance(ev_type, str) and ev_type.strip() and ev_type not in events:
                        events.append(ev_type.strip())

        return events

    def _extractDescription(self, nodes: list[Tag]) -> str:
        """
        Extract the first non-empty prose paragraph from section tags.

        Args:
            nodes (list[Tag]): Section sibling tags.

        Returns:
            str: Cleaned description text, or empty string.
        """
        for node in nodes:
            if node.name == "p":
                text = self._cleanText(node.get_text(" ", strip=True))
                if text:
                    return text
        return ""

    def _jsonTypeName(self, value: Any) -> str:
        """
        Return a compact JSON type label for a parsed sample value.

        Args:
            value (Any): Parsed JSON value.

        Returns:
            str: JSON type name string.
        """
        if value is None:
            return "null"
        if isinstance(value, bool):
            return "boolean"
        if isinstance(value, int):
            return "integer"
        if isinstance(value, float):
            return "number"
        if isinstance(value, list):
            return "array"
        if isinstance(value, dict):
            return "object"
        return "string"

    def _cleanText(self, text: str) -> str:
        """
        Collapse consecutive whitespace characters in text.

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
            value (str): Input heading or event label.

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
    parser = KofiParser()
    parser.main()
