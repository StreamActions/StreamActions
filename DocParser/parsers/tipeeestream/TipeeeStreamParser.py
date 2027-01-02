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
Parser for TipeeeStream HTML API reference pages covering HTTP endpoints and
Socket.IO event blocks.
"""

import re
import sys
from pathlib import Path
from typing import Any

from bs4 import BeautifulSoup, Tag

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class TipeeeStreamParser(BaseParser):
    """
    Parser for TipeeeStream HTML API documentation, extracting REST routes and
    Socket.IO events such as ``join-room`` and ``new-event``.
    """

    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s<\"'`]+)"
    )
    _SOCKET_CALL_RE = re.compile(r"socket\.(emit|on)\(\s*['\"]([a-zA-Z0-9_.:-]+)['\"]")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, html: str) -> dict[str, Any]:
        """
        Parse a TipeeeStream HTML API reference page into ``toc`` and ``endpoints``.

        Args:
            html (str): Printable HTML document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(["script", "style", "noscript", "svg"]):
            tag.decompose()

        root = (
            soup.find(class_="api-docs")
            or soup.find(id="content")
            or soup.find(class_="content")
            or soup.find("main")
            or soup.find("article")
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
        seen_socket_events: set[str] = set()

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
            route = self._extractRoute(title, raw_text, code_blocks)
            socket_calls = self._extractSocketEvents(code_blocks, raw_text)
            tables = self._extractTables(siblings)
            description = self._extractDescription(siblings)
            has_child_heading = (
                idx + 1 < len(headings) and int(headings[idx + 1].name[1]) > level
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
                if has_child_heading and not route and not socket_calls and not tables:
                    continue
            else:
                category = current_h2 or default_category

            slug = self._buildSlug(heading, title, route)
            event_name = self._detectNamedSocketEvent(title, category, socket_calls)
            if event_name:
                seen_socket_events.add(event_name)

            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            endpoint_data: dict[str, Any] = {
                "slug": slug,
                "category": category,
            }
            if description:
                endpoint_data["description"] = description
            if route:
                endpoint_data["method"] = route[0]
                endpoint_data["path"] = route[1]
                endpoint_data["kind"] = "rest"
            elif event_name or socket_calls:
                endpoint_data["kind"] = "socket"
            else:
                endpoint_data["kind"] = "section"
            if event_name:
                endpoint_data["event"] = event_name
            if socket_calls:
                endpoint_data["socket_events"] = socket_calls
            if tables:
                endpoint_data["tables"] = tables
            ret["endpoints"][endpoint_name] = endpoint_data

            if not has_child_heading and socket_calls:
                for call in socket_calls:
                    ev = call["event"]
                    if ev in seen_socket_events:
                        continue
                    seen_socket_events.add(ev)
                    ev_category = current_h2 or "Socket.IO Events"
                    ev_name = self._uniqueEndpointName(
                        ev, ev_category, ret["endpoints"]
                    )
                    ret["toc"].setdefault(ev_category, []).append({"endpoint": ev_name})
                    ret["endpoints"][ev_name] = {
                        "slug": f"#socket-{self._slugify(ev)}",
                        "category": ev_category,
                        "kind": "socket",
                        "event": ev,
                        "direction": call["direction"],
                    }

        return ret

    def _collectSiblings(self, heading: Tag) -> list[Tag]:
        """
        Collect sibling elements after a heading up to the next heading element.

        Args:
            heading (Tag): Heading tag starting the section.

        Returns:
            list[Tag]: Section content tags.
        """
        siblings: list[Tag] = []
        for sibling in heading.find_next_siblings():
            if not isinstance(sibling, Tag):
                continue
            if sibling.name in ("h1", "h2", "h3", "h4", "h5", "h6"):
                break
            siblings.append(sibling)
        return siblings

    def _extractRoute(
        self, title: str, raw_text: str, code_blocks: list[str]
    ) -> tuple[str, str] | None:
        """
        Extract an HTTP method and path from heading, code blocks, or prose.

        Args:
            title (str): Section heading title.
            raw_text (str): Combined section text.
            code_blocks (list[str]): Code snippets inside the section.

        Returns:
            tuple[str, str] | None: ``(method, path)`` tuple or ``None``.
        """
        for candidate in [title, *code_blocks, raw_text]:
            match = self._HTTP_ROUTE_RE.search(candidate)
            if match:
                return match.group(1).upper(), match.group(2)
        return None

    def _extractSocketEvents(
        self, code_blocks: list[str], raw_text: str
    ) -> list[dict[str, str]]:
        """
        Extract Socket.IO ``emit`` and ``on`` event declarations from a section.

        Args:
            code_blocks (list[str]): Code snippets inside the section.
            raw_text (str): Combined section text.

        Returns:
            list[dict[str, str]]: Sorted unique event descriptors with ``event``
            and ``direction``.
        """
        found: dict[str, str] = {}
        for candidate in [*code_blocks, raw_text]:
            for match in self._SOCKET_CALL_RE.finditer(candidate):
                call_type = match.group(1).lower()
                event_name = match.group(2)
                direction = "emit" if call_type == "emit" else "listen"
                found.setdefault(event_name, direction)
        return [{"event": ev, "direction": found[ev]} for ev in sorted(found)]

    def _detectNamedSocketEvent(
        self, title: str, category: str, socket_calls: list[dict[str, str]]
    ) -> str | None:
        """
        Determine whether a section heading directly names a Socket.IO event.

        Args:
            title (str): Section heading title.
            category (str): Parent category label.
            socket_calls (list[dict[str, str]]): Socket calls parsed in the section.

        Returns:
            str | None: Event identifier when directly matched, otherwise ``None``.
        """
        lowered_title = title.strip().lower()
        for call in socket_calls:
            if call["event"].lower() == lowered_title:
                return call["event"]
        if "socket" in category.lower() and re.fullmatch(
            r"[a-z][a-z0-9]*(?:-[a-z0-9]+)+", lowered_title
        ):
            return lowered_title
        return None

    def _extractTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from section sibling elements.

        Args:
            siblings (list[Tag]): Section sibling tags.

        Returns:
            list[dict[str, Any]]: List of parsed tables.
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

    def _extractDescription(self, siblings: list[Tag]) -> str:
        """
        Extract the first non-empty prose paragraph from section siblings.

        Args:
            siblings (list[Tag]): Section sibling tags.

        Returns:
            str: Cleaned description text, or empty string.
        """
        for sibling in siblings:
            if sibling.name == "p":
                text = self._cleanText(sibling.get_text(" ", strip=True))
                if text:
                    return text
            if sibling.name in ("div", "section"):
                p = sibling.find("p")
                if p:
                    text = self._cleanText(p.get_text(" ", strip=True))
                    if text:
                        return text
        return ""

    def _buildSlug(
        self, heading: Tag, title: str, route: tuple[str, str] | None
    ) -> str:
        """
        Construct an anchor slug for a TipeeeStream heading section.

        Args:
            heading (Tag): Heading element.
            title (str): Cleaned heading title.
            route (tuple[str, str] | None): Optional HTTP ``(method, path)``.

        Returns:
            str: Anchor fragment starting with ``#``.
        """
        heading_id = heading.get("id")
        if isinstance(heading_id, str) and heading_id.strip():
            return f"#{heading_id.strip()}"
        anchor = heading.find("a", attrs={"name": True})
        if anchor and isinstance(anchor.get("name"), str):
            return f"#{anchor['name'].strip()}"
        if route:
            return f"#{self._slugify(f'{route[0]} {route[1]}')}"
        return f"#{self._slugify(title)}"

    def _cleanText(self, text: str) -> str:
        """
        Collapse whitespace in extracted HTML text.

        Args:
            text (str): Raw text value.

        Returns:
            str: Normalized single-line string.
        """
        return re.sub(r"\s+", " ", text).strip()

    def _slugify(self, value: str) -> str:
        """
        Convert text into a lowercase URL-safe slug.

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
        Disambiguate colliding endpoint names using category prefixes and suffixes.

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
    parser = TipeeeStreamParser()
    parser.main()
