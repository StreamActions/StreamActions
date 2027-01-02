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
Dual-format parser for Tiltify v5 OpenAPI JSON specifications and Redocly HTML
API reference pages.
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


class TiltifyParser(BaseParser):
    """
    Dual-format parser supporting Tiltify OpenAPI JSON specifications
    (``paths``, ``webhooks``, and ``components.schemas``) as well as Redocly
    HTML reference pages covering v5 resources and webhook headers/events.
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
    _HTTP_ROUTE_RE = re.compile(
        r"\b(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+((?:/|https?://)[^\s<\"'`),;]+)"
    )
    _WEBHOOK_HEADER_RE = re.compile(r"\b(X-Tiltify-[A-Za-z0-9-]+)\b", re.IGNORECASE)
    _EVENT_NAME_RE = re.compile(
        r"\b((?:public|private):[a-z0-9_]+:[a-z0-9_.-]+|[a-z][a-z0-9_]*\.[a-z][a-z0-9_.]*)\b"
    )
    _RESOURCE_GROUPS = ("facts", "polls", "rewards", "milestones", "donations")
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a Tiltify OpenAPI JSON specification or Redocly HTML page into
        ``toc`` and ``endpoints``.

        Args:
            data (str): Printable OpenAPI JSON or HTML document text.

        Returns:
            dict[str, Any]: Parsed documentation dictionary containing ``toc`` and
            ``endpoints``.
        """
        spec = self._tryParseOpenApi(data)
        if spec is not None:
            return self._parseOpenApi(spec)
        return self._parseHtml(data)

    def _tryParseOpenApi(self, data: str) -> dict[str, Any] | None:
        """
        Attempt to decode input text as an OpenAPI JSON dictionary.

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
        Parse Tiltify OpenAPI ``paths``, ``webhooks``, and ``components.schemas``
        definitions.

        Args:
            spec (dict[str, Any]): Decoded OpenAPI specification dictionary.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}

        paths = spec.get("paths")
        if isinstance(paths, dict):
            self._parseOpenApiPaths(paths, ret)

        components = spec.get("components")
        schemas = (
            components["schemas"]
            if isinstance(components, dict)
            and isinstance(components.get("schemas"), dict)
            else {}
        )

        webhooks: dict[str, Any] = {}
        if isinstance(spec.get("webhooks"), dict):
            webhooks.update(spec["webhooks"])
        if isinstance(spec.get("x-webhooks"), dict):
            for key, value in spec["x-webhooks"].items():
                webhooks.setdefault(key, value)
        if webhooks:
            self._parseOpenApiWebhooks(webhooks, schemas, ret)

        if schemas:
            self._parseOpenApiSchemas(schemas, ret)

        return ret

    def _parseOpenApiPaths(self, paths: dict[str, Any], ret: dict[str, Any]) -> None:
        """
        Add OpenAPI ``paths`` operations into ``ret["toc"]`` and
        ``ret["endpoints"]``.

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
                resource_group = self._detectResourceGroup(
                    f"{path_str} {' '.join(str(t) for t in tags)}"
                )
                category = (
                    str(tags[0]).strip()
                    if tags
                    else (resource_group.capitalize() if resource_group else "Paths")
                )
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
                header_text = " ".join(
                    [
                        description,
                        " ".join(str(p.get("name") or "") for p in parameters),
                    ]
                )
                webhook_headers = self._extractWebhookHeaders(header_text)

                entry: dict[str, Any] = {
                    "slug": slug,
                    "category": category,
                    "kind": "path",
                    "method": method.upper(),
                    "path": path_str,
                }
                if resource_group:
                    entry["resource_group"] = resource_group
                if operation.get("operationId"):
                    entry["operation_id"] = str(operation["operationId"])
                if description:
                    entry["description"] = description
                if parameters:
                    entry["parameters"] = parameters
                if webhook_headers:
                    entry["webhook_headers"] = webhook_headers
                if responses:
                    entry["responses"] = responses
                ret["endpoints"][endpoint_name] = entry

    def _parseOpenApiWebhooks(
        self,
        webhooks: dict[str, Any],
        schemas: dict[str, Any],
        ret: dict[str, Any],
    ) -> None:
        """
        Add OpenAPI ``webhooks`` entries into ``ret["toc"]`` and
        ``ret["endpoints"]``.

        Args:
            webhooks (dict[str, Any]): OpenAPI ``webhooks`` mapping.
            schemas (dict[str, Any]): OpenAPI ``components.schemas`` mapping
                used to resolve local ``$ref`` targets.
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
            shared_params = hook_item.get("parameters") or []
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

                parameters = self._extractOperationParams(
                    shared_params, operation.get("parameters") or []
                )
                refs, events = self._extractRequestBodyInfo(
                    operation.get("requestBody") or {}, schemas
                )
                text_events = self._extractEventNames(f"{hook_name} {description}")
                all_events = sorted(set(events) | set(text_events))
                header_text = " ".join(
                    [
                        description,
                        " ".join(str(p.get("name") or "") for p in parameters),
                    ]
                )
                webhook_headers = self._extractWebhookHeaders(header_text)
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
                if parameters:
                    entry["parameters"] = parameters
                if webhook_headers:
                    entry["webhook_headers"] = webhook_headers
                if refs:
                    entry["request_schemas"] = refs
                if all_events:
                    entry["event_types"] = all_events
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

    def _parseHtml(self, html: str) -> dict[str, Any]:
        """
        Parse Tiltify Redocly HTML documentation pages using ``html5lib`` and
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

        root = (
            soup.find(class_="api-content")
            or soup.find(class_="redoc-wrap")
            or soup.find("main")
            or soup.find("article")
            or soup.find("body")
            or soup
        )
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        default_category = "Tiltify"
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

            siblings = self._collectSectionNodes(heading)
            raw_text = " ".join(s.get_text(" ", strip=True) for s in siblings)
            combined_text = f"{title} {raw_text}"
            tables = self._extractTables(siblings)
            description = self._extractDescription(siblings)
            route_match = self._HTTP_ROUTE_RE.search(combined_text)
            webhook_headers = self._extractWebhookHeaders(combined_text)
            events = self._extractEventNames(combined_text)
            resource_group = self._detectResourceGroup(
                f"{category} {title} {route_match.group(2) if route_match else ''}"
            )
            slug = self._extractHeadingSlug(heading, title)
            endpoint_name = self._uniqueEndpointName(title, category, ret["endpoints"])
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            entry: dict[str, Any] = {
                "slug": slug,
                "category": category,
                "source_type": "redocly-html",
            }
            if description:
                entry["description"] = description
            if resource_group:
                entry["resource_group"] = resource_group
            if route_match:
                entry["method"] = route_match.group(1).upper()
                entry["path"] = route_match.group(2)
                entry["kind"] = "rest"
            elif webhook_headers or events:
                entry["kind"] = "webhook"
            else:
                entry["kind"] = "doc"
            if webhook_headers:
                entry["webhook_headers"] = webhook_headers
            if events:
                entry["event_types"] = events
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _collectSectionNodes(self, heading: Tag) -> list[Tag]:
        """
        Collect sibling nodes following a heading, including Redocly section
        wrapper contents when headings are isolated in a header container.

        Args:
            heading (Tag): Starting heading tag.

        Returns:
            list[Tag]: Section content tags up to the next heading.
        """
        siblings = self._collectSiblings(heading)
        if siblings:
            return siblings
        parent = heading.parent
        if isinstance(parent, Tag) and parent.name in ("div", "header", "section"):
            parent_siblings = self._collectSiblings(parent)
            if parent_siblings:
                return parent_siblings
        return []

    def _collectSiblings(self, node: Tag) -> list[Tag]:
        """
        Collect HTML sibling tags following a node until the next heading or
        section wrapper containing a heading.

        Args:
            node (Tag): Starting tag.

        Returns:
            list[Tag]: Sibling tags belonging to the current section.
        """
        siblings: list[Tag] = []
        for sibling in node.find_next_siblings():
            if not isinstance(sibling, Tag):
                continue
            if sibling.name in ("h1", "h2", "h3", "h4", "h5", "h6"):
                break
            if sibling.has_attr("data-section-id"):
                break
            if sibling.find(["h1", "h2", "h3", "h4", "h5", "h6"]):
                break
            siblings.append(sibling)
        return siblings

    def _extractHeadingSlug(self, heading: Tag, title: str) -> str:
        """
        Resolve an anchor fragment from a heading or its enclosing Redocly
        ``data-section-id`` wrapper.

        Args:
            heading (Tag): Heading tag.
            title (str): Fallback heading text.

        Returns:
            str: Fragment slug starting with ``#``.
        """
        heading_id = heading.get("id")
        if isinstance(heading_id, str) and heading_id.strip():
            return f"#{heading_id.strip()}"
        parent = heading.parent
        while isinstance(parent, Tag) and parent.name in ("div", "section", "header"):
            section_id = parent.get("data-section-id")
            if isinstance(section_id, str) and section_id.strip():
                return f"#{section_id.strip()}"
            parent_id = parent.get("id")
            if isinstance(parent_id, str) and parent_id.strip():
                return f"#{parent_id.strip()}"
            parent = parent.parent
        return f"#{self._slugify(title)}"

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
        self, request_body: dict[str, Any], schemas: dict[str, Any]
    ) -> tuple[list[str], list[str]]:
        """
        Extract schema references and event names from a webhook request body.

        Args:
            request_body (dict[str, Any]): OpenAPI ``requestBody`` mapping.
            schemas (dict[str, Any]): OpenAPI ``components.schemas`` mapping
                used to resolve local ``$ref`` targets.

        Returns:
            tuple[list[str], list[str]]: Sorted ``(schema_refs, event_types)``
            lists.
        """
        refs: set[str] = set()
        events: set[str] = set()
        visited: set[str] = set()
        content = request_body.get("content")
        if not isinstance(content, dict):
            return [], []
        for media_obj in content.values():
            if not isinstance(media_obj, dict):
                continue
            schema = media_obj.get("schema")
            if isinstance(schema, dict):
                self._collectSchemaRefsAndEvents(schema, schemas, refs, events, visited)
        return sorted(refs), sorted(events)

    def _collectSchemaRefsAndEvents(
        self,
        schema: dict[str, Any],
        schemas: dict[str, Any],
        refs: set[str],
        events: set[str],
        visited: set[str],
    ) -> None:
        """
        Recursively collect ``$ref`` targets and event enum values from an
        OpenAPI schema fragment, resolving local ``#/components/schemas/``
        references.

        Args:
            schema (dict[str, Any]): OpenAPI schema mapping.
            schemas (dict[str, Any]): OpenAPI ``components.schemas`` mapping.
            refs (set[str]): Output accumulator for schema reference strings.
            events (set[str]): Output accumulator for event names.
            visited (set[str]): Set of already expanded local schema names.
        """
        ref = schema.get("$ref")
        if isinstance(ref, str) and ref.strip():
            ref_val = ref.strip()
            refs.add(ref_val)
            prefix = "#/components/schemas/"
            if ref_val.startswith(prefix):
                schema_name = ref_val[len(prefix) :]
                if schema_name not in visited and isinstance(
                    schemas.get(schema_name), dict
                ):
                    visited.add(schema_name)
                    self._collectSchemaRefsAndEvents(
                        schemas[schema_name], schemas, refs, events, visited
                    )
        for composite in ("oneOf", "anyOf", "allOf"):
            subschemas = schema.get(composite)
            if isinstance(subschemas, list):
                for sub in subschemas:
                    if isinstance(sub, dict):
                        self._collectSchemaRefsAndEvents(
                            sub, schemas, refs, events, visited
                        )
        props = schema.get("properties")
        if isinstance(props, dict):
            for prop_name, prop_obj in props.items():
                if not isinstance(prop_obj, dict):
                    continue
                if prop_name in ("type", "event", "event_type") and isinstance(
                    prop_obj.get("enum"), list
                ):
                    for item in prop_obj["enum"]:
                        if isinstance(item, str):
                            events.add(item)
                self._collectSchemaRefsAndEvents(
                    prop_obj, schemas, refs, events, visited
                )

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

    def _extractWebhookHeaders(self, text: str) -> list[str]:
        """
        Extract Tiltify webhook header names such as ``X-Tiltify-Signature`` and
        ``X-Tiltify-Verision``.

        Args:
            text (str): Source text to scan.

        Returns:
            list[str]: Sorted unique header names preserving original casing.
        """
        return sorted(
            {match.group(1) for match in self._WEBHOOK_HEADER_RE.finditer(text)}
        )

    def _extractEventNames(self, text: str) -> list[str]:
        """
        Extract dotted or colon-delimited Tiltify webhook event names from text.

        Args:
            text (str): Source text to scan.

        Returns:
            list[str]: Sorted unique event names.
        """
        return sorted(
            {
                match.group(1)
                for match in self._EVENT_NAME_RE.finditer(text)
                if not match.group(1).startswith(
                    ("v5api.", "api.", "www.", "developers.")
                )
                and not match.group(1).endswith(
                    (".com", ".json", ".html", ".org", ".io")
                )
            }
        )

    def _detectResourceGroup(self, text: str) -> str | None:
        """
        Identify Tiltify v5 resource groups such as ``facts``, ``polls``,
        ``rewards``, ``milestones``, or ``donations``.

        Args:
            text (str): Path, tag, or heading text to classify.

        Returns:
            str | None: Matching resource group name or ``None``.
        """
        lowered = text.lower()
        for group in self._RESOURCE_GROUPS:
            if re.search(rf"\b{group}\b", lowered):
                return group
        return None

    def _extractTables(self, siblings: list[Tag]) -> list[dict[str, Any]]:
        """
        Extract HTML tables from section sibling tags.

        Args:
            siblings (list[Tag]): Section content tags.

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
        Extract the first non-empty paragraph from section sibling tags.

        Args:
            siblings (list[Tag]): Section content tags.

        Returns:
            str: Cleaned description text, or an empty string.
        """
        for sibling in siblings:
            paragraph = sibling if sibling.name == "p" else sibling.find("p")
            if paragraph is not None:
                text = self._cleanText(paragraph.get_text(" ", strip=True))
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
    parser = TiltifyParser()
    parser.main()
