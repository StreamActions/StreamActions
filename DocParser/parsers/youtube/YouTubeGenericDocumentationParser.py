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
Generic Markdown section parser for Google Identity OAuth 2.0 and OpenID Connect pages.
"""

import sys
from pathlib import Path
from typing import Any

_YOUTUBE_DIR = str(Path(__file__).resolve().parent)
if _YOUTUBE_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_DIR)

from YouTubeMarkdownBaseParser import YouTubeMarkdownBaseParser


class YouTubeGenericDocumentationParser(YouTubeMarkdownBaseParser):
    """
    Parse Google Identity and YouTube Markdown documentation pages into ``toc``
    and ``endpoints`` by extracting ``##`` and ``###`` sections outside fenced
    code blocks.
    """

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse ``##`` and ``###`` Markdown sections outside fenced code blocks
        into ``toc`` and ``endpoints``.

        Args:
            data (str): The Markdown content of the documentation page.

        Returns:
            dict[str, Any]: Dictionary following the ``BaseParser`` contract.
        """
        ret: dict[str, Any] = {
            "toc": {},
            "endpoints": {},
        }

        current_h2: str | None = None
        for section in self.splitSectionsMulti(
            data, levels=(2, 3), stop_at_higher=False
        ):
            level: int = section["level"]
            title: str = section["title"]
            slug: str = section["slug"]
            body: str = self.stripMarkdown(section["body"])

            if level == 2:
                current_h2 = title
                category = title
            else:
                category = current_h2 or title

            endpoint_name = self._uniqueEndpointName(
                title,
                current_h2 if level == 3 else None,
                ret["endpoints"],
            )

            ret["toc"].setdefault(category, []).append({"endpoint": endpoint_name})
            ret["endpoints"][endpoint_name] = {
                "slug": slug,
                "level": level,
                "body": body,
            }

        return ret

    @staticmethod
    def _uniqueEndpointName(
        title: str,
        parent_title: str | None,
        existing: dict[str, Any],
    ) -> str:
        """
        Generate a unique endpoint key when a subsection title repeats across sections.

        Args:
            title (str): The heading title.
            parent_title (str | None): Optional parent ``##`` heading title.
            existing (dict[str, Any]): Existing endpoints dictionary.

        Returns:
            str: A unique endpoint key not yet present in ``existing``.
        """
        if title not in existing:
            return title

        base = f"{parent_title} - {title}" if parent_title else title
        if base not in existing:
            return base

        suffix = 2
        while f"{base} ({suffix})" in existing:
            suffix += 1
        return f"{base} ({suffix})"


if __name__ == "__main__":
    parser = YouTubeGenericDocumentationParser()
    parser.main()
