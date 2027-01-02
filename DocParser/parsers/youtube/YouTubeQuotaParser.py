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
Parser for the YouTube Data API quota cost reference Markdown page.
"""

import re
import sys
from pathlib import Path
from typing import Any

_YOUTUBE_DIR = str(Path(__file__).resolve().parent)
if _YOUTUBE_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_DIR)

from YouTubeMarkdownBaseParser import YouTubeMarkdownBaseParser


class YouTubeQuotaParser(YouTubeMarkdownBaseParser):
    """
    Parse the YouTube Data API quota cost table and daily quota metadata into
    a diffable dictionary.
    """

    _HEADING_PREFIX_RE = re.compile(r"^#{1,6}\s*")
    _DAILY_QUOTA_RE = re.compile(
        r"([\d,]+)\s+units?\s+(?:per|a)\s+day",
        re.IGNORECASE,
    )
    _PACIFIC_TIME_RE = re.compile(r"Pacific Time", re.IGNORECASE)

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse the YouTube quota costs Markdown page into ``toc`` and ``endpoints``.

        Args:
            data (str): The Markdown content of ``determine_quota_cost.md``.

        Returns:
            dict[str, Any]: Dictionary following the ``BaseParser`` contract.
        """
        ret: dict[str, Any] = {
            "toc": {},
            "endpoints": {},
        }

        quota_notes, default_daily_quota, reset_timezone = self._extractQuotaMetadata(
            data
        )
        if quota_notes or default_daily_quota is not None:
            ret["toc"]["Quota"] = [
                {
                    "endpoint": "Quota Overview",
                    "description": "Default daily quota allocation and reset rules.",
                }
            ]
            ret["endpoints"]["Quota Overview"] = {
                "slug": "#quota-costs",
                "default_daily_quota": default_daily_quota,
                "reset_timezone": reset_timezone,
                "quota_notes": quota_notes,
            }

        for table in self.extractRawTables(data, strip_cells=True):
            if not self._isQuotaTable(table):
                continue

            current_resource: str | None = None
            for cells in table["rows"]:
                if len(cells) < 3:
                    continue

                if [c.lower() for c in cells[:3]] == ["resource", "method", "cost"]:
                    continue

                raw_resource = self._HEADING_PREFIX_RE.sub("", cells[0]).strip()
                if raw_resource:
                    current_resource = raw_resource

                method = cells[1].strip()
                cost_raw = cells[2].strip()
                if not current_resource or not method:
                    continue

                cost = self._parseCost(cost_raw)
                endpoint_name = f"{current_resource}.{method}"
                slug = self.slugify(current_resource) or "#quota-costs"

                ret["toc"].setdefault(current_resource, []).append(
                    {"endpoint": endpoint_name}
                )
                ret["endpoints"][endpoint_name] = {
                    "slug": slug,
                    "resource": current_resource,
                    "method": method,
                    "cost": cost,
                }

        return ret

    @classmethod
    def _isQuotaTable(cls, table: dict[str, Any]) -> bool:
        """
        Determine whether a parsed Markdown table contains YouTube quota cost rows.

        Args:
            table (dict[str, Any]): Raw table dictionary from ``extractRawTables``.

        Returns:
            bool: ``True`` if the table represents quota costs.
        """
        headers_lower = [h.lower() for h in table["headers"]]
        if headers_lower and "quota cost" in headers_lower[0]:
            return True
        if len(headers_lower) >= 3 and headers_lower[:3] == [
            "resource",
            "method",
            "cost",
        ]:
            return True
        for row in table["rows"][:2]:
            if len(row) >= 3 and [c.lower() for c in row[:3]] == [
                "resource",
                "method",
                "cost",
            ]:
                return True
        return False

    @staticmethod
    def _parseCost(cost_raw: str) -> int | str:
        """
        Convert a numeric quota cost cell to ``int``, or return the cleaned text.

        Args:
            cost_raw (str): The stripped quota cost cell value.

        Returns:
            int | str: Integer cost when numeric, otherwise the original string.
        """
        normalized = cost_raw.replace(",", "").strip()
        if normalized.isdigit():
            return int(normalized)
        return cost_raw

    @classmethod
    def _extractQuotaMetadata(
        cls,
        data: str,
    ) -> tuple[list[str], int | None, str | None]:
        """
        Extract quota notes, default daily quota units, and reset timezone from
        prose outside tables and code fences.

        Args:
            data (str): The full Markdown page content.

        Returns:
            tuple[list[str], int | None, str | None]: ``(quota_notes,
                default_daily_quota, reset_timezone)``.
        """
        cleaned = cls.stripCodeBlocks(data)
        notes: list[str] = []
        paragraph_lines: list[str] = []

        def flush_paragraph() -> None:
            if paragraph_lines:
                text = cls.stripMarkdown(" ".join(paragraph_lines))
                if text:
                    notes.append(text)
                paragraph_lines.clear()

        for line in cleaned.splitlines():
            stripped = line.strip()
            if not stripped:
                flush_paragraph()
                continue
            if stripped.startswith(("#", "|")):
                flush_paragraph()
                continue
            if stripped.startswith(("- ", "* ")):
                flush_paragraph()
                bullet = cls.stripMarkdown(stripped[2:].strip())
                if bullet:
                    notes.append(bullet)
                continue
            paragraph_lines.append(stripped)

        flush_paragraph()

        joined_notes = " ".join(notes)
        default_daily_quota: int | None = None
        quota_match = cls._DAILY_QUOTA_RE.search(joined_notes)
        if quota_match:
            digits = quota_match.group(1).replace(",", "")
            if digits.isdigit():
                default_daily_quota = int(digits)

        reset_timezone = (
            "Pacific Time" if cls._PACIFIC_TIME_RE.search(joined_notes) else None
        )
        return (notes, default_daily_quota, reset_timezone)


if __name__ == "__main__":
    parser = YouTubeQuotaParser()
    parser.main()
