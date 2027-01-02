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
Multi-format parser for Buy Me a Coffee OpenAPI JSON specifications, HTML
developer portal documentation pages, and Markdown API references.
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


class BuyMeACoffeeParser(BaseParser):
    """
    Multi-format parser supporting Buy Me a Coffee OpenAPI JSON documents
    (``paths``, ``webhooks``, and ``components.schemas``), HTML developer portal
    pages, and Markdown API reference documents.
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
    _HTML_TAG_RE = re.compile(
        r"<\s*(?:!doctype|html|head|body|main|article|div|section|h[1-6])\b",
        re.IGNORECASE,
    )
    _HEADING_RE = re.compile(r"^(#{1,6})\s+(.+?)\s*#*\s*$")
    _FENCE_RE = re.compile(r"^\s*(`{3,}|~{3,})")
    _TABLE_SEP_RE = re.compile(r"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)+\|?\s*$")
    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s<\"'`]+)"
    )
    _MD_HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)[`*\t ]+((?:/|https?://)[^\s<\"'`),;`]+)"
    )
    _V1_PATH_RE = re.compile(r"(/v1(?:/[A-Za-z0-9_{}.:-]+)*)(?![A-Za-z0-9])")
    _EVENT_NAME_RE = re.compile(r"\b([a-z][a-z0-9_]*\.[a-z][a-z0-9_.]*)\b")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a Buy Me a Coffee OpenAPI JSON specification, HTML portal page, or
        Markdown API reference into ``toc`` and ``endpoints``.

        Args:
            data (str): Printable OpenAPI JSON, HTML, or Markdown document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        spec = self._tryParseOpenApi(data)
        if spec is not None:
            return self._parseOpenApi(spec)
        if self._HTML_TAG_RE.search(data):
            return self._parseHtml(data)
        return self._parseMarkdown(data)

    def _tryParseOpenApi(self, data: str) -> dict[str, Any] | None:
        """
        Attempt to decode input text as an OpenAPI JSON dictionary.

        Args:
            data (str): Raw input text.

        Returns:
            dict[str, Any] | None: Parsed OpenAPI dictionary or ``None``.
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
        if any(
            key in loaded
            for key in (
                "openapi",
                "swagger",
                "paths",
                "webhooks",
                "x-webhooks",
                "components",
            )
        ):
            return loaded
        return None

    def _parseOpenApi(self, spec: dict[str, Any]) -> dict[str, Any]:
        """
        Parse OpenAPI ``paths``, ``webhooks``, and ``components.schemas`` entries.

        Args:
            spec (dict[str, Any]): Decoded OpenAPI JSON specification.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}

        paths = spec.get("paths")
        if isinstance(paths, dict):
            self._parseOpenApiPaths(paths, ret)

        webhooks: dict[str, Any] = {}
        if isinstance(spec.get("webhooks"), dict):
            webhooks.update(spec["webhooks"])
        if isinstance(spec.get("x-webhooks"), dict):
            for key, value in spec["x-webhooks"].items():
                webhooks.setdefault(key, value)
        if webhooks:
            self._parseOpenApiWebhooks(webhooks, ret)

        components = spec.get("components")
        if isinstance(components, dict) and isinstance(components.get("schemas"), dict):
            self._parseOpenApiSchemas(components["schemas"], ret)

        return ret

    def _parseOpenApiPaths(self, paths: dict[str, Any], ret: dict[str, Any]) -> None:
        """
        Add OpenAPI ``paths`` operations into ``ret["toc"]`` and ``ret["endpoints"]``.

        Args:
            paths (dict[str, Any]): OpenAPI ``paths`` mapping.
            ret (dict[str, Any]): Output accumulator dictionary.
        """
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
            for method in methods:
                operation = path_item[method]
                tags = operation.get("tags") or []
                category = str(tags[0]).strip() if tags else "Paths"
                raw_name = (
                    operation.get("summary")
                    or operation.get("operationId")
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
                    "kind": "path",
                    "method": method.upper(),
                    "path": path_str,
                }
                if operation.get("operationId"):
                    entry["operation_id"] = str(operation["operationId"])
                if description:
                    entry["description"] = description
                if parameters:
                    entry["parameters"] = parameters
                if responses:
                    entry["responses"] = responses
                ret["endpoints"][endpoint_name] = entry

    def _parseOpenApiWebhooks(
        self, webhooks: dict[str, Any], ret: dict[str, Any]
    ) -> None:
        """
        Add OpenAPI ``webhooks`` entries into ``ret["toc"]`` and ``ret["endpoints"]``.

        Args:
            webhooks (dict[str, Any]): OpenAPI ``webhooks`` mapping.
            ret (dict[str, Any]): Output accumulator dictionary.
        """
        for hook_name in sorted(webhooks):
            if hook_name.startswith("x-"):
                continue
            hook_item = webhooks[hook_name]
            if not isinstance(hook_item, dict):
                continue
            methods = [
                m for m in self._HTTP_METHODS if isinstance(hook_item.get(m), dict)
            ]
            for method in methods:
                operation = hook_item[method]
                tags = operation.get("tags") or []
                category = str(tags[0]).strip() if tags else "Webhooks"
                raw_name = (
                    operation.get("summary")
                    or operation.get("operationId")
                    or hook_name
                )
                title = self._cleanText(str(raw_name))
                description = self._cleanText(str(operation.get("description") or ""))
                slug = f"#webhook-{self._slugify(hook_name)}"
                if len(methods) > 1:
                    slug = f"{slug}-{method}"
                endpoint_name = self._uniqueEndpointName(
                    title, category, ret["endpoints"]
                )
                toc_entry: dict[str, str] = {"endpoint": endpoint_name}
                if description:
                    toc_entry["description"] = description
                ret["toc"].setdefault(category, []).append(toc_entry)

                refs, events = self._extractRequestBodyInfo(
                    operation.get("requestBody") or {}
                )
                responses = self._extractResponses(operation.get("responses") or {})
                entry: dict[str, Any] = {
                    "slug": slug,
                    "category": category,
                    "kind": "webhook",
                    "webhook": hook_name,
                    "method": method.upper(),
                }
                if description:
                    entry["description"] = description
                if refs:
                    entry["request_schemas"] = refs
                if events:
                    entry["event_types"] = events
                if responses:
                    entry["responses"] = responses
                ret["endpoints"][endpoint_name] = entry

    def _parseOpenApiSchemas(
        self, schemas: dict[str, Any], ret: dict[str, Any]
    ) -> None:
        """
        Add OpenAPI ``components.schemas`` entries into ``ret["toc"]`` and
        ``ret["endpoints"]``.

        Args:
            schemas (dict[str, Any]): OpenAPI ``components.schemas`` mapping.
            ret (dict[str, Any]): Output accumulator dictionary.
        """
        category = "Schemas"
        for schema_name in sorted(schemas):
            schema_obj = schemas[schema_name]
            if not isinstance(schema_obj, dict):
                continue
            description = self._cleanText(str(schema_obj.get("description") or ""))
            endpoint_name = self._uniqueEndpointName(
                schema_name, category, ret["endpoints"]
            )
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            properties_out: dict[str, dict[str, Any]] = {}
            raw_props = schema_obj.get("properties")
            if isinstance(raw_props, dict):
                for prop_name in sorted(raw_props):
                    prop_spec = raw_props[prop_name]
                    if not isinstance(prop_spec, dict):
                        continue
                    prop_info: dict[str, Any] = {}
                    if isinstance(prop_spec.get("type"), str):
                        prop_info["type"] = prop_spec["type"]
                    elif isinstance(prop_spec.get("$ref"), str):
                        prop_info["ref"] = prop_spec["$ref"]
                    if prop_spec.get("description"):
                        prop_info["description"] = self._cleanText(
                            str(prop_spec["description"])
                        )
                    if isinstance(prop_spec.get("enum"), list):
                        prop_info["enum"] = [str(v) for v in prop_spec["enum"]]
                    properties_out[prop_name] = prop_info

            entry: dict[str, Any] = {
                "slug": f"#schema-{self._slugify(schema_name)}",
                "category": category,
                "kind": "schema",
            }
            if isinstance(schema_obj.get("type"), str):
                entry["schema_type"] = schema_obj["type"]
            if description:
                entry["description"] = description
            required = schema_obj.get("required")
            if isinstance(required, list) and required:
                entry["required"] = sorted(str(r) for r in required)
            if properties_out:
                entry["properties"] = properties_out
            if isinstance(schema_obj.get("enum"), list):
                entry["enum"] = [str(v) for v in schema_obj["enum"]]
            ret["endpoints"][endpoint_name] = entry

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

    def _extractRequestBodyInfo(
        self, request_body: dict[str, Any]
    ) -> tuple[list[str], list[str]]:
        """
        Extract schema references and event type enum values from a webhook requestBody.

        Args:
            request_body (dict[str, Any]): OpenAPI ``requestBody`` mapping.

        Returns:
            tuple[list[str], list[str]]: Sorted ``(schema_refs, event_types)`` lists.
        """
        refs: set[str] = set()
        events: set[str] = set()
        content = request_body.get("content")
        if not isinstance(content, dict):
            return [], []
        for media_obj in content.values():
            if not isinstance(media_obj, dict):
                continue
            schema = media_obj.get("schema")
            if not isinstance(schema, dict):
                continue
            self._collectSchemaRefsAndEvents(schema, refs, events)
        return sorted(refs), sorted(events)

    def _collectSchemaRefsAndEvents(
        self, schema: dict[str, Any], refs: set[str], events: set[str]
    ) -> None:
        """
        Collect ``$ref`` targets and ``type`` enum values recursively from a schema.

        Args:
            schema (dict[str, Any]): OpenAPI schema fragment.
            refs (set[str]): Output accumulator for schema reference strings.
            events (set[str]): Output accumulator for event type names.
        """
        ref = schema.get("$ref")
        if isinstance(ref, str) and ref.strip():
            refs.add(ref.strip())
        for composite in ("oneOf", "anyOf", "allOf"):
            subschemas = schema.get(composite)
            if isinstance(subschemas, list):
                for sub in subschemas:
                    if isinstance(sub, dict):
                        self._collectSchemaRefsAndEvents(sub, refs, events)
        props = schema.get("properties")
        if isinstance(props, dict):
            for prop_name, prop_obj in props.items():
                if not isinstance(prop_obj, dict):
                    continue
                if prop_name in ("type", "event") and isinstance(
                    prop_obj.get("enum"), list
                ):
                    for item in prop_obj["enum"]:
                        if isinstance(item, str):
                            events.add(item)
                self._collectSchemaRefsAndEvents(prop_obj, refs, events)

    def _extractResponses(self, responses: dict[str, Any]) -> dict[str, str]:
        """
        Summarize OpenAPI response status codes and descriptions deterministically.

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

    def _parseHtml(self, html: str) -> dict[str, Any]:
        """
        Parse Buy Me a Coffee HTML developer portal pages using ``html5lib``.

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

        root = (
            soup.find("main")
            or soup.find("article")
            or soup.find(class_="content")
            or soup.find("body")
            or soup
        )
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        default_category = "Buy Me a Coffee"
        has_non_h1 = any(h.name != "h1" for h in headings)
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
            raw_text = " ".join(s.get_text(" ", strip=True) for s in siblings)
            tables = self._extractTables(siblings)
            description = self._extractDescription(siblings)
            route_match = self._HTTP_ROUTE_RE.search(f"{title} {raw_text}")
            events = sorted(
                {
                    match.group(1)
                    for match in self._EVENT_NAME_RE.finditer(f"{title} {raw_text}")
                    if not match.group(1).startswith(("api.", "www.", "developers."))
                    and not match.group(1).endswith((".com", ".json", ".html"))
                }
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
                "source_type": "html",
            }
            if description:
                entry["description"] = description
            if route_match:
                entry["method"] = route_match.group(1).upper()
                entry["path"] = route_match.group(2)
                entry["kind"] = "rest"
            elif events:
                entry["kind"] = "webhook"
            else:
                entry["kind"] = "doc"
            if events:
                entry["event_types"] = events
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _parseMarkdown(self, data: str) -> dict[str, Any]:
        """
        Parse Buy Me a Coffee Markdown API reference documents (such as Docsify
        ``apireference.md``), ignoring headings inside fenced code blocks.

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
        default_category = "Buy Me a Coffee"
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
            tables = self._extractMarkdownTables(body_lines)
            description = self._extractMarkdownDescription(body_lines)
            routes = self._extractMarkdownRoutes(combined_text)
            v1_paths = sorted(
                {
                    match.group(1).rstrip(".,;:)")
                    for match in self._V1_PATH_RE.finditer(combined_text)
                }
            )
            events = sorted(
                {
                    match.group(1)
                    for match in self._EVENT_NAME_RE.finditer(combined_text)
                    if not match.group(1).startswith(("api.", "www.", "developers."))
                    and not match.group(1).endswith((".com", ".json", ".html", ".md"))
                }
            )

            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            entry: dict[str, Any] = {
                "slug": f"#{self._slugify(title)}",
                "category": category,
                "source_type": "markdown",
            }
            if description:
                entry["description"] = description
            if routes:
                entry["method"] = routes[0]["method"]
                entry["path"] = routes[0]["path"]
                entry["kind"] = "rest"
                if len(routes) > 1:
                    entry["routes"] = routes
            elif v1_paths:
                entry["path"] = v1_paths[0]
                entry["kind"] = "rest"
                if len(v1_paths) > 1:
                    entry["routes"] = [{"path": path} for path in v1_paths]
            elif events:
                entry["kind"] = "webhook"
            else:
                entry["kind"] = "doc"
            if events:
                entry["event_types"] = events
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _extractMarkdownRoutes(self, text: str) -> list[dict[str, str]]:
        """
        Extract unique HTTP method and path routes from Markdown section text.

        Args:
            text (str): Combined heading and body text.

        Returns:
            list[dict[str, str]]: Ordered unique ``{"method", "path"}`` entries.
        """
        routes: list[dict[str, str]] = []
        seen: set[tuple[str, str]] = set()
        for match in self._MD_HTTP_ROUTE_RE.finditer(text):
            method = match.group(1).upper()
            path = match.group(2).rstrip(".,;:)")
            key = (method, path)
            if key not in seen:
                seen.add(key)
                routes.append({"method": method, "path": path})
        return routes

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

    def _extractTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from portal section siblings.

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
        Extract the first non-empty prose paragraph from HTML section siblings.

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
    parser = BuyMeACoffeeParser()
    parser.main()
