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
GitHub Markdown parser for DonorDrive API documentation covering ``/api/...``
resource endpoints, field tables, and ``ETag``/polling guidance.
"""

import re
import sys
from pathlib import Path
from typing import Any

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class DonorDriveParser(BaseParser):
    """
    GitHub Markdown parser extracting DonorDrive ``/api/...`` resource
    endpoints, Markdown field tables, and ``ETag`` / ``15s`` polling notes.
    """

    _HEADING_RE = re.compile(r"^(#{1,6})\s+(.+?)\s*#*\s*$")
    _FENCE_RE = re.compile(r"^\s*(`{3,}|~{3,})")
    _API_ROUTE_RE = re.compile(
        r"(?:(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+)?(/api/[A-Za-z0-9_{}./:-]+)"
    )
    _RESOURCE_NAMES = (
        "participants",
        "donations",
        "incentives",
        "milestones",
        "donors",
        "teams",
        "events",
    )
    _POLLING_NOTE_RE = re.compile(
        r"\b(etag|if-none-match|304|poll(?:ing|ed)?|15\s*(?:s|sec(?:ond)?s?)|rate\s*limit|cache-control)\b",
        re.IGNORECASE,
    )
    _POLL_INTERVAL_RE = re.compile(
        r"\b(\d+\s*(?:s|sec(?:ond)?s?|min(?:ute)?s?))\b", re.IGNORECASE
    )
    _TABLE_SEP_RE = re.compile(r"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)+\|?\s*$")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse DonorDrive GitHub Markdown documentation into ``toc`` and
        ``endpoints``.

        Args:
            data (str): Printable Markdown document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        content = self._stripFrontmatter(data)
        sections = self._splitSections(content)
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not sections:
            return ret

        has_non_h1 = any(section["level"] > 1 for section in sections)
        default_category = "DonorDrive"
        current_h2: str | None = None

        for section in sections:
            level = section["level"]
            title = self._cleanText(section["title"])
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
            body_text = "\n".join(body_lines)
            combined_text = f"{title}\n{body_text}"
            route_match = self._API_ROUTE_RE.search(combined_text)
            tables = self._extractTables(body_lines)
            fields = self._extractFieldsFromTables(tables)
            description = self._extractDescription(body_lines)
            polling_notes = self._extractPollingNotes(body_lines)
            resource = self._detectResource(
                route_match.group(2) if route_match else "",
                title,
            )
            slug = f"#{self._slugify(title)}"
            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            entry: dict[str, Any] = {
                "slug": slug,
                "category": category,
                "source_type": "markdown",
            }
            if description:
                entry["description"] = description
            if route_match:
                entry["method"] = (route_match.group(1) or "GET").upper()
                entry["path"] = route_match.group(2).rstrip(".,;:)")
                entry["kind"] = "rest"
            elif polling_notes:
                entry["kind"] = "polling"
            else:
                entry["kind"] = "doc"
            if resource:
                entry["resource"] = resource
            if fields:
                entry["fields"] = fields
            if tables:
                entry["tables"] = tables
            if polling_notes:
                entry["polling_notes"] = polling_notes
                joined_notes = " ".join(polling_notes)
                if re.search(
                    r"\betag\b|\bif-none-match\b", joined_notes, re.IGNORECASE
                ):
                    entry["supports_etag"] = True
                interval_match = self._POLL_INTERVAL_RE.search(joined_notes)
                if interval_match:
                    entry["recommended_poll_interval"] = self._cleanText(
                        interval_match.group(1)
                    )
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _stripFrontmatter(self, data: str) -> str:
        """
        Remove optional leading YAML frontmatter delimited by ``---``.

        Args:
            data (str): Raw Markdown text.

        Returns:
            str: Markdown text without leading frontmatter.
        """
        normalized = data.replace("\r\n", "\n").replace("\r", "\n")
        if normalized.startswith("---\n"):
            end_idx = normalized.find("\n---\n", 4)
            if end_idx != -1:
                return normalized[end_idx + 5 :]
        return normalized

    def _splitSections(self, markdown: str) -> list[dict[str, Any]]:
        """
        Split Markdown into heading-scoped sections while ignoring headings
        inside fenced code blocks.

        Args:
            markdown (str): Normalized Markdown text.

        Returns:
            list[dict[str, Any]]: Ordered section dictionaries containing
            ``level``, ``title``, and ``lines``.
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

    def _extractTables(self, lines: list[str]) -> list[dict[str, Any]]:
        """
        Extract GitHub-flavored Markdown pipe tables from section lines.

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
        Split a Markdown table row into trimmed cell strings.

        Args:
            row (str): Single pipe-delimited table row.

        Returns:
            list[str]: Cleaned cell values.
        """
        stripped = row.strip()
        stripped = stripped.removeprefix("|")
        stripped = stripped.removesuffix("|")
        return [self._cleanText(cell.strip("` ")) for cell in stripped.split("|")]

    def _extractFieldsFromTables(
        self, tables: list[dict[str, Any]]
    ) -> list[dict[str, str]]:
        """
        Convert field/property Markdown tables into structured field records.

        Args:
            tables (list[dict[str, Any]]): Parsed tables for a section.

        Returns:
            list[dict[str, str]]: Normalized field definitions.
        """
        fields: list[dict[str, str]] = []
        for table in tables:
            headers = [h.lower() for h in table["headers"]]
            if not headers:
                continue
            if not any(
                key in headers[0]
                for key in (
                    "field",
                    "property",
                    "parameter",
                    "attribute",
                    "name",
                    "key",
                )
            ):
                continue
            for row in table["rows"]:
                if not row or not row[0]:
                    continue
                record: dict[str, str] = {"name": row[0]}
                for col_idx, header in enumerate(headers[1:], start=1):
                    if col_idx >= len(row) or not row[col_idx]:
                        continue
                    if "type" in header:
                        record["type"] = row[col_idx]
                    elif "desc" in header or "note" in header:
                        record["description"] = row[col_idx]
                    elif "example" in header:
                        record["example"] = row[col_idx]
                    else:
                        record[header] = row[col_idx]
                fields.append(record)
        return fields

    def _extractDescription(self, lines: list[str]) -> str:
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
            if in_fence or not stripped:
                continue
            if stripped.startswith(("|", ">", "-", "*", "#")):
                continue
            if self._API_ROUTE_RE.fullmatch(stripped.strip("` ")):
                continue
            return self._cleanText(stripped.replace("`", ""))
        return ""

    def _extractPollingNotes(self, lines: list[str]) -> list[str]:
        """
        Extract unique lines referencing ``ETag``, ``If-None-Match``, ``304``,
        or polling interval recommendations.

        Args:
            lines (list[str]): Section body lines.

        Returns:
            list[str]: Unique cleaned polling guidance lines.
        """
        notes: list[str] = []
        seen: set[str] = set()
        in_fence = False
        for raw_line in lines:
            stripped = raw_line.strip()
            if self._FENCE_RE.match(stripped):
                in_fence = not in_fence
                continue
            if in_fence or not stripped or stripped.startswith("|"):
                continue
            if self._POLLING_NOTE_RE.search(stripped):
                cleaned = self._cleanText(stripped.lstrip("-*> ").replace("`", ""))
                if cleaned and cleaned not in seen:
                    seen.add(cleaned)
                    notes.append(cleaned)
        return notes

    def _detectResource(self, path: str, title: str) -> str | None:
        """
        Identify DonorDrive resource types, preferring the trailing resource
        segment in nested ``/api/...`` routes before falling back to heading
        text.

        Args:
            path (str): Matched API route path, or an empty string.
            title (str): Section heading title.

        Returns:
            str | None: Matching resource name or ``None``.
        """
        for segment in reversed(path.lower().split("/")):
            if segment in self._RESOURCE_NAMES:
                return segment
        lowered_title = title.lower()
        best_pos = -1
        best_resource: str | None = None
        for resource in self._RESOURCE_NAMES:
            match = re.search(rf"\b{resource}\b", lowered_title)
            if match and match.start() > best_pos:
                best_pos = match.start()
                best_resource = resource
        return best_resource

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
        Convert text into a lowercase GitHub-style anchor slug.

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
    parser = DonorDriveParser()
    parser.main()
