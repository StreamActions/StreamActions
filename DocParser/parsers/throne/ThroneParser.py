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
Parser for Throne Intercom Help Center HTML webhook documentation covering
Ed25519 signature headers, webhook event types, and payload fields.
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


class ThroneParser(BaseParser):
    """
    Parser for Throne Intercom Help Center HTML pages, extracting Ed25519
    signature headers, webhook event types, and payload field definitions.
    """

    _KNOWN_EVENTS = (
        "gift_purchased",
        "contribution_purchased",
        "gift_crowdfunded",
    )
    _SIG_HEADER_RE = re.compile(
        r"\b(X-[A-Za-z0-9-]+(?:Signature|Timestamp|Ed25519))\b",
        re.IGNORECASE,
    )
    _SNAKE_EVENT_RE = re.compile(
        r"\b([a-z][a-z0-9]*_(?:purchased|crowdfunded|created|updated|deleted|failed|completed|refunded|shipped))\b"
    )
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, html: str) -> dict[str, Any]:
        """
        Parse a Throne Intercom Help Center HTML article into ``toc`` and
        ``endpoints``.

        Args:
            html (str): Printable Intercom HTML document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(
            ["script", "style", "noscript", "nav", "footer", "svg"]
        ):
            tag.decompose()

        title_tag = (
            soup.find(class_="article__title")
            or soup.find(class_="t__h1")
            or soup.find("h1")
        )
        default_category = (
            self._cleanText(title_tag.get_text(" ", strip=True))
            if title_tag
            else "Throne Webhooks"
        )
        root = (
            soup.find(class_="article__body")
            or soup.find(class_="intercom-force-break")
            or soup.find("article")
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
                sig_headers = self._extractSignatureHeaders(title, siblings, tables)
                events = self._extractEventTypes(title, siblings, tables)
                description = self._extractDescription(siblings)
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
                if sig_headers:
                    entry["signature_headers"] = sig_headers
                    entry["signature_algorithm"] = "Ed25519"
                if events:
                    entry["event_types"] = events
                if fields:
                    entry["fields"] = fields
                if tables:
                    entry["tables"] = tables
                ret["endpoints"][endpoint_name] = entry
        else:
            children = [child for child in root.children if isinstance(child, Tag)]
            tables = self._extractTables(children)
            fields = self._extractFields(children, tables)
            sig_headers = self._extractSignatureHeaders(
                default_category, children, tables
            )
            discovered_events = self._extractEventTypes(
                default_category, children, tables
            )
            description = self._extractDescription(children)
            ret["toc"].setdefault(default_category, []).append(
                {"endpoint": default_category}
            )
            entry = {
                "slug": f"#{self._slugify(default_category)}",
                "category": default_category,
            }
            if description:
                entry["description"] = description
            if sig_headers:
                entry["signature_headers"] = sig_headers
                entry["signature_algorithm"] = "Ed25519"
            if discovered_events:
                entry["event_types"] = discovered_events
            if fields:
                entry["fields"] = fields
            if tables:
                entry["tables"] = tables
            ret["endpoints"][default_category] = entry

        for ev in discovered_events:
            if ev in ret["endpoints"]:
                continue
            ev_category = "Webhook Event Types"
            endpoint_name = self._uniqueEndpointName(ev, ev_category, ret["endpoints"])
            ret["toc"].setdefault(ev_category, []).append({"endpoint": endpoint_name})
            ret["endpoints"][endpoint_name] = {
                "slug": f"#event-{self._slugify(ev)}",
                "category": ev_category,
                "kind": "webhook_event",
                "event_type": ev,
            }

        return ret

    def _collectSiblings(self, heading: Tag) -> list[Tag]:
        """
        Collect HTML sibling tags following a heading until the next heading.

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

    def _extractSignatureHeaders(
        self, title: str, nodes: list[Tag], tables: list[dict[str, Any]]
    ) -> list[str]:
        """
        Extract Ed25519 webhook verification header names from section content.

        Args:
            title (str): Section heading title.
            nodes (list[Tag]): Section sibling tags.
            tables (list[dict[str, Any]]): Extracted section tables.

        Returns:
            list[str]: Sorted unique header names.
        """
        headers: dict[str, str] = {}
        combined = f"{title} " + " ".join(
            node.get_text(" ", strip=True) for node in nodes
        )
        for match in self._SIG_HEADER_RE.finditer(combined):
            name = match.group(1)
            headers.setdefault(name.lower(), name)

        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if headers_lower and "header" in headers_lower[0]:
                for row in table["rows"]:
                    if row and row[0]:
                        cell = row[0].strip()
                        if re.fullmatch(r"X-[A-Za-z0-9-]+", cell):
                            headers.setdefault(cell.lower(), cell)

        return sorted(headers.values())

    def _extractEventTypes(
        self, title: str, nodes: list[Tag], tables: list[dict[str, Any]]
    ) -> list[str]:
        """
        Extract Throne webhook event identifiers from text, tables, and JSON samples.

        Args:
            title (str): Section heading title.
            nodes (list[Tag]): Section sibling tags.
            tables (list[dict[str, Any]]): Extracted section tables.

        Returns:
            list[str]: Ordered unique event type identifiers.
        """
        events: list[str] = []
        combined = f"{title} " + " ".join(
            node.get_text(" ", strip=True) for node in nodes
        )
        for known in self._KNOWN_EVENTS:
            if re.search(rf"\b{re.escape(known)}\b", combined, re.IGNORECASE):
                events.append(known)

        for match in self._SNAKE_EVENT_RE.finditer(combined):
            token = match.group(1)
            if token not in events:
                events.append(token)

        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if headers_lower and (
                "event" in headers_lower[0] or "type" in headers_lower[0]
            ):
                for row in table["rows"]:
                    if (
                        row
                        and row[0]
                        and re.fullmatch(r"[a-z][a-z0-9_]+", row[0])
                        and row[0] not in events
                    ):
                        events.append(row[0])

        for node in nodes:
            pre_tags = [node] if node.name == "pre" else node.find_all("pre")
            for pre in pre_tags:
                try:
                    payload = json.loads(pre.get_text("\n", strip=True))
                except json.JSONDecodeError:
                    continue
                if isinstance(payload, dict):
                    for key in ("event", "type", "event_type"):
                        value = payload.get(key)
                        if (
                            isinstance(value, str)
                            and value.strip()
                            and value not in events
                        ):
                            events.append(value.strip())

        return events

    def _extractTables(self, nodes: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from Intercom article section siblings.

        Args:
            nodes (list[Tag]): Section sibling tags.

        Returns:
            list[dict[str, Any]]: Parsed tables with ``headers`` and ``rows``.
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
        Extract webhook payload field definitions from tables, lists, and JSON examples.

        Args:
            nodes (list[Tag]): Section sibling tags.
            tables (list[dict[str, Any]]): Previously extracted HTML tables.

        Returns:
            list[dict[str, str]]: Ordered payload field definitions.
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
                if not row or not row[0] or row[0] in seen:
                    continue
                seen.add(row[0])
                item: dict[str, str] = {"name": row[0]}
                if len(row) >= 3 and "type" in headers_lower[1]:
                    item["type"] = row[1]
                    item["description"] = row[2]
                elif len(row) >= 2:
                    item["description"] = row[1]
                fields.append(item)

        for node in nodes:
            if node.name in ("ul", "ol"):
                for li in node.find_all("li", recursive=False):
                    lead = li.find(["code", "strong"])
                    if not lead:
                        continue
                    name = self._cleanText(lead.get_text(" ", strip=True))
                    if (
                        not re.fullmatch(r"[a-zA-Z_][a-zA-Z0-9_.]*", name)
                        or name in seen
                        or name in self._KNOWN_EVENTS
                    ):
                        continue
                    full_text = self._cleanText(li.get_text(" ", strip=True))
                    description = full_text[len(name) :].lstrip(" :-\u2014")
                    seen.add(name)
                    fields.append({"name": name, "description": description})
            elif node.name == "dl":
                for dt in node.find_all("dt", recursive=False):
                    name = self._cleanText(dt.get_text(" ", strip=True))
                    dd = dt.find_next_sibling("dd")
                    if name and name not in seen:
                        seen.add(name)
                        fields.append(
                            {
                                "name": name,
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
                try:
                    payload = json.loads(pre.get_text("\n", strip=True))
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

    def _extractDescription(self, nodes: list[Tag]) -> str:
        """
        Extract the first non-empty prose paragraph from section sibling tags.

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
        Collapse consecutive whitespace characters in extracted text.

        Args:
            text (str): Raw text fragment.

        Returns:
            str: Trimmed single-line string.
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
    parser = ThroneParser()
    parser.main()
