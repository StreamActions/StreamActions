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
Parser for YouTube Data API v3 and Live Streaming API REST reference Markdown pages.
"""

import re
import sys
from pathlib import Path
from typing import Any

_YOUTUBE_DIR = str(Path(__file__).resolve().parent)
if _YOUTUBE_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_DIR)

from YouTubeMarkdownBaseParser import YouTubeMarkdownBaseParser


class YouTubeReferenceParser(YouTubeMarkdownBaseParser):
    """
    Parse YouTube REST API reference index pages and optional method subpages
    into a diffable dictionary.
    """

    _BASE_REFERENCE_URL = "https://developers.google.com/youtube/data/reference/rest/v3"
    _RESOURCE_REP_RE = re.compile(
        r"https?://developers\.google\.com/youtube/data/(?:live/)?reference/rest/v3/([a-zA-Z0-9_]+)"
    )
    _METHOD_LINK_RE = re.compile(r"\[[^\]]+\]\(([^)\s]+)\)")
    _SUBPAGE_PATH_RE = re.compile(
        r"https?://developers\.google\.com/youtube/data/(?:live/)?reference/rest/v3/([^/\s#)]+)/([^/\s#)]+)"
    )
    _SCOPE_URL_RE = re.compile(r"https://www\.googleapis\.com/auth/[a-zA-Z0-9._-]+")

    def __init__(self, fetch_subpages: bool = False) -> None:
        """
        Initialize the YouTube reference parser.

        Args:
            fetch_subpages (bool): Whether ``parse`` should fetch method subpages
                to hydrate ``parameters``, ``scopes``, and ``response_fields``.
        """
        self.fetch_subpages = fetch_subpages

    def parseFromUrl(self, url: str, out: str | None = None) -> dict[str, Any]:
        """
        Fetch and parse a YouTube REST reference index URL, enabling subpage
        hydration for the duration of the call.

        Args:
            url (str): The YouTube REST reference URL to fetch.
            out (str | None): Optional output path for error reporting.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        previous = self.fetch_subpages
        self.fetch_subpages = True
        try:
            return super().parseFromUrl(url, out)
        finally:
            self.fetch_subpages = previous

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a YouTube REST API reference Markdown page into ``toc`` and
        ``endpoints``.

        Args:
            data (str): The Markdown content of the REST reference index page.

        Returns:
            dict[str, Any]: Dictionary following the ``BaseParser`` contract.
        """
        ret: dict[str, Any] = {
            "toc": {},
            "endpoints": {},
        }

        h2_sections = self.splitSections(data, level=2)
        resource_root = next(
            (s["body"] for s in h2_sections if s["title"].lower() == "resource types"),
            data,
        )

        for section in self.splitSections(resource_root, level=3):
            resource = section["title"]
            body = section["body"]
            resource_slug = self._resolveResourceSlug(resource, body)

            for table in self.extractRawTables(body, strip_cells=False):
                headers_lower = [
                    self.stripMarkdown(h).lower() for h in table["headers"]
                ]
                if not headers_lower or not headers_lower[0].startswith("method"):
                    continue

                for raw_cells in table["rows"]:
                    if not raw_cells:
                        continue

                    first_stripped = self.stripMarkdown(raw_cells[0])
                    if not first_stripped or first_stripped.lower().startswith(
                        "uris relative to"
                    ):
                        continue

                    parsed_row = self._parseMethodRow(raw_cells)
                    if parsed_row is None:
                        continue

                    method_name, method_url, http_method, path, description = parsed_row
                    endpoint_name = f"{resource}.{method_name}"
                    slug = f"rest/v3/{resource_slug}/{method_name}"

                    toc_entry: dict[str, str] = {"endpoint": endpoint_name}
                    if description:
                        toc_entry["description"] = description
                    ret["toc"].setdefault(resource, []).append(toc_entry)

                    endpoint_entry: dict[str, Any] = {
                        "slug": slug,
                        "http_method": http_method,
                        "path": path,
                        "description": description,
                    }

                    if self.fetch_subpages:
                        subpage_url = self._buildSubpageUrl(
                            resource_slug,
                            method_name,
                            method_url,
                        )
                        sub_md = self.tryFetchUrl(subpage_url)
                        if sub_md is not None:
                            endpoint_entry.update(self._parseMethodSubpage(sub_md))

                    ret["endpoints"][endpoint_name] = endpoint_entry

        return ret

    @classmethod
    def _resolveResourceSlug(cls, resource: str, body: str) -> str:
        """
        Determine the lower-camel-case REST resource identifier for a resource section.

        Args:
            resource (str): The ``### <Resource>`` heading title.
            body (str): The Markdown body of the resource section.

        Returns:
            str: The REST path segment for the resource.
        """
        match = cls._RESOURCE_REP_RE.search(body)
        if match:
            return match.group(1)
        if not resource:
            return ""
        return resource[0].lower() + resource[1:]

    @classmethod
    def _parseMethodRow(
        cls,
        raw_cells: list[str],
    ) -> tuple[str, str | None, str | None, str | None, str] | None:
        """
        Parse a 2-column or 3-column method row from a YouTube REST resource table.

        Args:
            raw_cells (list[str]): Raw Markdown cells for the table row.

        Returns:
            tuple[str, str | None, str | None, str | None, str] | None:
                ``(method_name, method_url, http_method, path, description)`` or
                ``None`` if the row is incomplete.
        """
        if len(raw_cells) < 2:
            return None

        method_cell = raw_cells[0]
        link_match = cls._METHOD_LINK_RE.search(method_cell)
        method_url = link_match.group(1).strip() if link_match else None
        method_name = cls.stripMarkdown(method_cell)
        if not method_name:
            return None

        if len(raw_cells) >= 3:
            http_request = cls.stripMarkdown(raw_cells[1])
            description = cls.stripMarkdown(raw_cells[2])
            http_method, path = cls._splitHttpRequest(http_request)
        else:
            http_method = None
            path = None
            description = cls.stripMarkdown(raw_cells[1])

        return (method_name, method_url, http_method, path, description)

    @staticmethod
    def _splitHttpRequest(http_request: str) -> tuple[str | None, str | None]:
        """
        Split an HTTP request cell such as ``GET /liveBroadcasts`` into method and path.

        Args:
            http_request (str): The stripped HTTP request cell text.

        Returns:
            tuple[str | None, str | None]: ``(http_method, path)`` or ``(None, None)``
                when empty.
        """
        if not http_request:
            return (None, None)
        parts = http_request.split(None, 1)
        if len(parts) == 2:
            return (parts[0], parts[1])
        return (parts[0], None)

    @classmethod
    def _buildSubpageUrl(
        cls,
        resource_slug: str,
        method_name: str,
        method_url: str | None,
    ) -> str:
        """
        Construct the canonical ``.md`` subpage URL for a REST method.

        Args:
            resource_slug (str): The resource REST path segment.
            method_name (str): The method name.
            method_url (str | None): Optional link extracted from the table cell.

        Returns:
            str: Canonical subpage URL ending in ``.md``.
        """
        if method_url:
            match = cls._SUBPAGE_PATH_RE.search(method_url)
            if match:
                res = match.group(1)
                meth = re.sub(r"\.md(?:\.txt)?$", "", match.group(2))
                return f"{cls._BASE_REFERENCE_URL}/{res}/{meth}.md"
        return f"{cls._BASE_REFERENCE_URL}/{resource_slug}/{method_name}.md"

    @classmethod
    def _parseMethodSubpage(cls, sub_md: str) -> dict[str, Any]:
        """
        Extract ``parameters``, ``scopes``, and ``response_fields`` from a method
        reference subpage.

        Args:
            sub_md (str): The Markdown content of the method subpage.

        Returns:
            dict[str, Any]: Dictionary containing ``parameters``, ``scopes``, and
                ``response_fields``.
        """
        parameters: list[dict[str, Any]] = []
        response_fields: list[dict[str, Any]] = []
        scopes: list[str] = []
        seen_scopes: set[str] = set()

        sections = cls.splitSectionsMulti(
            sub_md, levels=(2, 3, 4), stop_at_higher=False
        )
        auth_text = ""

        for sec in sections:
            title_lower = sec["title"].lower()
            sec_body = cls._stripSubsections(sec["body"])

            if "authorization" in title_lower:
                auth_text = f"{auth_text}\n{sec['body']}"
            elif "parameter" in title_lower:
                for table in cls.extractRawTables(sec_body, strip_cells=True):
                    parameters.extend(cls._parseDetailTable(table))
            elif "response" in title_lower or "propert" in title_lower:
                for table in cls.extractRawTables(sec_body, strip_cells=True):
                    response_fields.extend(cls._parseDetailTable(table))

        if not parameters or not response_fields:
            for table in cls.extractRawTables(sub_md, strip_cells=True):
                first_header = table["headers"][0].lower() if table["headers"] else ""
                if not parameters and first_header.startswith("parameter"):
                    parameters.extend(cls._parseDetailTable(table))
                elif not response_fields and first_header.startswith(
                    ("property", "field")
                ):
                    response_fields.extend(cls._parseDetailTable(table))

        scope_source = auth_text if auth_text.strip() else sub_md
        for scope in cls._SCOPE_URL_RE.findall(scope_source):
            if scope not in seen_scopes:
                seen_scopes.add(scope)
                scopes.append(scope)

        return {
            "parameters": parameters,
            "scopes": scopes,
            "response_fields": response_fields,
        }

    @staticmethod
    def _stripSubsections(body: str) -> str:
        """
        Return the portion of a section body before its first nested Markdown heading.

        Args:
            body (str): A section's Markdown body text.

        Returns:
            str: Text preceding any nested heading.
        """
        lines: list[str] = []
        for line in body.splitlines():
            if re.match(r"^#{1,6}\s+", line):
                break
            lines.append(line)
        return "\n".join(lines).strip()

    @classmethod
    def _parseDetailTable(cls, table: dict[str, Any]) -> list[dict[str, Any]]:
        """
        Parse a parameter or response property table while skipping colspan banners.

        Args:
            table (dict[str, Any]): Raw table dictionary from ``extractRawTables``.

        Returns:
            list[dict[str, Any]]: List of parsed field or parameter entries.
        """
        items: list[dict[str, Any]] = []
        current_group: str | None = None

        for cells in table["rows"]:
            non_empty = [c for c in cells if c]
            if not non_empty:
                continue
            if len(non_empty) == 1 and len(cells) > 1:
                current_group = non_empty[0]
                continue

            name = cells[0]
            if not name:
                continue

            entry: dict[str, Any] = {"name": name}
            if len(cells) >= 3:
                entry["type"] = cells[1]
                entry["description"] = cells[2]
            elif len(cells) == 2:
                entry["description"] = cells[1]
            if current_group is not None:
                entry["group"] = current_group
            items.append(entry)

        return items


if __name__ == "__main__":
    parser = YouTubeReferenceParser()
    parser.main()
