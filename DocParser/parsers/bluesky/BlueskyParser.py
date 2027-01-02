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
Multi-format parser for Bluesky Docusaurus HTML, ATProto specification
HTML/Markdown, ATProto Lexicon JSON schemas, and OpenAPI JSON documents.
"""

import json
import re
import sys
from pathlib import Path
from typing import Any, ClassVar

from bs4 import BeautifulSoup, Tag

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class BlueskyParser(BaseParser):
    """
    Multi-format parser handling ATProto Lexicon JSON (``lexicon``, ``id``,
    ``defs``), OpenAPI JSON (``openapi``, ``paths``), Docusaurus HTML, and
    ATProto specification HTML/Markdown covering ``com.atproto.*`` and
    ``app.bsky.*`` endpoints, OAuth 2.1 PAR/PKCE/DPoP sections, and schema
    limits.
    """

    _HTTP_METHODS = (
        "get",
        "post",
        "put",
        "patch",
        "delete",
        "head",
        "options",
        "trace",
    )
    _LIMIT_KEYS = (
        "maxLength",
        "maxGraphemes",
        "minLength",
        "maxSize",
        "maxWidth",
        "maxHeight",
        "minimum",
        "maximum",
        "accept",
    )
    _HTML_TAG_RE = re.compile(
        r"<\s*(?:!doctype|html|head|body|main|article|div|section|h[1-6])\b",
        re.IGNORECASE,
    )
    _HEADING_RE = re.compile(r"^(#{1,6})\s+(.+?)\s*#*\s*$")
    _FENCE_RE = re.compile(r"^\s*(`{3,}|~{3,})")
    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/xrpc/|/oauth/|/)[^\s<\"'`),;]+)"
    )
    _NSID_RE = re.compile(
        r"\b((?:com\.atproto|app\.bsky|chat\.bsky|tools\.ozone)\.[A-Za-z0-9._-]+)"
    )
    _OAUTH_FEATURE_PATTERNS: ClassVar[dict[str, re.Pattern[str]]] = {
        "oauth2.1": re.compile(r"\boauth\s*2\.1\b", re.IGNORECASE),
        "par": re.compile(r"\bpar\b|pushed authorization request", re.IGNORECASE),
        "pkce": re.compile(r"\bpkce\b|code_challenge|s256", re.IGNORECASE),
        "dpop": re.compile(r"\bdpop\b|dpop_jkt", re.IGNORECASE),
    }
    _TEXT_LIMIT_RE = re.compile(
        r"\b(maxLength|maxGraphemes|minLength|maxSize|maxWidth|maxHeight|minimum|maximum)\s*[:=]\s*(\d+)"
    )
    _TABLE_SEP_RE = re.compile(r"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)+\|?\s*$")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s._-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse an ATProto Lexicon JSON document, OpenAPI JSON specification,
        Docusaurus HTML page, or ATProto specification Markdown file into
        ``toc`` and ``endpoints``.

        Args:
            data (str): Printable Lexicon JSON, OpenAPI JSON, HTML, or Markdown
                document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        lexicon = self._tryParseLexicon(data)
        if lexicon is not None:
            return self._parseLexicon(lexicon)
        openapi = self._tryParseOpenApi(data)
        if openapi is not None:
            return self._parseOpenApi(openapi)
        if self._HTML_TAG_RE.search(data):
            return self._parseHtml(data)
        return self._parseMarkdown(data)

    def _tryParseOpenApi(self, data: str) -> dict[str, Any] | None:
        """
        Attempt to decode input text as an OpenAPI JSON document containing
        ``openapi`` and ``paths``.

        Args:
            data (str): Raw input text.

        Returns:
            dict[str, Any] | None: Decoded OpenAPI dictionary or ``None``.
        """
        stripped = data.lstrip()
        if not stripped.startswith("{"):
            return None
        try:
            loaded = json.loads(stripped)
        except json.JSONDecodeError:
            return None
        if not isinstance(loaded, dict):
            return None
        if "openapi" in loaded and isinstance(loaded.get("paths"), dict):
            return loaded
        return None

    def _parseOpenApi(self, spec: dict[str, Any]) -> dict[str, Any]:
        """
        Parse OpenAPI ``paths`` operations grouped by tag or NSID prefix into
        ``toc`` and ``endpoints``.

        Args:
            spec (dict[str, Any]): Decoded OpenAPI JSON specification.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        paths = spec.get("paths")
        if not isinstance(paths, dict):
            return ret

        for path_str in sorted(paths):
            if path_str.startswith("x-"):
                continue
            path_item = paths[path_str]
            if not isinstance(path_item, dict):
                continue
            methods = [
                m for m in self._HTTP_METHODS if isinstance(path_item.get(m), dict)
            ]
            shared_params = path_item.get("parameters") or []
            matched_nsids = sorted(
                {m.group(1).rstrip(".") for m in self._NSID_RE.finditer(path_str)}
            )
            path_nsid = (
                matched_nsids[0]
                if matched_nsids
                else (
                    path_str[len("/xrpc/") :].split("/", 1)[0].strip()
                    if path_str.startswith("/xrpc/")
                    else ""
                )
            )
            nsids = sorted({*matched_nsids, *([path_nsid] if path_nsid else [])})
            nsid_category = ""
            if path_nsid:
                parts = path_nsid.split(".")
                nsid_category = ".".join(parts[:-1]) if len(parts) > 2 else path_nsid

            for method in methods:
                operation = path_item[method]
                tags = [
                    tag.strip()
                    for tag in (operation.get("tags") or [])
                    if isinstance(tag, str) and tag.strip()
                ]
                category = tags[0] if tags else (nsid_category or "Paths")
                raw_name = (
                    operation.get("summary")
                    or operation.get("operationId")
                    or path_nsid
                    or f"{method.upper()} {path_str}"
                )
                title = self._cleanText(str(raw_name))
                description = self._cleanText(str(operation.get("description") or ""))
                slug = path_str if len(methods) == 1 else f"{path_str}#{method}"
                endpoint_name = self._uniqueEndpointName(
                    title, category, ret["endpoints"]
                )
                toc_entry: dict[str, str] = {"endpoint": endpoint_name}
                if description:
                    toc_entry["description"] = description
                ret["toc"].setdefault(category, []).append(toc_entry)

                parameters = self._extractOperationParams(
                    shared_params, operation.get("parameters") or []
                )
                responses = self._extractResponses(operation.get("responses") or {})
                entry: dict[str, Any] = {
                    "slug": slug,
                    "category": category,
                    "kind": "xrpc" if "/xrpc/" in path_str else "rest",
                    "method": method.upper(),
                    "path": path_str,
                    "source_type": "openapi",
                }
                if path_nsid:
                    entry["nsid"] = path_nsid
                if nsids:
                    entry["nsids"] = nsids
                if operation.get("operationId"):
                    entry["operation_id"] = str(operation["operationId"])
                if description:
                    entry["description"] = description
                if parameters:
                    entry["parameters"] = parameters
                if responses:
                    entry["responses"] = responses
                ret["endpoints"][endpoint_name] = entry

        return ret

    def _extractOperationParams(
        self, shared: list[Any], local: list[Any]
    ) -> list[dict[str, Any]]:
        """
        Combine path-level and operation-level OpenAPI parameters.

        Args:
            shared (list[Any]): Path-level parameter objects.
            local (list[Any]): Operation-level parameter objects.

        Returns:
            list[dict[str, Any]]: Normalized parameter summaries.
        """
        params: list[dict[str, Any]] = []
        seen: set[tuple[str, str]] = set()
        for raw in [*shared, *local]:
            if not isinstance(raw, dict):
                continue
            name = str(raw.get("name") or "")
            location = str(raw.get("in") or "")
            if not name:
                continue
            key = (name, location)
            if key in seen:
                continue
            seen.add(key)
            info: dict[str, Any] = {"name": name}
            if location:
                info["in"] = location
            if "required" in raw:
                info["required"] = bool(raw["required"])
            schema = raw.get("schema")
            if isinstance(schema, dict) and isinstance(schema.get("type"), str):
                info["type"] = schema["type"]
            params.append(info)
        return params

    def _extractResponses(self, responses: dict[str, Any]) -> dict[str, str]:
        """
        Summarize OpenAPI response status codes and descriptions.

        Args:
            responses (dict[str, Any]): OpenAPI ``responses`` mapping.

        Returns:
            dict[str, str]: Sorted status-code-to-description mapping.
        """
        summary: dict[str, str] = {}
        if not isinstance(responses, dict):
            return summary
        for code in sorted(responses):
            resp_obj = responses[code]
            if isinstance(resp_obj, dict):
                summary[str(code)] = self._cleanText(
                    str(resp_obj.get("description") or "")
                )
        return summary

    def _tryParseLexicon(self, data: str) -> dict[str, Any] | None:
        """
        Attempt to decode input text as an ATProto Lexicon JSON document.

        Args:
            data (str): Raw input text.

        Returns:
            dict[str, Any] | None: Decoded Lexicon dictionary or ``None``.
        """
        stripped = data.lstrip()
        if not stripped.startswith("{"):
            return None
        try:
            loaded = json.loads(stripped)
        except json.JSONDecodeError:
            return None
        if not isinstance(loaded, dict):
            return None
        if (
            "lexicon" in loaded
            and isinstance(loaded.get("id"), str)
            and isinstance(loaded.get("defs"), dict)
        ):
            return loaded
        return None

    def _parseLexicon(self, lexicon: dict[str, Any]) -> dict[str, Any]:
        """
        Parse ATProto Lexicon JSON ``defs``, XRPC routes, properties, and
        schema limits.

        Args:
            lexicon (dict[str, Any]): Decoded ATProto Lexicon dictionary.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        nsid = lexicon["id"]
        parts = nsid.split(".")
        category = ".".join(parts[:-1]) if len(parts) > 2 else nsid
        lexicon_version = lexicon.get("lexicon")
        defs = lexicon["defs"]

        for def_name in sorted(defs):
            def_obj = defs[def_name]
            if not isinstance(def_obj, dict):
                continue
            def_type = str(def_obj.get("type") or "object")
            title = nsid if def_name == "main" else f"{nsid}#{def_name}"
            slug = f"#{nsid}" if def_name == "main" else f"#{nsid}-{def_name}"
            description = self._cleanText(str(def_obj.get("description") or ""))
            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            limits: dict[str, dict[str, Any]] = {}
            self._collectLexiconLimits(def_obj, def_name, limits)
            entry: dict[str, Any] = {
                "slug": slug,
                "category": category,
                "kind": def_type,
                "nsid": nsid,
                "def_name": def_name,
                "lexicon_version": lexicon_version,
                "nsids": [nsid],
            }
            if def_type == "query":
                entry["method"] = "GET"
                entry["path"] = f"/xrpc/{nsid}"
            elif def_type == "procedure":
                entry["method"] = "POST"
                entry["path"] = f"/xrpc/{nsid}"
            elif def_type == "subscription":
                entry["method"] = "WSS"
                entry["path"] = f"/xrpc/{nsid}"
            if description:
                entry["description"] = description
            if limits:
                entry["limits"] = limits
            props = self._extractLexiconProperties(def_obj)
            if props:
                entry["properties"] = props
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _collectLexiconLimits(
        self,
        node: dict[str, Any],
        path: str,
        limits: dict[str, dict[str, Any]],
    ) -> None:
        """
        Recursively collect schema limit constraints from an ATProto Lexicon
        definition node.

        Args:
            node (dict[str, Any]): Current Lexicon schema node.
            path (str): Dotted property path label.
            limits (dict[str, dict[str, Any]]): Output accumulator for constraints.
        """
        found: dict[str, Any] = {}
        for key in self._LIMIT_KEYS:
            if key in node:
                found[key] = node[key]
        if found:
            limits[path] = found

        props = node.get("properties")
        if isinstance(props, dict):
            for prop_name in sorted(props):
                prop_obj = props[prop_name]
                if isinstance(prop_obj, dict):
                    self._collectLexiconLimits(prop_obj, f"{path}.{prop_name}", limits)

        for container_key in ("parameters", "input", "output", "record", "items"):
            child = node.get(container_key)
            if isinstance(child, dict):
                self._collectLexiconLimits(child, f"{path}.{container_key}", limits)

        schema = node.get("schema")
        if isinstance(schema, dict):
            self._collectLexiconLimits(schema, f"{path}.schema", limits)

    def _extractLexiconProperties(self, def_obj: dict[str, Any]) -> list[str]:
        """
        List top-level property or parameter names declared by a Lexicon
        definition.

        Args:
            def_obj (dict[str, Any]): Lexicon definition object.

        Returns:
            list[str]: Sorted property names.
        """
        names: set[str] = set()
        for section_key in ("record", "parameters", "input", "output"):
            section = def_obj.get(section_key)
            if not isinstance(section, dict):
                continue
            target = (
                section.get("schema")
                if isinstance(section.get("schema"), dict)
                else section
            )
            props = target.get("properties")
            if isinstance(props, dict):
                names.update(str(k) for k in props)
        direct_props = def_obj.get("properties")
        if isinstance(direct_props, dict):
            names.update(str(k) for k in direct_props)
        return sorted(names)

    def _parseHtml(self, html: str) -> dict[str, Any]:
        """
        Parse Docusaurus or ATProto specification HTML using ``html5lib`` and
        BeautifulSoup ``find``/``find_all`` queries.

        Args:
            html (str): Printable HTML document text.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        soup = BeautifulSoup(html, "html5lib")
        for tag in soup.find_all(
            ["script", "style", "noscript", "nav", "footer", "svg"]
        ):
            tag.decompose()
        for hash_link in soup.find_all("a", class_="hash-link"):
            hash_link.decompose()

        root = (
            soup.find("article")
            or soup.find(class_="theme-doc-markdown")
            or soup.find(class_="markdown")
            or soup.find("main")
            or soup.find("body")
            or soup
        )
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        has_non_h1 = any(h.name != "h1" for h in headings)
        default_category = "Bluesky"
        current_h2: str | None = None

        for heading in headings:
            level = int(heading.name[1])
            title = (
                self._cleanText(heading.get_text(" ", strip=True))
                .rstrip("#\u200b ")
                .strip()
            )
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
            tables = self._extractHtmlTables(siblings)
            description = self._extractHtmlDescription(siblings)
            slug_id = heading.get("id")
            slug = (
                f"#{slug_id.strip()}"
                if isinstance(slug_id, str) and slug_id.strip()
                else f"#{self._slugify(title)}"
            )
            self._registerTextSection(
                ret,
                title=title,
                category=category,
                slug=slug,
                source_type="html",
                description=description,
                text=f"{title}\n{raw_text}",
                tables=tables,
            )

        return ret

    def _parseMarkdown(self, data: str) -> dict[str, Any]:
        """
        Parse ATProto specification Markdown documents while ignoring headings
        inside fenced code blocks.

        Args:
            data (str): Printable Markdown document text.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        content = self._stripFrontmatter(data)
        sections = self._splitMarkdownSections(content)
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not sections:
            return ret

        has_non_h1 = any(section["level"] > 1 for section in sections)
        default_category = "Bluesky"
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
            tables = self._extractMarkdownTables(body_lines)
            description = self._extractMarkdownDescription(body_lines)
            self._registerTextSection(
                ret,
                title=title,
                category=category,
                slug=f"#{self._slugify(title)}",
                source_type="markdown",
                description=description,
                text=f"{title}\n{body_text}",
                tables=tables,
            )

        return ret

    def _registerTextSection(
        self,
        ret: dict[str, Any],
        title: str,
        category: str,
        slug: str,
        source_type: str,
        description: str,
        text: str,
        tables: list[dict[str, Any]],
    ) -> None:
        """
        Populate an HTML or Markdown Bluesky/ATProto section entry in ``ret``.

        Args:
            ret (dict[str, Any]): Output accumulator dictionary.
            title (str): Section heading title.
            category (str): Parent category label.
            slug (str): Anchor fragment starting with ``#``.
            source_type (str): Format label (``"html"`` or ``"markdown"``).
            description (str): First prose paragraph description.
            text (str): Combined section text.
            tables (list[dict[str, Any]]): Extracted tables.
        """
        route_match = self._HTTP_ROUTE_RE.search(text)
        nsids = sorted({m.group(1).rstrip(".") for m in self._NSID_RE.finditer(text)})
        oauth_features = sorted(
            name
            for name, pattern in self._OAUTH_FEATURE_PATTERNS.items()
            if pattern.search(text)
        )
        limits = self._extractTextLimits(text, tables)
        endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
        toc_entry: dict[str, str] = {"endpoint": endpoint_name}
        if description:
            toc_entry["description"] = description
        ret["toc"].setdefault(category, []).append(toc_entry)

        entry: dict[str, Any] = {
            "slug": slug,
            "category": category,
            "source_type": source_type,
        }
        if description:
            entry["description"] = description
        if route_match:
            entry["method"] = route_match.group(1).upper()
            entry["path"] = route_match.group(2).rstrip(".,;:)")
            entry["kind"] = "xrpc" if "/xrpc/" in entry["path"] else "rest"
        elif oauth_features and not nsids:
            entry["kind"] = "oauth"
        elif nsids:
            entry["kind"] = "lexicon"
        else:
            entry["kind"] = "doc"
        if nsids:
            entry["nsids"] = nsids
        if oauth_features:
            entry["oauth_features"] = oauth_features
        if limits:
            entry["limits"] = limits
        if tables:
            entry["tables"] = tables
        ret["endpoints"][endpoint_name] = entry

    def _extractTextLimits(
        self, text: str, tables: list[dict[str, Any]]
    ) -> dict[str, Any]:
        """
        Extract schema limit values from prose and table rows.

        Args:
            text (str): Combined section text.
            tables (list[dict[str, Any]]): Parsed tables.

        Returns:
            dict[str, Any]: Mapping of constraint key to integer value.
        """
        limits: dict[str, Any] = {}
        for match in self._TEXT_LIMIT_RE.finditer(text):
            limits[match.group(1)] = int(match.group(2))
        for table in tables:
            for row in table["rows"]:
                if len(row) >= 2 and row[0] in self._LIMIT_KEYS and row[1].isdigit():
                    limits[row[0]] = int(row[1])
        return limits

    def _stripFrontmatter(self, data: str) -> str:
        """
        Remove optional leading YAML frontmatter delimited by ``---``.

        Args:
            data (str): Raw Markdown document text.

        Returns:
            str: Markdown text without leading frontmatter.
        """
        normalized = data.replace("\r\n", "\n").replace("\r", "\n")
        if normalized.startswith("---\n"):
            end_idx = normalized.find("\n---\n", 4)
            if end_idx != -1:
                return normalized[end_idx + 5 :]
        return normalized

    def _splitMarkdownSections(self, markdown: str) -> list[dict[str, Any]]:
        """
        Split Markdown text into heading-scoped sections while ignoring
        headings inside fenced code blocks.

        Args:
            markdown (str): Normalized Markdown text.

        Returns:
            list[dict[str, Any]]: Ordered section dictionaries.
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

    def _extractMarkdownTables(self, lines: list[str]) -> list[dict[str, Any]]:
        """
        Extract Markdown pipe tables from section lines.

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
        Split a Markdown pipe table row into trimmed cells.

        Args:
            row (str): Single pipe-delimited row.

        Returns:
            list[str]: Cleaned cell values.
        """
        stripped = row.strip()
        stripped = stripped.removeprefix("|")
        stripped = stripped.removesuffix("|")
        return [self._cleanText(cell.strip("` ")) for cell in stripped.split("|")]

    def _extractMarkdownDescription(self, lines: list[str]) -> str:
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
            if in_fence or not stripped or stripped.startswith(("|", "-", "*", ">")):
                continue
            return self._cleanText(stripped.replace("`", ""))
        return ""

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

    def _extractHtmlTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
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

    def _extractHtmlDescription(self, siblings: list[Tag]) -> str:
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
    parser = BlueskyParser()
    parser.main()
