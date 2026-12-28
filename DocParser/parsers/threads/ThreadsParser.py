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
Meta Developer HTML parser for Threads API documentation covering OAuth2
scopes, token exchange/refresh grants, two-step container publishing, reads,
replies/mentions, and rate-limit/90-day-grant notes.
"""

from pathlib import Path
import re
import sys
from typing import Any
from urllib.parse import urlparse

from bs4 import BeautifulSoup, Tag

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class ThreadsParser(BaseParser):
    """
    Parser for Meta Developer HTML documentation covering the Threads API,
    including OAuth2 scopes, ``th_exchange_token`` and ``th_refresh_token``,
    two-step container publish endpoints, ``GET /{user-id}/threads``, replies
    and mentions, and rate-limit or 90-day grant notes.
    """

    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+"
        r"((?:/|https?://graph\.threads\.net/)[^\s<\"'`),;]+)"
    )
    _SCOPE_RE = re.compile(r"\b(threads_[a-z][a-z0-9_]*)\b")
    _NON_SCOPE_TOKENS = frozenset({"threads_publish", "threads_publishing_limit"})
    _GRANT_TYPE_RE = re.compile(
        r"\b(th_exchange_token|th_refresh_token|authorization_code)\b"
    )
    _RATE_LIMIT_RE = re.compile(
        r"\b(rate\s*limit|quota|publishing\s*limit|threads_publishing_limit|"
        r"250\s+posts|1,?000\s+replies|24[\s-]*hour)\b",
        re.IGNORECASE,
    )
    _TOKEN_GRANT_RE = re.compile(
        r"\b(90[\s-]*day(?:s)?|60[\s-]*day(?:s)?|long[\s-]*lived|short[\s-]*lived|"
        r"expires?|expiration|grant|th_exchange_token|th_refresh_token)\b",
        re.IGNORECASE,
    )
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a Meta Developer Threads HTML documentation page into ``toc`` and
        ``endpoints``.

        Args:
            data (str): Printable HTML document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        soup = BeautifulSoup(data, "html5lib")
        for tag in soup.find_all(["script", "style", "noscript", "nav", "footer", "svg"]):
            tag.decompose()

        root = (
            soup.find("main")
            or soup.find("article")
            or soup.find(class_="devsite-article-body")
            or soup.find(class_="documentation")
            or soup.find(class_="content")
            or soup.find("body")
            or soup
        )
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        has_non_h1 = any(h.name != "h1" for h in headings)
        default_category = "Threads"
        current_h2: str | None = None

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
            raw_text = "\n".join(s.get_text(" ", strip=True) for s in siblings)
            combined_text = f"{title}\n{raw_text}"
            tables = self._extractTables(siblings)
            description = self._extractDescription(siblings)
            route_match = self._HTTP_ROUTE_RE.search(combined_text)
            scopes = self._extractScopes(combined_text, tables)
            grant_types = sorted(
                {m.group(1) for m in self._GRANT_TYPE_RE.finditer(combined_text)}
            )
            rate_limit_notes = self._extractMatchingSentences(
                raw_text, self._RATE_LIMIT_RE
            )
            token_grant_notes = self._extractMatchingSentences(
                raw_text, self._TOKEN_GRANT_RE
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
                "source_type": "meta-html",
            }
            if description:
                entry["description"] = description
            if route_match:
                method = route_match.group(1).upper()
                raw_path = route_match.group(2).rstrip(".,;:)")
                normalized_path = self._normalizePath(raw_path)
                entry["method"] = method
                entry["path"] = normalized_path
                entry["kind"] = self._classifyKind(method, normalized_path, grant_types)
                publish_step = self._detectPublishStep(method, normalized_path)
                if publish_step:
                    entry["publish_step"] = publish_step
            elif grant_types or scopes:
                entry["kind"] = "oauth"
            elif rate_limit_notes:
                entry["kind"] = "rate_limit"
            else:
                entry["kind"] = "doc"
            if scopes:
                entry["oauth_scopes"] = scopes
            if grant_types:
                entry["grant_types"] = grant_types
            if rate_limit_notes:
                entry["rate_limit_notes"] = rate_limit_notes
            if token_grant_notes:
                entry["token_grant_notes"] = token_grant_notes
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _normalizePath(self, raw_path: str) -> str:
        """
        Convert full ``graph.threads.net`` URLs into relative API paths while
        preserving placeholder braces.

        Args:
            raw_path (str): Raw route path or full URL.

        Returns:
            str: Normalized relative path starting with ``/``.
        """
        if raw_path.startswith("http://") or raw_path.startswith("https://"):
            parsed = urlparse(raw_path)
            return parsed.path or "/"
        return raw_path

    def _classifyKind(
        self, method: str, path: str, grant_types: list[str]
    ) -> str:
        """
        Classify a Threads endpoint by its route semantics.

        Args:
            method (str): Uppercase HTTP method.
            path (str): Relative endpoint path.
            grant_types (list[str]): Grant types referenced in the section.

        Returns:
            str: Semantic kind label.
        """
        lowered = path.lower()
        if grant_types or "access_token" in lowered or "/oauth/" in lowered:
            return "oauth"
        if "replies" in lowered or "conversation" in lowered or "manage_reply" in lowered:
            return "replies"
        if "mentions" in lowered:
            return "mentions"
        if "publishing_limit" in lowered:
            return "rate_limit"
        if method == "POST" and (
            lowered.endswith("/threads") or lowered.endswith("/threads_publish")
        ):
            return "publish"
        return "rest"

    def _detectPublishStep(self, method: str, path: str) -> str | None:
        """
        Identify step 1 (container creation) and step 2 (container publish)
        in the Threads two-step publish workflow.

        Args:
            method (str): Uppercase HTTP method.
            path (str): Relative endpoint path.

        Returns:
            str | None: ``"container_create"``, ``"container_publish"``, or
            ``None``.
        """
        lowered = path.lower()
        if method == "POST" and lowered.endswith("/threads_publish"):
            return "container_publish"
        if method == "POST" and lowered.endswith("/threads"):
            return "container_create"
        return None

    def _extractScopes(
        self, text: str, tables: list[dict[str, Any]]
    ) -> list[str]:
        """
        Extract Threads OAuth2 scopes from scope tables and free text while
        ignoring non-scope endpoint segments.

        Args:
            text (str): Combined section text.
            tables (list[dict[str, Any]]): Parsed section tables.

        Returns:
            list[str]: Sorted unique OAuth2 scope names.
        """
        scopes: set[str] = set()
        for match in self._SCOPE_RE.finditer(text):
            token = match.group(1)
            if token not in self._NON_SCOPE_TOKENS:
                scopes.add(token)
        for table in tables:
            headers = [h.lower() for h in table["headers"]]
            for idx, header in enumerate(headers):
                if "scope" in header:
                    for row in table["rows"]:
                        if idx < len(row):
                            for match in self._SCOPE_RE.finditer(row[idx]):
                                scopes.add(match.group(1))
        return sorted(scopes)

    def _extractMatchingSentences(
        self, text: str, pattern: re.Pattern[str]
    ) -> list[str]:
        """
        Collect unique sentences matching the provided pattern.

        Args:
            text (str): Raw section prose text.
            pattern (re.Pattern[str]): Compiled matching pattern.

        Returns:
            list[str]: Unique cleaned sentences.
        """
        matches: list[str] = []
        seen: set[str] = set()
        for chunk in re.split(r"(?<=[.!?])\s+|\n+", text):
            cleaned = self._cleanText(chunk)
            if cleaned and pattern.search(cleaned) and cleaned not in seen:
                seen.add(cleaned)
                matches.append(cleaned)
        return matches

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

    def _extractTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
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

    def _extractDescription(self, siblings: list[Tag]) -> str:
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
    parser = ThreadsParser()
    parser.main()
