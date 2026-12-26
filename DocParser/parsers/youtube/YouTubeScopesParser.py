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
Parser for YouTube Data API authentication, OAuth endpoints, and API scopes.
"""

from pathlib import Path
import re
import sys
from typing import Any

_YOUTUBE_DIR = str(Path(__file__).resolve().parent)
if _YOUTUBE_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_DIR)

from YouTubeMarkdownBaseParser import YouTubeMarkdownBaseParser


class YouTubeScopesParser(YouTubeMarkdownBaseParser):
    """
    Parse the YouTube Data API authentication guide for API scopes and OAuth
    token, refresh, and revocation endpoints.
    """

    _SCOPE_RE = re.compile(r"^https://www\.googleapis\.com/auth/[a-zA-Z0-9._-]+$")
    _TOKEN_URL_RE = re.compile(r"https://oauth2\.googleapis\.com/token\b")
    _REVOKE_URL_RE = re.compile(r"https://oauth2\.googleapis\.com/revoke\b")
    _AUTH_URL_RE = re.compile(r"https://accounts\.google\.com/o/oauth2/(?:v2/)?auth\b")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse the YouTube authentication Markdown page into ``toc`` and
        ``endpoints``.

        Args:
            data (str): The Markdown content of ``guides/authentication.md``.

        Returns:
            dict[str, Any]: Dictionary following the ``BaseParser`` contract.
        """
        ret: dict[str, Any] = {
            "toc": {},
            "endpoints": {},
        }

        for section in self.splitSections(data, level=2):
            title = section["title"]
            slug = section["slug"]
            body = section["body"]

            self._parseScopeTables(title, slug, body, ret)
            self._parseOAuthEndpoints(title, slug, body, ret)

        return ret

    @classmethod
    def _parseScopeTables(
        cls,
        category: str,
        slug: str,
        body: str,
        ret: dict[str, Any],
    ) -> None:
        """
        Extract OAuth scope rows from Markdown tables in a section.

        Args:
            category (str): Section title used as the TOC category.
            slug (str): Anchor slug for the section.
            body (str): Section Markdown body.
            ret (dict[str, Any]): Output dictionary to populate.
        """
        for table in cls.extractRawTables(body, strip_cells=True):
            for cells in table["rows"]:
                if len(cells) < 2:
                    continue
                scope = cells[0].strip()
                if not cls._SCOPE_RE.match(scope):
                    continue
                description = cells[1].strip()
                toc_entry: dict[str, str] = {"endpoint": scope}
                if description:
                    toc_entry["description"] = description
                ret["toc"].setdefault(category, []).append(toc_entry)
                ret["endpoints"][scope] = {
                    "slug": slug,
                    "description": description,
                }

    @classmethod
    def _parseOAuthEndpoints(
        cls,
        category: str,
        slug: str,
        body: str,
        ret: dict[str, Any],
    ) -> None:
        """
        Extract OAuth authorization, token, refresh, and revocation endpoints
        referenced in a section.

        Args:
            category (str): Section title used as the TOC category.
            slug (str): Anchor slug for the section.
            body (str): Section Markdown body.
            ret (dict[str, Any]): Output dictionary to populate.
        """
        auth_match = cls._AUTH_URL_RE.search(body)
        if auth_match and "OAuth Authorization" not in ret["endpoints"]:
            auth_url = auth_match.group(0)
            ret["toc"].setdefault(category, []).append(
                {"endpoint": "OAuth Authorization"}
            )
            ret["endpoints"]["OAuth Authorization"] = {
                "slug": slug,
                "url": auth_url,
                "method": "GET",
            }

        token_match = cls._TOKEN_URL_RE.search(body)
        if token_match and "OAuth Token" not in ret["endpoints"]:
            token_url = token_match.group(0)
            ret["toc"].setdefault(category, []).append({"endpoint": "OAuth Token"})
            ret["endpoints"]["OAuth Token"] = {
                "slug": slug,
                "url": token_url,
                "method": "POST",
                "grant_type": "authorization_code",
            }

            if "refresh" in body.lower() and "OAuth Refresh" not in ret["endpoints"]:
                ret["toc"].setdefault(category, []).append(
                    {"endpoint": "OAuth Refresh"}
                )
                ret["endpoints"]["OAuth Refresh"] = {
                    "slug": slug,
                    "url": token_url,
                    "method": "POST",
                    "grant_type": "refresh_token",
                }

        revoke_match = cls._REVOKE_URL_RE.search(body)
        if revoke_match and "OAuth Revoke" not in ret["endpoints"]:
            revoke_url = revoke_match.group(0)
            ret["toc"].setdefault(category, []).append({"endpoint": "OAuth Revoke"})
            ret["endpoints"]["OAuth Revoke"] = {
                "slug": slug,
                "url": revoke_url,
                "method": "POST",
            }


if __name__ == "__main__":
    parser = YouTubeScopesParser()
    parser.main()
