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
Parser for the YouTube Streaming Live Chat guide and embedded ``stream_list.proto`` specification.
"""

import re
import sys
from pathlib import Path
from typing import Any

_YOUTUBE_DIR = str(Path(__file__).resolve().parent)
if _YOUTUBE_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_DIR)

from YouTubeMarkdownBaseParser import YouTubeMarkdownBaseParser


class YouTubeStreamingChatParser(YouTubeMarkdownBaseParser):
    """
    Parse the YouTube Streaming Live Chat Markdown guide, including guide
    sections, reconnect notes, and embedded protobuf definitions.
    """

    _BLOCK_COMMENT_RE = re.compile(r"/\*.*?\*/", re.DOTALL)
    _LINE_COMMENT_RE = re.compile(r"//[^\n]*")
    _PACKAGE_RE = re.compile(r"\bpackage\s+([a-zA-Z0-9_.]+)\s*;")
    _SYNTAX_RE = re.compile(r'\bsyntax\s*=\s*"([^"]+)"\s*;')
    _SERVICE_OPEN_RE = re.compile(r"^service\s+([A-Za-z_][A-Za-z0-9_]*)\s*\{")
    _MESSAGE_OPEN_RE = re.compile(r"^message\s+([A-Za-z_][A-Za-z0-9_]*)\s*\{")
    _ENUM_OPEN_RE = re.compile(r"^enum\s+([A-Za-z_][A-Za-z0-9_]*)\s*\{")
    _RPC_RE = re.compile(
        r"rpc\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(\s*([A-Za-z0-9_.]+)\s*\)\s*"
        r"returns\s*\(\s*(stream\s+)?([A-Za-z0-9_.]+)\s*\)"
    )
    _FIELD_RE = re.compile(
        r"^(?:(optional|required|repeated)\s+)?([A-Za-z0-9_.<>]+(?:\s*,\s*[A-Za-z0-9_.<>]+)?)\s+"
        r"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(\d+)(?:\s*\[[^\]]*\])?\s*;"
    )
    _ENUM_VALUE_RE = re.compile(
        r"^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(-?\d+)(?:\s*\[[^\]]*\])?\s*;"
    )
    _RECONNECT_HINT_RE = re.compile(
        r"(reconnect|streamlist|nextpagetoken|pagetoken|high-load|timeout|disconnect)",
        re.IGNORECASE,
    )

    def parse(self, data: str) -> dict[str, Any]:
        """
        Parse the Streaming Live Chat Markdown document into ``toc`` and
        ``endpoints``.

        Args:
            data (str): The Markdown content of ``streaming-live-chat.md``.

        Returns:
            dict[str, Any]: Dictionary following the ``BaseParser`` contract.
        """
        ret: dict[str, Any] = {
            "toc": {},
            "endpoints": {},
        }

        sections = self.splitSectionsMulti(data, levels=(2, 3), stop_at_higher=False)
        proto_slug = "#stream_listproto"
        reconnect_notes: list[str] = []

        for section in sections:
            title = section["title"]
            slug = section["slug"]
            body_text = self.stripMarkdown(self.stripCodeBlocks(section["body"]))

            if "proto" in title.lower():
                proto_slug = slug

            if (
                "connection" in title.lower()
                or "high-load" in title.lower()
                or self._RECONNECT_HINT_RE.search(body_text)
            ) and body_text:
                reconnect_notes.append(body_text)

            ret["toc"].setdefault("Guide", []).append({"endpoint": title})
            ret["endpoints"][title] = {
                "slug": slug,
                "level": section["level"],
                "body": body_text,
            }

        for lang, code in self.extractCodeBlocks(data):
            if (
                lang not in ("protobuf", "proto")
                and "service " not in code
                and "message " not in code
            ):
                continue

            proto_data = self._parseProtobuf(code)
            package_name = proto_data["package"]

            for svc in proto_data["services"]:
                service_name = svc["name"]
                for rpc in svc["rpcs"]:
                    endpoint_name = f"{service_name}.{rpc['name']}"
                    ret["toc"].setdefault("Protobuf Services", []).append(
                        {"endpoint": endpoint_name}
                    )
                    ret["endpoints"][endpoint_name] = {
                        "slug": proto_slug,
                        "package": package_name,
                        "syntax": proto_data["syntax"],
                        "service": service_name,
                        "rpc": rpc["name"],
                        "request": rpc["request"],
                        "response": rpc["response"],
                        "server_streaming": rpc["server_streaming"],
                        "reconnect_notes": reconnect_notes,
                    }

            for msg in proto_data["messages"]:
                msg_name = msg["name"]
                ret["toc"].setdefault("Protobuf Messages", []).append(
                    {"endpoint": msg_name}
                )
                ret["endpoints"][msg_name] = {
                    "slug": proto_slug,
                    "package": package_name,
                    "fields": msg["fields"],
                    "enums": msg["enums"],
                    "nested_messages": msg["nested_messages"],
                }

            for enum_def in proto_data["enums"]:
                enum_name = enum_def["name"]
                ret["toc"].setdefault("Protobuf Enums", []).append(
                    {"endpoint": enum_name}
                )
                ret["endpoints"][enum_name] = {
                    "slug": proto_slug,
                    "package": package_name,
                    "values": enum_def["values"],
                }

        return ret

    @classmethod
    def _stripProtoComments(cls, proto_text: str) -> str:
        """
        Remove ``//`` line comments and ``/* ... */`` block comments from proto text.

        Args:
            proto_text (str): Raw protobuf source text.

        Returns:
            str: Comment-free protobuf text.
        """
        cleaned = cls._BLOCK_COMMENT_RE.sub("", proto_text)
        return cls._LINE_COMMENT_RE.sub("", cleaned)

    @classmethod
    def _parseProtobuf(cls, proto_text: str) -> dict[str, Any]:
        """
        Parse package, syntax, services, messages, and enums from a protobuf block.

        Args:
            proto_text (str): Raw protobuf code block contents.

        Returns:
            dict[str, Any]: Structured protobuf representation.
        """
        cleaned = cls._stripProtoComments(proto_text)
        syntax_match = cls._SYNTAX_RE.search(cleaned)
        package_match = cls._PACKAGE_RE.search(cleaned)

        services: list[dict[str, Any]] = []
        messages: list[dict[str, Any]] = []
        enums: list[dict[str, Any]] = []

        lines = cleaned.splitlines()
        idx = 0
        while idx < len(lines):
            stripped = lines[idx].strip()
            if not stripped:
                idx += 1
                continue

            svc_match = cls._SERVICE_OPEN_RE.match(stripped)
            if svc_match:
                block_text, idx = cls._collectBracedBlock(lines, idx)
                services.append(cls._parseServiceBlock(svc_match.group(1), block_text))
                continue

            msg_match = cls._MESSAGE_OPEN_RE.match(stripped)
            if msg_match:
                block_text, idx = cls._collectBracedBlock(lines, idx)
                messages.append(cls._parseMessageBlock(msg_match.group(1), block_text))
                continue

            enum_match = cls._ENUM_OPEN_RE.match(stripped)
            if enum_match:
                block_text, idx = cls._collectBracedBlock(lines, idx)
                enums.append(
                    {
                        "name": enum_match.group(1),
                        "values": cls._parseEnumBlock(block_text),
                    }
                )
                continue

            idx += 1

        return {
            "syntax": syntax_match.group(1) if syntax_match else None,
            "package": package_match.group(1) if package_match else None,
            "services": services,
            "messages": messages,
            "enums": enums,
        }

    @staticmethod
    def _collectBracedBlock(lines: list[str], start_idx: int) -> tuple[str, int]:
        """
        Collect lines belonging to a brace-delimited protobuf declaration.

        Args:
            lines (list[str]): Split protobuf lines.
            start_idx (int): Line index containing the opening ``{``.

        Returns:
            tuple[str, int]: Inner block text (between outer braces) and the next
                line index after the closing ``}``.
        """
        collected: list[str] = []
        depth = 0
        idx = start_idx
        started = False

        while idx < len(lines):
            line = lines[idx]
            for ch in line:
                if ch == "{":
                    depth += 1
                    started = True
                elif ch == "}":
                    depth -= 1
            collected.append(line)
            idx += 1
            if started and depth <= 0:
                break

        joined = "\n".join(collected)
        open_pos = joined.find("{")
        close_pos = joined.rfind("}")
        if open_pos == -1 or close_pos == -1 or close_pos <= open_pos:
            return ("", idx)
        return (joined[open_pos + 1 : close_pos], idx)

    @classmethod
    def _parseServiceBlock(cls, service_name: str, block_text: str) -> dict[str, Any]:
        """
        Parse ``rpc`` declarations inside a protobuf ``service`` block.

        Args:
            service_name (str): The protobuf service identifier.
            block_text (str): Text inside the service braces.

        Returns:
            dict[str, Any]: Dictionary with ``name`` and ``rpcs`` list.
        """
        rpcs: list[dict[str, Any]] = []
        for match in cls._RPC_RE.finditer(block_text):
            rpcs.append(
                {
                    "name": match.group(1),
                    "request": match.group(2),
                    "server_streaming": bool(match.group(3)),
                    "response": match.group(4),
                }
            )
        return {"name": service_name, "rpcs": rpcs}

    @classmethod
    def _parseMessageBlock(cls, message_name: str, block_text: str) -> dict[str, Any]:
        """
        Recursively parse fields, nested enums, and nested messages inside a
        protobuf ``message`` block.

        Args:
            message_name (str): The protobuf message identifier.
            block_text (str): Text inside the message braces.

        Returns:
            dict[str, Any]: Parsed message definition dictionary.
        """
        fields: list[dict[str, Any]] = []
        enums: dict[str, list[dict[str, Any]]] = {}
        nested_messages: dict[str, dict[str, Any]] = {}

        lines = block_text.splitlines()
        idx = 0
        while idx < len(lines):
            stripped = lines[idx].strip()
            if not stripped:
                idx += 1
                continue

            nested_msg_match = cls._MESSAGE_OPEN_RE.match(stripped)
            if nested_msg_match:
                nested_name = nested_msg_match.group(1)
                sub_text, idx = cls._collectBracedBlock(lines, idx)
                nested_messages[nested_name] = cls._parseMessageBlock(
                    nested_name, sub_text
                )
                continue

            nested_enum_match = cls._ENUM_OPEN_RE.match(stripped)
            if nested_enum_match:
                enum_name = nested_enum_match.group(1)
                sub_text, idx = cls._collectBracedBlock(lines, idx)
                enums[enum_name] = cls._parseEnumBlock(sub_text)
                continue

            field_match = cls._FIELD_RE.match(stripped)
            if field_match:
                fields.append(
                    {
                        "label": field_match.group(1),
                        "type": field_match.group(2).strip(),
                        "name": field_match.group(3),
                        "number": int(field_match.group(4)),
                    }
                )

            idx += 1

        return {
            "name": message_name,
            "fields": fields,
            "enums": enums,
            "nested_messages": nested_messages,
        }

    @classmethod
    def _parseEnumBlock(cls, block_text: str) -> list[dict[str, Any]]:
        """
        Parse enum value entries inside a protobuf ``enum`` block.

        Args:
            block_text (str): Text inside the enum braces.

        Returns:
            list[dict[str, Any]]: List of ``{"name": str, "number": int}`` entries.
        """
        values: list[dict[str, Any]] = []
        for line in block_text.splitlines():
            stripped = line.strip()
            match = cls._ENUM_VALUE_RE.match(stripped)
            if match:
                values.append(
                    {
                        "name": match.group(1),
                        "number": int(match.group(2)),
                    }
                )
        return values


if __name__ == "__main__":
    parser = YouTubeStreamingChatParser()
    parser.main()
