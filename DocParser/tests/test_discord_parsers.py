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
Offline unit tests for the unified Discord Mintlify Markdown documentation parser.
"""

import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

_DISCORD_PARSERS_DIR = str(
    Path(__file__).resolve().parent.parent / "parsers" / "discord"
)
if _DISCORD_PARSERS_DIR not in sys.path:
    sys.path.insert(0, _DISCORD_PARSERS_DIR)

from DiscordParser import DiscordParser

SAMPLE_REST_CHANNEL_MD = """\
---
agent:
  title: Channel Resource
  description: Manage channels and messages.
---

> ## Documentation Index
> Fetch the complete documentation index at: https://docs.discord.com/llms.txt
> Use this file to discover all available pages before exploring further.

# Channel

## Channel Object

Represents a guild or DM channel within Discord.

###### Channel Structure

| Field | Type | Description |
| - | - | - |
| id | snowflake | the id of this channel |
| guild\\_id? | snowflake | the id of the guild (may be missing for some channel objects received over gateway guild dispatches) |
| name? | ?string | the name of the channel (1-100 characters) |

## Get Channel Messages

GET
/channels/[{channel.id}](https://docs.discord.com/developers/resources/channel.md#channel-object)/messages

Retrieves the messages in a channel. Returns an array of [message](https://docs.discord.com/developers/resources/message.md#message-object) objects on success.

###### Query String Params

| Field | Type | Description |
| - | - | - |
| around | snowflake | Get messages around this message ID[1] |
| limit | integer | Max number of messages to return (1-100) |

```json
## Not A Heading Inside Code
GET /not/a/real/route
[
  {
    "id": "123456789"
  }
]
```

## Add Guild Member Role

PUT /guilds/[{guild.id}](https://docs.discord.com/developers/resources/guild.md#guild-object)/members/[{user.id}](https://docs.discord.com/developers/resources/user.md#user-object)/roles/[{role.id}](https://docs.discord.com/developers/topics/permissions.md#role-object)

Adds a role to a guild member. Requires the `MANAGE\\_ROLES` permission.
"""

SAMPLE_GATEWAY_EVENTS_MD = """\
---
agent:
  title: Gateway Events
---

> ## Documentation Index
> Fetch the complete documentation index at: https://docs.discord.com/llms.txt
> Use this file to discover all available pages before exploring further.

# Gateway Events

## Send Events

Send events are payloads sent by your application to Discord.

### Connection

#### Identify

Used to trigger the initial handshake with the gateway.

###### Identify Structure

| Field | Type | Description |
| - | - | - |
| token | string | Authentication token |
| properties | [identify connection properties](#identify-connection-properties) | Connection properties |
| intents | integer | The [Gateway Intents](https://docs.discord.com/developers/events/gateway.md#gateway-intents) you wish to receive |

###### Identify Connection Properties

| Field | Type | Description |
| - | - | - |
| os | string | Your operating system |
| browser | string | Your library name |

#### Resume

Used to replay missed events when a disconnected session resumes.

```python
# #### Fake Event Inside Python Fence
# | Field | Type | Description |
```

## Receive Events

### Guilds

#### Guild Create

This event can be sent in three different scenarios.

###### Guild Create Extra Fields

| Field | Type | Description |
| - | - | - |
| joined\\_at? | ISO8601 timestamp | When this guild was joined at |
| large | boolean | `true` if this is considered a large guild |
"""

SAMPLE_MIXED_GATEWAY_MD = """\
> ## Documentation Index
> Fetch the complete documentation index at: https://docs.discord.com/llms.txt
> Use this file to discover all available pages before exploring further.

# Gateway

## Gateway Intents

Enabling intents restricts which events your bot receives.

| Intent | Value | Description |
| - | - | - |
| GUILDS | `1 << 0` | Guild create, update, and delete events |
| GUILD\\_MESSAGES | `1 << 9` | Guild message events |

## Gateway Endpoints

### Get Gateway

GET
/gateway

Returns an object with a single valid WSS URL, which the client can use for Connecting.

### Get Gateway Bot

GET
/gateway/bot

Returns an object based on the information in [Get Gateway](#get-gateway), plus the recommended number of shards.
"""

SAMPLE_GENERIC_REFERENCE_MD = """\
---
agent:
  title: Generic Reference
---

> ## Documentation Index
> Fetch the complete documentation index at: https://docs.discord.com/llms.txt
> Use this file to discover all available pages before exploring further.

# Developer Reference

## Rate Limits

Rate limits are enforced per route and globally.

| Header | Description |
| - | - |
| X-RateLimit-Limit | The number of requests that can be made |
| X-RateLimit-Remaining | The number of remaining requests |

## Opcodes and Status Codes

### Gateway Opcodes

| Code | Name | Description |
| - | - | - |
| 0 | Dispatch | An event was dispatched |
| 1 | Heartbeat | Fired periodically by the client |

### JSON Error Codes

| Code | Meaning |
| - | - |
| 50001 | Missing Access |
| 50013 | You lack permissions to perform that action |

## Permissions

| Permission | Value | Description |
| - | - | - |
| ADMINISTRATOR | `0x0000000000000008` | Allows all permissions and bypasses channel permission overwrites |
| MANAGE\\_GUILD | `0x0000000000000020` | Allows management and editing of the guild[1] |

## OAuth2

### OAuth2 URLs

| Description | URL |
| - | - |
| Base authorization URL | `https://discord.com/oauth2/authorize` |
| Token URL | `https://discord.com/api/oauth2/token` |

## Components Reference

### Action Row

An Action Row is a top-level container component.

| Field | Type | Description |
| - | - | - |
| type | integer | `1` for an action row |
| components | array of [message components](#component-types) | Up to 5 non-interactive child components |

~~~markdown
## Fake Heading In Tilde Fence
| Fake | Header |
| - | - |
| a | b |
~~~
"""


class DiscordParserTests(unittest.TestCase):
    """
    Offline unit tests for DiscordParser URL normalization, Markdown parsing,
    route/event/table extraction, code-fence isolation, and diffing.
    """

    def setUp(self) -> None:
        """
        Create a fresh DiscordParser instance for each test.
        """
        self.parser = DiscordParser()

    def test_to_markdown_url_normalization(self) -> None:
        """
        Verify canonical and legacy Discord doc URLs normalize to canonical .md URLs.
        """
        cases = [
            (
                "https://docs.discord.com/developers/resources/channel",
                "https://docs.discord.com/developers/resources/channel.md",
            ),
            (
                "https://docs.discord.com/developers/resources/channel/",
                "https://docs.discord.com/developers/resources/channel.md",
            ),
            (
                "https://docs.discord.com/developers/resources/channel#get-channel-messages",
                "https://docs.discord.com/developers/resources/channel.md",
            ),
            (
                "https://docs.discord.com/developers/resources/channel.md#channel-object",
                "https://docs.discord.com/developers/resources/channel.md",
            ),
            (
                "https://discord.com/developers/docs/resources/channel",
                "https://docs.discord.com/developers/resources/channel.md",
            ),
            (
                "https://discord.com/developers/docs/events/gateway-events/#identify",
                "https://docs.discord.com/developers/events/gateway-events.md",
            ),
            (
                "https://discord.com/developers/docs/topics/oauth2.md#oauth2-urls",
                "https://docs.discord.com/developers/topics/oauth2.md",
            ),
        ]
        for raw_url, expected in cases:
            with self.subTest(raw_url=raw_url):
                self.assertEqual(DiscordParser.toMarkdownUrl(raw_url), expected)

    def test_parse_from_url_normalizes_before_fetch(self) -> None:
        """
        Verify parseFromUrl normalizes legacy and fragment URLs before calling fetchUrl
        and requests.get.
        """
        with patch.object(
            self.parser,
            "fetchUrl",
            return_value=SAMPLE_REST_CHANNEL_MD,
        ) as mock_fetch:
            result = self.parser.parseFromUrl(
                "https://discord.com/developers/docs/resources/channel#get-channel-messages"
            )

        mock_fetch.assert_called_once_with(
            "https://docs.discord.com/developers/resources/channel.md"
        )
        self.assertIn("Get Channel Messages", result["endpoints"])

        mock_response = MagicMock()
        mock_response.status_code = 200
        mock_response.text = SAMPLE_MIXED_GATEWAY_MD
        with patch("BaseParser.requests.get", return_value=mock_response) as mock_get:
            gateway_result = self.parser.parseFromUrl(
                "https://docs.discord.com/developers/events/gateway#get-gateway"
            )

        mock_get.assert_called_once_with(
            "https://docs.discord.com/developers/events/gateway.md",
            headers={"User-Agent": "streamactions.doc.parser/1"},
        )
        self.assertIn("Get Gateway", gateway_result["endpoints"])

    def test_rest_endpoints_frontmatter_and_link_unwrapping(self) -> None:
        """
        Verify frontmatter and Documentation Index callout are stripped, route blocks
        unwrap Markdown links in path parameters, and code-block headings are ignored.
        """
        result = self.parser.parse(SAMPLE_REST_CHANNEL_MD)

        self.assertNotIn("Documentation Index", result["endpoints"])
        self.assertNotIn("Documentation Index", result["toc"])
        self.assertNotIn("Not A Heading Inside Code", result["endpoints"])

        channel_obj = result["endpoints"]["Channel Object"]
        self.assertEqual(channel_obj["slug"], "#channel-object")
        self.assertEqual(
            channel_obj["tables"][0]["headers"],
            ["Field", "Type", "Description"],
        )
        self.assertEqual(channel_obj["tables"][0]["rows"][1][0], "guild_id?")

        get_msgs = result["endpoints"]["Get Channel Messages"]
        self.assertEqual(get_msgs["slug"], "#get-channel-messages")
        self.assertEqual(get_msgs["method"], "GET")
        self.assertEqual(get_msgs["path"], "/channels/{channel.id}/messages")
        self.assertEqual(get_msgs["route"], "GET /channels/{channel.id}/messages")
        self.assertEqual(
            get_msgs["description"],
            "Retrieves the messages in a channel. Returns an array of message objects on success.",
        )
        self.assertEqual(len(get_msgs["tables"]), 1)
        self.assertEqual(get_msgs["tables"][0]["rows"][0][0], "around")
        self.assertEqual(
            get_msgs["tables"][0]["rows"][0][2],
            "Get messages around this message ID[1]",
        )

        add_role = result["endpoints"]["Add Guild Member Role"]
        self.assertEqual(add_role["method"], "PUT")
        self.assertEqual(
            add_role["path"],
            "/guilds/{guild.id}/members/{user.id}/roles/{role.id}",
        )
        self.assertEqual(
            add_role["route"],
            "PUT /guilds/{guild.id}/members/{user.id}/roles/{role.id}",
        )
        self.assertIn("MANAGE_ROLES", add_role["description"])

    def test_gateway_events_hierarchy_tables_and_fields(self) -> None:
        """
        Verify Gateway Send Events and Receive Events parse #### events under ###
        categories with slug, tables, and extracted fields while ignoring code fences.
        """
        result = self.parser.parse(SAMPLE_GATEWAY_EVENTS_MD)

        self.assertNotIn("Documentation Index", result["endpoints"])
        self.assertNotIn("Fake Event Inside Python Fence", result["endpoints"])

        self.assertEqual(
            [item["endpoint"] for item in result["toc"]["Send Events - Connection"]],
            ["Identify", "Resume"],
        )
        self.assertEqual(
            [item["endpoint"] for item in result["toc"]["Receive Events - Guilds"]],
            ["Guild Create"],
        )

        identify = result["endpoints"]["Identify"]
        self.assertEqual(identify["slug"], "#identify")
        self.assertEqual(identify["direction"], "Send Events")
        self.assertEqual(identify["category"], "Connection")
        self.assertEqual(len(identify["tables"]), 2)
        self.assertEqual(
            [f["name"] for f in identify["fields"]],
            ["token", "properties", "intents"],
        )
        self.assertEqual(
            identify["fields"][1]["type"],
            "identify connection properties",
        )

        guild_create = result["endpoints"]["Guild Create"]
        self.assertEqual(guild_create["slug"], "#guild-create")
        self.assertEqual(guild_create["direction"], "Receive Events")
        self.assertEqual(guild_create["fields"][0]["name"], "joined_at?")

    def test_mixed_gateway_page_with_tables_and_subsection_routes(self) -> None:
        """
        Verify a mixed documentation page extracts both generic GFM tables and ###
        HTTP route endpoints under their parent ## category.
        """
        result = self.parser.parse(SAMPLE_MIXED_GATEWAY_MD)

        self.assertIn("Gateway Intents", result["endpoints"])
        intents = result["endpoints"]["Gateway Intents"]
        self.assertEqual(intents["slug"], "#gateway-intents")
        self.assertEqual(intents["tables"][0]["rows"][1][0], "GUILD_MESSAGES")

        self.assertEqual(
            [item["endpoint"] for item in result["toc"]["Gateway Endpoints"]],
            ["Get Gateway", "Get Gateway Bot"],
        )
        self.assertNotIn("Gateway Endpoints", result["endpoints"])
        self.assertEqual(
            result["endpoints"]["Get Gateway"]["route"],
            "GET /gateway",
        )
        self.assertEqual(
            result["endpoints"]["Get Gateway Bot"]["route"],
            "GET /gateway/bot",
        )

    def test_generic_documentation_sections_and_tilde_fence_ignored(self) -> None:
        """
        Verify rate limits, opcodes, permissions, OAuth2, and components reference
        sections extract headings, GFM tables, and Mintlify slugs, ignoring tilde fences.
        """
        result = self.parser.parse(SAMPLE_GENERIC_REFERENCE_MD)

        self.assertNotIn("Fake Heading In Tilde Fence", result["endpoints"])

        self.assertEqual(result["endpoints"]["Rate Limits"]["slug"], "#rate-limits")
        self.assertEqual(
            result["endpoints"]["Rate Limits"]["tables"][0]["headers"],
            ["Header", "Description"],
        )
        self.assertEqual(
            result["endpoints"]["Gateway Opcodes"]["slug"],
            "#gateway-opcodes",
        )
        self.assertEqual(
            result["endpoints"]["JSON Error Codes"]["tables"][0]["rows"][0],
            ["50001", "Missing Access"],
        )
        self.assertEqual(
            result["endpoints"]["Permissions"]["tables"][0]["rows"][1][0],
            "MANAGE_GUILD",
        )
        self.assertEqual(
            result["endpoints"]["OAuth2 URLs"]["tables"][0]["rows"][1][1],
            "https://discord.com/api/oauth2/token",
        )
        self.assertEqual(
            result["endpoints"]["Action Row"]["slug"],
            "#action-row",
        )
        self.assertEqual(
            result["endpoints"]["Action Row"]["tables"][0]["rows"][1][1],
            "array of message components",
        )

    def test_repeated_subsection_names_disambiguated(self) -> None:
        """
        Verify repeated ### titles across different ## sections are disambiguated
        without colliding in endpoints.
        """
        md = """\
## Interaction Callback

### Example

First example payload.

## Webhook Message

### Example

Second example payload.
"""
        result = self.parser.parse(md)

        self.assertIn("Example", result["endpoints"])
        self.assertIn("Webhook Message - Example", result["endpoints"])
        self.assertEqual(
            result["toc"]["Webhook Message"][0]["endpoint"],
            "Webhook Message - Example",
        )

    def test_diff_detects_added_removed_and_modified_entries(self) -> None:
        """
        Verify BaseParser.diff cleanly detects modified descriptions, tables, and
        added or removed endpoints across parsed outputs.
        """
        lhs = self.parser.parse(SAMPLE_REST_CHANNEL_MD)
        modified_md = (
            SAMPLE_REST_CHANNEL_MD.replace(
                "Max number of messages to return (1-100)",
                "Max number of messages to return (1-200)",
            )
            + """
## Delete Channel

DELETE
/channels/[{channel.id}](https://docs.discord.com/developers/resources/channel.md#channel-object)

Deletes a channel, or closes a private message.
"""
        )
        rhs = self.parser.parse(modified_md)
        diff = self.parser.diff(lhs, rhs)

        self.assertEqual(
            diff["toc"]["Delete Channel"],
            {"_operation": "add"},
        )
        self.assertEqual(
            diff["endpoints"]["Delete Channel"],
            {"_operation": "add"},
        )
        self.assertIn("Get Channel Messages", diff["endpoints"])
        self.assertIn("tables", diff["endpoints"]["Get Channel Messages"])

    def test_parse_from_file_and_cli_main(self) -> None:
        """
        Verify parseFromFile and CLI main() write valid UTF-8 JSON output locally.
        """
        with tempfile.TemporaryDirectory() as tmpdir:
            md_path = Path(tmpdir) / "channel.md"
            out_path = Path(tmpdir) / "channel.json"
            md_path.write_text(SAMPLE_REST_CHANNEL_MD, encoding="utf-8")

            parsed_from_file = self.parser.parseFromFile(str(md_path))
            self.assertIn("Get Channel Messages", parsed_from_file["endpoints"])

            with patch.object(
                sys,
                "argv",
                [
                    "DiscordParser.py",
                    "--file",
                    str(md_path),
                    "--out",
                    str(out_path),
                    "--pretty",
                ],
            ):
                self.parser.main()

            loaded = json.loads(out_path.read_text(encoding="utf-8"))
            self.assertEqual(loaded, parsed_from_file)


if __name__ == "__main__":
    unittest.main()
