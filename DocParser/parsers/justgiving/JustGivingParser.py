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
Dual-format parser for JustGiving Blackbaud SKY API portal HTML pages and
OpenAPI JSON specifications.
"""

import json
import re
import sys
import traceback
from pathlib import Path
from typing import Any
from urllib.parse import parse_qs, urlsplit

import requests
from bs4 import BeautifulSoup, Tag

_PARSERS_DIR = str(Path(__file__).resolve().parent.parent)
if _PARSERS_DIR not in sys.path:
    sys.path.insert(0, _PARSERS_DIR)

from BaseParser import BaseParser


class JustGivingParser(BaseParser):
    """
    Parser supporting Blackbaud SKY API OpenAPI JSON documents and portal HTML
    pages for JustGiving ``/jg/consumer/...`` and ``/jg/data/...`` APIs, OAuth2
    PKCE, ``Bb-Api-Subscription-Key`` headers, and quota tiers.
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
    _JG_PATH_RE = re.compile(r"(/jg/(?:consumer|data)/[A-Za-z0-9_{}./:-]+)")
    _SUB_KEY_RE = re.compile(r"\bBb-Api-Subscription-Key\b", re.IGNORECASE)
    _PKCE_RE = re.compile(
        r"\b(pkce|code_challenge|code_verifier|s256)\b", re.IGNORECASE
    )
    _QUOTA_RE = re.compile(
        r"\b(quota|tier|rate\s*limit|calls\s+per|requests\s+per|per\s+second|per\s+minute|per\s+day)\b",
        re.IGNORECASE,
    )
    _NON_SLUG_RE = re.compile(r"[^a-z0-9\s_-]+")
    _WS_OR_DASH_RE = re.compile(r"[\s-]+")

    def fetchUrl(self, url: str) -> str:
        """
        Fetch a URL and return printable response text, adding the OpenAPI
        ``Accept`` header for Blackbaud SKY API export URLs.

        URLs targeting ``developer.sky.blackbaud.com/developer/apis/`` with
        ``export=true`` send ``Accept: application/vnd.oai.openapi+json`` along
        with the ``streamactions.doc.parser/1`` User-Agent. Non-200 responses
        write ``<out>.stderr.txt`` (or ``stderr.txt``) and exit with status 1.
        All other URLs delegate to ``super().fetchUrl(url)``.

        Args:
            url (str): The URL to fetch.

        Returns:
            str: The printable response text.
        """
        parsed = urlsplit(url)
        query = parse_qs(parsed.query)
        is_blackbaud_export = (
            parsed.hostname == "developer.sky.blackbaud.com"
            and parsed.path.startswith("/developer/apis/")
            and any(val.lower() == "true" for val in query.get("export", ()))
        )
        if not is_blackbaud_export:
            return super().fetchUrl(url)

        resp = requests.get(
            url,
            headers={
                "User-Agent": "streamactions.doc.parser/1",
                "Accept": "application/vnd.oai.openapi+json",
            },
        )
        if resp.status_code != 200:
            errorstr = "Encountered an error while fetching the URL"
            out = getattr(self, "_out", None)
            try:
                fname = out + ".stderr.txt" if out else "stderr.txt"
                errorstr = f"Error: HTTP status code {resp.status_code} for URL {url}\n"
                if resp.headers:
                    errorstr += f"\nResponse headers:\n{json.dumps(dict(resp.headers), indent=4)}\n"
                if resp.text:
                    errorstr += f"\nResponse body:\n{resp.text}\n"
                with open(fname, "w", encoding="utf8") as err_file:
                    err_file.write(errorstr)
            # Intentionally broad so error details still print if writing the stderr file fails.
            except Exception:  # noqa: BLE001
                print(errorstr)
                print(
                    "\n\nAdditionally, an exception was encountered while trying to write the error file:\n"
                )
                traceback.print_exc()
            sys.exit(1)
        return "".join(c for c in resp.text if c in self.printable)

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse a JustGiving Blackbaud SKY API OpenAPI JSON specification or
        portal HTML page into ``toc`` and ``endpoints``.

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
        if any(key in loaded for key in ("openapi", "swagger", "paths", "components")):
            return loaded
        return None

    def _parseOpenApi(self, spec: dict[str, Any]) -> dict[str, Any]:
        """
        Parse JustGiving OpenAPI ``paths``, ``components.securitySchemes``, and
        ``components.schemas`` entries.

        Args:
            spec (dict[str, Any]): Decoded OpenAPI JSON specification.

        Returns:
            dict[str, Any]: Parsed ``toc`` and ``endpoints`` dictionary.
        """
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        info_desc = ""
        if isinstance(spec.get("info"), dict):
            info_desc = self._cleanText(str(spec["info"].get("description") or ""))
        global_quota_notes = self._extractQuotaLines(info_desc)
        server_url = ""
        servers = spec.get("servers")
        if isinstance(servers, list):
            for server in servers:
                if isinstance(server, dict):
                    candidate = server.get("url")
                    if isinstance(candidate, str) and candidate.strip():
                        server_url = candidate.strip().rstrip("/")
                        break

        paths = spec.get("paths")
        if isinstance(paths, dict):
            self._parseOpenApiPaths(paths, global_quota_notes, ret, server_url)

        components = spec.get("components")
        if isinstance(components, dict):
            security_schemes = components.get("securitySchemes")
            if isinstance(security_schemes, dict):
                self._parseSecuritySchemes(security_schemes, ret)
            schemas = components.get("schemas")
            if isinstance(schemas, dict):
                self._parseOpenApiSchemas(schemas, ret)

        return ret

    def _parseOpenApiPaths(
        self,
        paths: dict[str, Any],
        global_quota_notes: list[str],
        ret: dict[str, Any],
        server_url: str = "",
    ) -> None:
        """
        Add OpenAPI ``paths`` operations into ``ret["toc"]`` and
        ``ret["endpoints"]``.

        Args:
            paths (dict[str, Any]): OpenAPI ``paths`` mapping.
            global_quota_notes (list[str]): Quota guidance extracted from API info.
            ret (dict[str, Any]): Output accumulator dictionary.
            server_url (str): Optional OpenAPI server base URL.
        """
        normalized_base = server_url.strip().rstrip("/")
        for path_str in sorted(paths):
            if path_str.startswith("x-"):
                continue
            path_item = paths[path_str]
            if not isinstance(path_item, dict):
                continue
            normalized_path = path_str if path_str.startswith("/") else f"/{path_str}"
            full_url = f"{normalized_base}{normalized_path}" if normalized_base else ""
            surface_target = full_url or path_str
            methods = [
                m for m in self._HTTP_METHODS if isinstance(path_item.get(m), dict)
            ]
            shared_params = path_item.get("parameters") or []
            for method in methods:
                operation = path_item[method]
                tags = operation.get("tags") or []
                api_surface = self._detectApiSurface(surface_target)
                category = (
                    str(tags[0]).strip()
                    if tags
                    else (
                        f"JustGiving {api_surface.capitalize()}"
                        if api_surface
                        else "Paths"
                    )
                )
                raw_name = (
                    operation.get("summary")
                    or operation.get("operationId")
                    or f"{method.upper()} {path_str}"
                )
                title = self._cleanText(str(raw_name))
                description = self._cleanText(str(operation.get("description") or ""))
                slug = (
                    normalized_path
                    if len(methods) == 1
                    else f"{normalized_path}#{method}"
                )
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
                auth_text = " ".join(
                    [
                        description,
                        " ".join(str(p.get("name") or "") for p in parameters),
                    ]
                )
                auth_info = self._extractAuthRequirements(auth_text)
                quota_notes = self._extractQuotaLines(description) or list(
                    global_quota_notes
                )
                responses = self._extractResponses(operation.get("responses") or {})

                entry: dict[str, Any] = {
                    "slug": slug,
                    "category": category,
                    "kind": "path",
                    "method": method.upper(),
                    "path": path_str,
                }
                if normalized_base:
                    entry["base_url"] = normalized_base
                    entry["full_url"] = full_url
                if api_surface:
                    entry["api_surface"] = api_surface
                if operation.get("operationId"):
                    entry["operation_id"] = str(operation["operationId"])
                if description:
                    entry["description"] = description
                if parameters:
                    entry["parameters"] = parameters
                if auth_info:
                    entry["auth_requirements"] = auth_info
                if quota_notes:
                    entry["quota_notes"] = quota_notes
                if responses:
                    entry["responses"] = responses
                ret["endpoints"][endpoint_name] = entry

    def _parseSecuritySchemes(
        self, security_schemes: dict[str, Any], ret: dict[str, Any]
    ) -> None:
        """
        Add OpenAPI ``components.securitySchemes`` definitions into ``ret``.

        Args:
            security_schemes (dict[str, Any]): OpenAPI security schemes mapping.
            ret (dict[str, Any]): Output accumulator dictionary.
        """
        category = "Security"
        for scheme_name in sorted(security_schemes):
            scheme = security_schemes[scheme_name]
            if not isinstance(scheme, dict):
                continue
            description = self._cleanText(str(scheme.get("description") or ""))
            endpoint_name = self._uniqueEndpointName(
                scheme_name, category, ret["endpoints"]
            )
            toc_entry: dict[str, str] = {"endpoint": endpoint_name}
            if description:
                toc_entry["description"] = description
            ret["toc"].setdefault(category, []).append(toc_entry)

            entry: dict[str, Any] = {
                "slug": f"#security-{self._slugify(scheme_name)}",
                "category": category,
                "kind": "security",
            }
            if isinstance(scheme.get("type"), str):
                entry["scheme_type"] = scheme["type"]
            if isinstance(scheme.get("name"), str):
                entry["header_name"] = scheme["name"]
            if isinstance(scheme.get("in"), str):
                entry["location"] = scheme["in"]
            if description:
                entry["description"] = description
            auth_info = self._extractAuthRequirements(
                f"{scheme_name} {scheme.get('name') or ''} {description}"
            )
            if auth_info:
                entry["auth_requirements"] = auth_info
            ret["endpoints"][endpoint_name] = entry

    def _parseOpenApiSchemas(
        self, schemas: dict[str, Any], ret: dict[str, Any]
    ) -> None:
        """
        Add OpenAPI ``components.schemas`` entries into ``ret``.

        Args:
            schemas (dict[str, Any]): OpenAPI schemas mapping.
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

            entry: dict[str, Any] = {
                "slug": f"#schema-{self._slugify(schema_name)}",
                "category": category,
                "kind": "schema",
            }
            if isinstance(schema_obj.get("type"), str):
                entry["schema_type"] = schema_obj["type"]
            if description:
                entry["description"] = description
            raw_props = schema_obj.get("properties")
            if isinstance(raw_props, dict):
                entry["properties"] = sorted(str(k) for k in raw_props)
            ret["endpoints"][endpoint_name] = entry

    def _parseHtml(self, html: str) -> dict[str, Any]:
        """
        Parse Blackbaud SKY API portal HTML pages using ``html5lib`` and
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
            soup.find("main")
            or soup.find("article")
            or soup.find(class_="sky-docs")
            or soup.find(class_="content")
            or soup.find("body")
            or soup
        )
        headings = root.find_all(["h1", "h2", "h3", "h4", "h5", "h6"])
        ret: dict[str, Any] = {"toc": {}, "endpoints": {}}
        if not headings:
            return ret

        default_category = "JustGiving"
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
            combined_text = f"{title} {raw_text}"
            tables = self._extractTables(siblings)
            description = self._extractDescription(siblings)
            route_match = self._HTTP_ROUTE_RE.search(combined_text)
            jg_path_match = self._JG_PATH_RE.search(combined_text)
            auth_info = self._extractAuthRequirements(combined_text)
            quota_tiers = self._extractQuotaTiers(tables)
            quota_notes = self._extractQuotaLines(raw_text)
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
                path_val = route_match.group(2)
                entry["method"] = route_match.group(1).upper()
                entry["path"] = path_val
                entry["kind"] = "rest"
                surface = self._detectApiSurface(path_val)
                if surface:
                    entry["api_surface"] = surface
            elif jg_path_match:
                path_val = jg_path_match.group(1)
                entry["path"] = path_val
                entry["kind"] = "rest"
                surface = self._detectApiSurface(path_val)
                if surface:
                    entry["api_surface"] = surface
            elif auth_info:
                entry["kind"] = "auth"
            elif quota_tiers or quota_notes:
                entry["kind"] = "quota"
            else:
                entry["kind"] = "doc"
            if auth_info:
                entry["auth_requirements"] = auth_info
            if quota_tiers:
                entry["quota_tiers"] = quota_tiers
            if quota_notes:
                entry["quota_notes"] = quota_notes
            if tables:
                entry["tables"] = tables
            ret["endpoints"][endpoint_name] = entry

        return ret

    def _detectApiSurface(self, path_str: str) -> str | None:
        """
        Classify a JustGiving path as ``consumer`` or ``data``.

        Args:
            path_str (str): Route path string.

        Returns:
            str | None: ``"consumer"``, ``"data"``, or ``None``.
        """
        lowered = path_str.lower()
        if "/jg/consumer/" in lowered or lowered.endswith("/jg/consumer"):
            return "consumer"
        if "/jg/data/" in lowered or lowered.endswith("/jg/data"):
            return "data"
        return None

    def _extractAuthRequirements(self, text: str) -> dict[str, Any]:
        """
        Detect ``Bb-Api-Subscription-Key`` and OAuth2 PKCE requirements in text.

        Args:
            text (str): Source text to scan.

        Returns:
            dict[str, Any]: Extracted authentication flags and header names.
        """
        info: dict[str, Any] = {}
        if self._SUB_KEY_RE.search(text):
            info["requires_subscription_key"] = True
            info["subscription_key_header"] = "Bb-Api-Subscription-Key"
        if self._PKCE_RE.search(text):
            info["oauth2_pkce"] = True
        elif re.search(r"\boauth\s*2(?:\.0)?\b", text, re.IGNORECASE):
            info["oauth2"] = True
        return info

    def _extractQuotaTiers(self, tables: list[dict[str, Any]]) -> list[dict[str, str]]:
        """
        Extract quota tier rows from HTML tables whose headers reference tiers,
        quotas, plans, or rate limits.

        Args:
            tables (list[dict[str, Any]]): Parsed section tables.

        Returns:
            list[dict[str, str]]: Normalized quota tier records.
        """
        tiers: list[dict[str, str]] = []
        for table in tables:
            headers = [h.lower() for h in table["headers"]]
            if not headers:
                continue
            if not any(
                token in " ".join(headers)
                for token in ("tier", "quota", "plan", "rate", "calls", "limit")
            ):
                continue
            for row in table["rows"]:
                if not row:
                    continue
                record: dict[str, str] = {}
                for idx, header in enumerate(headers):
                    if idx < len(row) and row[idx]:
                        key = self._slugify(header).replace("-", "_")
                        record[key] = row[idx]
                if record:
                    tiers.append(record)
        return tiers

    def _extractQuotaLines(self, text: str) -> list[str]:
        """
        Extract sentences referencing quota tiers or rate limits.

        Args:
            text (str): Prose text to scan.

        Returns:
            list[str]: Unique matching sentences.
        """
        notes: list[str] = []
        seen: set[str] = set()
        for chunk in re.split(r"(?<=[.!?])\s+|\n+", text):
            cleaned = self._cleanText(chunk)
            if cleaned and self._QUOTA_RE.search(cleaned) and cleaned not in seen:
                seen.add(cleaned)
                notes.append(cleaned)
        return notes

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
    parser = JustGivingParser()
    parser.main()
