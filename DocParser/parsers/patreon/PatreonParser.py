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
Parser for Patreon Slate HTML developer documentation covering OAuth2, REST v2
endpoints, JSON:API resources, and webhook trigger events.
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


class PatreonParser(BaseParser):
    """
    Parser for Patreon Middleman/Slate HTML API documentation pages, extracting
    OAuth2 flows, REST v2 routes, JSON:API resource definitions, and webhook triggers.
    """

    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s<\"'`]+)"
    )
    _TRIGGER_EVENT_RE = re.compile(r"\b([a-z][a-z0-9_]*:[a-z][a-z0-9_:]*)\b")
    _NON_TRIGGER_PREFIXES = ("http", "https", "urn", "oauth", "data", "application")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, html: str) -> dict[str, Any]:
        """
        Parse a Patreon Slate HTML documentation page into ``toc`` and ``endpoints``.

        Args:
            html (str): Printable Slate HTML documentation text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary with ``toc`` and
            ``endpoints`` keys.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(["script", "style", "noscript", "svg"]):
            tag.decompose()

        page_wrapper = soup.find(class_="page-wrapper")
        root = (
            (page_wrapper.find(class_="content") if page_wrapper else None)
            or soup.find(class_="content")
            or soup.find("main")
            or soup.find("article")
            or soup.find("body")
            or soup
        )

        headings = root.find_all(["h1", "h2", "h3", "h4"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        current_h1 = "Patreon API"
        current_h2: str | None = None
        discovered_triggers: dict[str, str] = {}

        for idx, heading in enumerate(headings):
            level = int(heading.name[1])
            title = self._cleanText(heading.get_text(" ", strip=True))
            if not title:
                continue

            siblings = self._collectSiblings(heading)
            raw_text = " ".join(s.get_text(" ", strip=True) for s in siblings)
            code_blocks = [
                el.get_text("\n", strip=True)
                for s in siblings
                for el in (
                    [s] if s.name in ("pre", "code") else s.find_all(["pre", "code"])
                )
            ]
            tables = self._extractTables(siblings)
            fields = self._extractFieldsFromTables(tables)
            description = self._extractDescription(siblings)
            route = self._extractRoute(title, code_blocks, raw_text)
            jsonapi_type = self._extractJsonApiType(code_blocks, tables)
            has_child_heading = (
                idx + 1 < len(headings) and int(headings[idx + 1].name[1]) > level
            )

            if level == 1:
                current_h1 = title
                current_h2 = None
                if has_child_heading and not route and not tables:
                    continue
                category = current_h1
            elif level == 2:
                current_h2 = title
                category = current_h1
            else:
                category = current_h2 or current_h1

            triggers = self._extractTriggerEvents(
                title, category, tables, code_blocks, raw_text
            )
            for trigger in triggers:
                discovered_triggers.setdefault(trigger, category)

            kind = self._classifyKind(
                title=title,
                category=category,
                route=route,
                jsonapi_type=jsonapi_type,
                triggers=triggers,
                tables=tables,
            )

            slug_id = heading.get("id")
            slug = (
                f"#{slug_id.strip()}"
                if isinstance(slug_id, str) and slug_id.strip()
                else f"#{self._slugify(title)}"
            )
            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            entry: dict[str, Any] = {
                "slug": slug,
                "category": category,
                "kind": kind,
            }
            if description:
                entry["description"] = description
            if route:
                entry["method"] = route[0]
                entry["path"] = route[1]
            if jsonapi_type:
                entry["jsonapi_type"] = jsonapi_type
            if triggers:
                entry["trigger_events"] = triggers
            if fields:
                entry["fields"] = fields
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        for trigger, _source_category in sorted(discovered_triggers.items()):
            if trigger in ret["endpoints"]:
                continue
            trig_category = "Webhook Triggers"
            trig_name = self._uniqueEndpointName(
                trigger, trig_category, ret["endpoints"]
            )
            ret["toc"].setdefault(trig_category, []).append({"endpoint": trig_name})
            ret["endpoints"][trig_name] = {
                "slug": f"#trigger-{self._slugify(trigger.replace(':', '-'))}",
                "category": trig_category,
                "kind": "webhook_trigger",
                "trigger": trigger,
            }

        return ret

    def _collectSiblings(self, heading: Tag) -> list[Tag]:
        """
        Collect sibling elements between a heading and the next Slate heading.

        Args:
            heading (Tag): Starting heading tag.

        Returns:
            list[Tag]: Sibling tags belonging to the section.
        """
        siblings: list[Tag] = []
        for sibling in heading.find_next_siblings():
            if not isinstance(sibling, Tag):
                continue
            if sibling.name in ("h1", "h2", "h3", "h4"):
                break
            siblings.append(sibling)
        return siblings

    def _extractRoute(
        self, title: str, code_blocks: list[str], raw_text: str
    ) -> tuple[str, str] | None:
        """
        Extract an HTTP method and endpoint path from Slate headings or blocks.

        Args:
            title (str): Section heading title.
            code_blocks (list[str]): Code snippet texts.
            raw_text (str): Combined section text.

        Returns:
            tuple[str, str] | None: ``(method, path)`` tuple or ``None``.
        """
        for candidate in [title, *code_blocks, raw_text]:
            match = self._HTTP_ROUTE_RE.search(candidate)
            if match:
                return match.group(1).upper(), match.group(2)
        return None

    def _extractJsonApiType(
        self, code_blocks: list[str], tables: list[dict[str, Any]]
    ) -> str | None:
        """
        Extract a JSON:API resource ``type`` string from examples or tables.

        Args:
            code_blocks (list[str]): Section code snippets.
            tables (list[dict[str, Any]]): Extracted section tables.

        Returns:
            str | None: Resource type name when detected, otherwise ``None``.
        """
        for block in code_blocks:
            stripped = block.strip()
            if not stripped.startswith("{"):
                continue
            try:
                payload = json.loads(stripped)
            except json.JSONDecodeError:
                continue
            if isinstance(payload, dict):
                data_obj = payload.get("data")
                if isinstance(data_obj, dict) and isinstance(data_obj.get("type"), str):
                    return data_obj["type"].strip()
                if (
                    isinstance(data_obj, list)
                    and data_obj
                    and isinstance(data_obj[0], dict)
                    and isinstance(data_obj[0].get("type"), str)
                ):
                    return data_obj[0]["type"].strip()
        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if not headers_lower:
                continue
            for row in table["rows"]:
                if row and row[0].lower() == "type" and len(row) >= 2 and row[1]:
                    candidate = row[1].strip("`\"' ")
                    if re.fullmatch(r"[a-z][a-z0-9_-]*", candidate):
                        return candidate
        return None

    def _extractTriggerEvents(
        self,
        title: str,
        category: str,
        tables: list[dict[str, Any]],
        code_blocks: list[str],
        raw_text: str,
    ) -> list[str]:
        """
        Extract colon-delimited Patreon webhook trigger names in webhook sections.

        Args:
            title (str): Section heading title.
            category (str): Parent category label.
            tables (list[dict[str, Any]]): Extracted tables.
            code_blocks (list[str]): Code block snippets.
            raw_text (str): Combined section text.

        Returns:
            list[str]: Unique sorted webhook trigger identifiers.
        """
        context = f"{title} {category}".lower()
        is_webhook_context = "webhook" in context or "trigger" in context
        found: set[str] = set()

        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if headers_lower and (
                "trigger" in headers_lower[0]
                or "event" in headers_lower[0]
                or is_webhook_context
            ):
                for row in table["rows"]:
                    if not row:
                        continue
                    for match in self._TRIGGER_EVENT_RE.finditer(row[0]):
                        token = match.group(1)
                        if not token.startswith(self._NON_TRIGGER_PREFIXES):
                            found.add(token)

        if is_webhook_context:
            for candidate in [*code_blocks, raw_text]:
                for match in self._TRIGGER_EVENT_RE.finditer(candidate):
                    token = match.group(1)
                    if not token.startswith(self._NON_TRIGGER_PREFIXES):
                        found.add(token)

        return sorted(found)

    def _classifyKind(
        self,
        title: str,
        category: str,
        route: tuple[str, str] | None,
        jsonapi_type: str | None,
        triggers: list[str],
        tables: list[dict[str, Any]],
    ) -> str:
        """
        Classify a Patreon documentation section into a normalized kind label.

        Args:
            title (str): Section heading title.
            category (str): Parent category label.
            route (tuple[str, str] | None): Optional HTTP ``(method, path)``.
            jsonapi_type (str | None): Optional JSON:API resource type.
            triggers (list[str]): Extracted webhook trigger names.
            tables (list[dict[str, Any]]): Extracted tables.

        Returns:
            str: One of ``"oauth"``, ``"webhook"``, ``"resource"``, ``"rest"``,
            or ``"section"``.
        """
        combined = f"{category} {title}".lower()
        path_lower = route[1].lower() if route else ""
        if (
            "oauth" in combined
            or "/oauth2/token" in path_lower
            or "/oauth2/authorize" in path_lower
        ):
            return "oauth"
        if triggers or "webhook" in combined or "/webhooks" in path_lower:
            return "webhook"
        if (jsonapi_type or "resource" in combined) and not route:
            return "resource"
        if route:
            return "rest"
        if any(
            h.lower() in ("attribute", "attributes", "relationship", "relationships")
            for table in tables
            for h in table["headers"]
        ):
            return "resource"
        return "section"

    def _extractTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from Slate section sibling tags.

        Args:
            siblings (list[Tag]): Section sibling elements.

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

    def _extractFieldsFromTables(
        self, tables: list[dict[str, Any]]
    ) -> list[dict[str, str]]:
        """
        Normalize attribute, relationship, and parameter rows from tables.

        Args:
            tables (list[dict[str, Any]]): Extracted section tables.

        Returns:
            list[dict[str, str]]: Normalized field definitions.
        """
        fields: list[dict[str, str]] = []
        seen: set[str] = set()
        for table in tables:
            headers_lower = [h.lower() for h in table["headers"]]
            if not headers_lower:
                continue
            if not any(
                key in headers_lower[0]
                for key in ("attribute", "field", "parameter", "relationship", "name")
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
        return fields

    def _extractDescription(self, siblings: list[Tag]) -> str:
        """
        Extract the first non-empty prose paragraph from section siblings.

        Args:
            siblings (list[Tag]): Section sibling elements.

        Returns:
            str: Cleaned description string, or empty string.
        """
        for sibling in siblings:
            if sibling.name == "p":
                text = self._cleanText(sibling.get_text(" ", strip=True))
                if text:
                    return text
        return ""

    def _cleanText(self, text: str) -> str:
        """
        Collapse whitespace in extracted HTML text.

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
    parser = PatreonParser()
    parser.main()
