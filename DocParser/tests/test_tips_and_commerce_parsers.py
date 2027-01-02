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
Offline unit tests for the seven Tips, Memberships, Commerce, and Wishlist
``DocParser`` implementations.
"""

import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

_PARSERS_ROOT = Path(__file__).resolve().parent.parent / "parsers"
for _subdir in (
    "streamlabs",
    "streamelements",
    "tipeeestream",
    "patreon",
    "buymeacoffee",
    "fourthwall",
    "throne",
):
    _path = str(_PARSERS_ROOT / _subdir)
    if _path not in sys.path:
        sys.path.insert(0, _path)

from BuyMeACoffeeParser import BuyMeACoffeeParser
from FourthwallParser import FourthwallParser
from PatreonParser import PatreonParser
from StreamElementsParser import StreamElementsParser
from StreamlabsParser import StreamlabsParser
from ThroneParser import ThroneParser
from TipeeeStreamParser import TipeeeStreamParser

SAMPLE_STREAMLABS_LLMS = """\
# Streamlabs Developer Docs

## REST API

### Donations
- [Get Donations](https://dev.streamlabs.com/reference/get-donations.md): GET /api/v2.0/donations returns recent tips.
- [Create Donation](https://dev.streamlabs.com/reference/create-donation.md): POST /api/v2.0/donations creates a test tip.

## Socket API

### Events
- [Socket Events](https://dev.streamlabs.com/docs/socket-api.md): Real-time donation and follow notifications.
- [Get Donations](https://dev.streamlabs.com/docs/socket-donations.md): Duplicate title for disambiguation.
"""

SAMPLE_STREAMLABS_MD = """\
---
title: Donations Reference
---

# Donations

## Get Donations

GET /api/v2.0/donations

Returns a paginated list of donations for the authenticated user.

| Field | Type | Description |
| --- | --- | --- |
| limit | integer | Maximum donations to return |
| currency | string | Three-letter ISO currency code |

```json
{
  "type": "donation",
  "message": [
    {"name": "Alex", "amount": 5.0}
  ]
}
```

## Socket Events

Listen for real-time alerts where event = "subscription".

```markdown
## Ignored Heading Inside Fence
```

```json
{
  "type": "follow",
  "for": "twitch_account"
}
```
"""

SAMPLE_STREAMELEMENTS_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <main>
      <div class="sl-markdown-content">
        <div class="sl-heading-wrapper" id="realtime-websocket">
          <h1>Realtime WebSocket<a class="sl-anchor-link" href="#realtime-websocket"><span class="sr-only">Section titled Realtime WebSocket</span></a></h1>
        </div>
        <div class="sl-heading-wrapper" id="protocol-frames">
          <h2>Protocol Frames</h2>
        </div>
        <div class="sl-heading-wrapper" id="welcome-frame">
          <h3>Welcome</h3>
        </div>
        <p>Sent immediately after opening the WebSocket connection.</p>
        <pre><code>{"type": "welcome", "client_id": "abc-123"}</code></pre>
        <div class="sl-heading-wrapper" id="subscribe-frame">
          <h3>Subscribe</h3>
        </div>
        <p>Subscribe to the channel.activities topic for live tip and merch events.</p>
        <pre><code>{"type": "subscribe", "data": {"topic": "channel.activities"}}</code></pre>
        <div class="sl-heading-wrapper" id="message-frame">
          <h3>Message</h3>
        </div>
        <p>Delivered when a new activity occurs.</p>
        <table>
          <thead><tr><th>Field</th><th>Type</th><th>Description</th></tr></thead>
          <tbody><tr><td>topic</td><td>string</td><td>Topic identifier such as channel.activities</td></tr></tbody>
        </table>
        <pre><code>{"type": "message", "topic": "channel.activities", "data": {"type": "tip"}}</code></pre>
      </div>
    </main>
  </body>
</html>
"""

SAMPLE_STREAMELEMENTS_MDX = """\
---
title: Astro API Guide
---
import { Aside, Tabs, TabItem } from '@astrojs/starlight/components';

# Tips API

## List Tips

GET /kappa/v2/tips/{channel}

<Aside type="note">
Requires a valid channel bearer token.
</Aside>

| Field | Type | Description |
| --- | --- | --- |
| limit | number | Page size |

## WebSocket Subscribe

<Tabs>
<TabItem label="JSON Frame">
```json
{
  "type": "subscribe",
  "topic": "channel.activities"
}
```
</TabItem>
</Tabs>

## Notes

### Example

First example.

## WebSocket Subscribe

### Example

Second example.
"""

SAMPLE_TIPEEESTREAM_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <main class="api-docs">
      <h1>TipeeeStream API</h1>
      <h2>REST Endpoints</h2>
      <h3 id="get-events">GET /v1.0/events.json</h3>
      <p>Retrieves recent events for the authenticated broadcaster.</p>
      <table>
        <thead><tr><th>Parameter</th><th>Description</th></tr></thead>
        <tbody><tr><td>limit</td><td>Maximum records to return</td></tr></tbody>
      </table>
      <h3>POST /v1.0/events.json</h3>
      <p>Creates a simulated event entry.</p>
      <h2>Socket.IO Events</h2>
      <h3 id="join-room">join-room</h3>
      <p>Joins the broadcaster room on the Socket.IO server.</p>
      <pre><code>socket.emit('join-room', { room: 'api-key', username: 'streamer' });</code></pre>
      <h3>Real-Time Feed</h3>
      <p>Receives broadcast events after joining the room.</p>
      <pre><code>socket.on('new-event', function(data) { console.log(data); });</code></pre>
    </main>
  </body>
</html>
"""

SAMPLE_PATREON_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <div class="page-wrapper">
      <div class="content">
        <h1>OAuth</h1>
        <h2 id="oauth-token">Exchange Authorization Code</h2>
        <p>Exchange an authorization code for access and refresh tokens.</p>
        <pre><code>POST https://www.patreon.com/api/oauth2/token</code></pre>
        <h1>API v2</h1>
        <h2 id="get-identity">Get Current Identity</h2>
        <p>Fetch the authenticated user resource.</p>
        <pre><code>GET /api/oauth2/v2/identity</code></pre>
        <h1>Resources</h1>
        <h2 id="member-resource">Member</h2>
        <p>Represents a supporter membership in a campaign.</p>
        <table>
          <thead><tr><th>Attribute</th><th>Type</th><th>Description</th></tr></thead>
          <tbody>
            <tr><td>full_name</td><td>string</td><td>Display name of the member</td></tr>
            <tr><td>patron_status</td><td>string</td><td>Current membership status</td></tr>
          </tbody>
        </table>
        <pre><code>{"data": {"type": "member", "id": "1"}}</code></pre>
        <h1>Webhooks</h1>
        <h2 id="webhook-triggers">Webhook Triggers</h2>
        <p>Configure triggers to receive signed HTTP POST notifications.</p>
        <table>
          <thead><tr><th>Trigger</th><th>Description</th></tr></thead>
          <tbody>
            <tr><td>members:create</td><td>Fired when a new member joins</td></tr>
            <tr><td>members:pledge:create</td><td>Fired when a pledge is created</td></tr>
            <tr><td>posts:publish</td><td>Fired when a campaign post is published</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </body>
</html>
"""

SAMPLE_BMC_OPENAPI = json.dumps(
    {
        "openapi": "3.1.0",
        "info": {"title": "Buy Me a Coffee Webhooks", "version": "1.0.0"},
        "paths": {
            "/v1/supporters": {
                "get": {
                    "tags": ["Supporters"],
                    "summary": "List Supporters",
                    "operationId": "listSupporters",
                    "description": "Returns paginated supporters.",
                    "parameters": [
                        {
                            "name": "page",
                            "in": "query",
                            "required": False,
                            "schema": {"type": "integer"},
                        }
                    ],
                    "responses": {"200": {"description": "OK"}},
                }
            },
            "/v1/members": {
                "get": {
                    "summary": "List Members",
                    "responses": {"200": {"description": "OK"}},
                },
                "post": {
                    "summary": "List Members",
                    "responses": {"201": {"description": "Created"}},
                },
            },
        },
        "webhooks": {
            "donationCreated": {
                "post": {
                    "tags": ["Webhooks"],
                    "summary": "Donation Created Webhook",
                    "requestBody": {
                        "content": {
                            "application/json": {
                                "schema": {"$ref": "#/components/schemas/DonationEvent"}
                            }
                        }
                    },
                    "responses": {"200": {"description": "Accepted"}},
                }
            }
        },
        "components": {
            "schemas": {
                "DonationEvent": {
                    "type": "object",
                    "description": "Payload sent when a supporter sends a coffee.",
                    "required": ["type", "data"],
                    "properties": {
                        "type": {
                            "type": "string",
                            "enum": ["donation.created", "donation.refunded"],
                        },
                        "data": {"type": "object"},
                    },
                }
            }
        },
    }
)

SAMPLE_BMC_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <main>
      <h1>Buy Me a Coffee Developer Portal</h1>
      <h2 id="supporters">Supporters Endpoint</h2>
      <p>GET /api/v1/supporters retrieves one-time supporters.</p>
      <h2 id="webhook-events">Webhook Events</h2>
      <p>Subscribe to donation.created and membership.started notifications.</p>
    </main>
  </body>
</html>
"""

SAMPLE_BMC_MD = """\
---
title: Buy Me a Coffee API
---

# Buy Me a Coffee API

See apireference.md for full details.

## Subscriptions

### Active subscriptions

GET /v1/subscriptions

Lists active memberships for the creator.

| Parameter | Type | Description |
| --- | --- | --- |
| status | string | Filter subscriptions by status |

## Supporters

`GET` `/v1/supporters`

Lists one-time supporters.

## Extras

Returns extras from `/v1/extras`.

```markdown
## Ignored Heading Inside Fence
```

## Members

GET /v1/members
POST /v1/members

Manage creator memberships.

## Webhook Notes

Handles `membership.started` notifications referenced in apireference.md.
"""

SAMPLE_FOURTHWALL_LLMS = """\
# Fourthwall Docs

## Open API
- [Get Shop](https://docs.fourthwall.com/open-api/get-shop.md): GET /v1/shops/current retrieves shop details.
- [List Orders](https://docs.fourthwall.com/open-api/list-orders.md): GET /v1/orders retrieves recent orders.

## Webhooks
- [Order Events](https://docs.fourthwall.com/webhooks/order-events.md): Handles ORDER_PLACED and ORDER_UPDATED events.
- [Get Shop](https://docs.fourthwall.com/webhooks/get-shop.md): Duplicate title for disambiguation.
"""

SAMPLE_FOURTHWALL_MD = """\
---
title: Get Shop
openapi: GET /v1/shops/current
description: Fetch store configuration.
---
import { Note } from '@components/Note';

# Storefront

## Webhook Events

<Note>
Verify webhook HMAC signatures before handling payloads.
</Note>

| Event | Description |
| --- | --- |
| ORDER_PLACED | Sent when a checkout succeeds |
| DONATION | Sent when a supporter sends a tip |

```json
{
  "type": "SUBSCRIPTION_CHANGED",
  "data": {"id": "sub_1"}
}
```
"""

SAMPLE_THRONE_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <h1 class="article__title">Throne Webhooks</h1>
    <div class="article__body intercom-force-break">
      <h2 id="signature-verification">Signature Verification</h2>
      <p>Verify incoming requests with Ed25519 using X-Throne-Signature and X-Throne-Timestamp headers.</p>
      <table>
        <thead><tr><th>Header</th><th>Description</th></tr></thead>
        <tbody>
          <tr><td>X-Throne-Signature</td><td>Hex-encoded Ed25519 signature</td></tr>
          <tr><td>X-Throne-Timestamp</td><td>Unix timestamp in seconds</td></tr>
        </tbody>
      </table>
      <h2 id="events">Webhook Events</h2>
      <p>Supported events include gift_purchased, contribution_purchased, and gift_crowdfunded.</p>
      <h2 id="payload">Payload Fields</h2>
      <table>
        <thead><tr><th>Field</th><th>Type</th><th>Description</th></tr></thead>
        <tbody>
          <tr><td>event</td><td>string</td><td>Webhook event name</td></tr>
          <tr><td>gift_id</td><td>string</td><td>Unique gift identifier</td></tr>
        </tbody>
      </table>
      <pre><code>{"event": "gift_purchased", "amount_cents": 2500}</code></pre>
    </div>
  </body>
</html>
"""


class TipsAndCommerceParsersTests(unittest.TestCase):
    """
    Offline unit tests validating schema, extraction rules, diff behavior, CLI
    file I/O, and non-200 HTTP error handling for all seven parsers.
    """

    def _assertValidSchema(self, result: dict) -> None:
        """
        Verify a parsed output dictionary obeys the shared DocParser schema.

        Args:
            result (dict): Output returned by a parser's ``parse`` method.
        """
        self.assertIn("toc", result)
        self.assertIn("endpoints", result)
        self.assertIsInstance(result["toc"], dict)
        self.assertIsInstance(result["endpoints"], dict)
        self.assertTrue(result["toc"])
        self.assertTrue(result["endpoints"])
        json.dumps(result)
        for category, items in result["toc"].items():
            self.assertIsInstance(category, str)
            self.assertIsInstance(items, list)
            for item in items:
                self.assertIn("endpoint", item)
                self.assertIn(item["endpoint"], result["endpoints"])
        for name, entry in result["endpoints"].items():
            self.assertIsInstance(name, str)
            self.assertIn("slug", entry)
            self.assertTrue(
                entry["slug"].startswith("#") or entry["slug"].startswith("/"),
                msg=f"Unexpected slug for {name}: {entry['slug']}",
            )

    def test_streamlabs_llms_and_markdown(self) -> None:
        """
        Verify StreamlabsParser handles ReadMe.io ``llms.txt`` indexes and
        ``.md`` reference pages, including Socket events and disambiguation.
        """
        parser = StreamlabsParser()
        llms = parser.parse(SAMPLE_STREAMLABS_LLMS)
        self._assertValidSchema(llms)
        self.assertEqual(
            llms["endpoints"]["Get Donations"]["slug"],
            "/reference/get-donations.md",
        )
        self.assertEqual(llms["endpoints"]["Get Donations"]["method"], "GET")
        self.assertIn("Socket API - Events - Get Donations", llms["endpoints"])

        md = parser.parse(SAMPLE_STREAMLABS_MD)
        self._assertValidSchema(md)
        self.assertEqual(
            md["endpoints"]["Get Donations"]["path"], "/api/v2.0/donations"
        )
        self.assertIn("donation", md["endpoints"]["Get Donations"]["events"])
        self.assertIn("follow", md["endpoints"]["Socket Events"]["events"])
        self.assertIn("subscription", md["endpoints"]["Socket Events"]["events"])
        self.assertNotIn("Ignored Heading Inside Fence", md["endpoints"])

    def test_streamelements_starlight_html_and_mdx(self) -> None:
        """
        Verify StreamElementsParser parses Astro Starlight HTML and MDX pages,
        including WebSocket frame types and ``channel.activities`` topics.
        """
        parser = StreamElementsParser()
        html_res = parser.parse(SAMPLE_STREAMELEMENTS_HTML)
        self._assertValidSchema(html_res)
        self.assertIn("Welcome", html_res["endpoints"])
        self.assertNotIn("Section titled", " ".join(html_res["endpoints"]))
        self.assertIn("welcome", html_res["endpoints"]["Welcome"]["ws_frames"])
        self.assertIn("subscribe", html_res["endpoints"]["Subscribe"]["ws_frames"])
        self.assertIn(
            "channel.activities",
            html_res["endpoints"]["Subscribe"]["ws_topics"],
        )
        self.assertIn("message", html_res["endpoints"]["Message"]["ws_frames"])
        self.assertEqual(len(html_res["endpoints"]["Message"]["tables"]), 1)

        mdx_res = parser.parse(SAMPLE_STREAMELEMENTS_MDX)
        self._assertValidSchema(mdx_res)
        self.assertEqual(mdx_res["endpoints"]["List Tips"]["method"], "GET")
        self.assertIn(
            "subscribe",
            mdx_res["endpoints"]["WebSocket Subscribe"]["ws_frames"],
        )
        self.assertIn("Example", mdx_res["endpoints"])
        self.assertIn("WebSocket Subscribe - Example", mdx_res["endpoints"])

    def test_tipeeestream_html_rest_and_socketio(self) -> None:
        """
        Verify TipeeeStreamParser extracts REST routes and Socket.IO event blocks
        without duplicating events that already have dedicated headings.
        """
        parser = TipeeeStreamParser()
        result = parser.parse(SAMPLE_TIPEEESTREAM_HTML)
        self._assertValidSchema(result)
        get_ep = result["endpoints"]["GET /v1.0/events.json"]
        self.assertEqual(get_ep["method"], "GET")
        self.assertEqual(get_ep["path"], "/v1.0/events.json")
        self.assertEqual(result["endpoints"]["join-room"]["event"], "join-room")
        self.assertEqual(result["endpoints"]["join-room"]["kind"], "socket")
        self.assertIn("new-event", result["endpoints"])
        self.assertEqual(result["endpoints"]["new-event"]["direction"], "listen")
        self.assertNotIn("Socket.IO Events - join-room", result["endpoints"])

    def test_patreon_slate_html(self) -> None:
        """
        Verify PatreonParser extracts OAuth2, REST v2 endpoints, JSON:API
        resources, and webhook triggers from Slate HTML.
        """
        parser = PatreonParser()
        result = parser.parse(SAMPLE_PATREON_HTML)
        self._assertValidSchema(result)
        self.assertEqual(
            result["endpoints"]["Exchange Authorization Code"]["kind"], "oauth"
        )
        self.assertEqual(
            result["endpoints"]["Get Current Identity"]["path"],
            "/api/oauth2/v2/identity",
        )
        self.assertEqual(result["endpoints"]["Member"]["jsonapi_type"], "member")
        self.assertEqual(result["endpoints"]["Member"]["kind"], "resource")
        for trigger in ("members:create", "members:pledge:create", "posts:publish"):
            self.assertIn(trigger, result["endpoints"])

    def test_buymeacoffee_openapi_and_html(self) -> None:
        """
        Verify BuyMeACoffeeParser supports both OpenAPI JSON documents and HTML
        developer portal pages with endpoint disambiguation.
        """
        parser = BuyMeACoffeeParser()
        openapi = parser.parse(SAMPLE_BMC_OPENAPI)
        self._assertValidSchema(openapi)
        self.assertEqual(
            openapi["endpoints"]["List Supporters"]["slug"], "/v1/supporters"
        )
        self.assertIn("List Members", openapi["endpoints"])
        self.assertIn("Paths - List Members", openapi["endpoints"])
        self.assertEqual(
            openapi["endpoints"]["Donation Created Webhook"]["kind"], "webhook"
        )
        self.assertEqual(
            openapi["endpoints"]["Donation Created Webhook"]["request_schemas"],
            ["#/components/schemas/DonationEvent"],
        )
        self.assertIn("DonationEvent", openapi["endpoints"])
        self.assertEqual(
            openapi["endpoints"]["DonationEvent"]["properties"]["type"]["enum"],
            ["donation.created", "donation.refunded"],
        )

        html_res = parser.parse(SAMPLE_BMC_HTML)
        self._assertValidSchema(html_res)
        self.assertEqual(
            html_res["endpoints"]["Supporters Endpoint"]["path"],
            "/api/v1/supporters",
        )
        self.assertIn(
            "donation.created",
            html_res["endpoints"]["Webhook Events"]["event_types"],
        )

    def test_buymeacoffee_markdown(self) -> None:
        """
        Verify ``BuyMeACoffeeParser`` parses Docsify-style Markdown headings,
        HTTP method/path routes, ``/v1/...`` paths, tables, and webhook events
        while ignoring fenced headings.
        """
        parser = BuyMeACoffeeParser()
        result = parser.parse(SAMPLE_BMC_MD)
        self._assertValidSchema(result)

        self.assertIn("Subscriptions", result["toc"])
        self.assertNotIn("Ignored Heading Inside Fence", result["endpoints"])

        subs_ep = result["endpoints"]["Active subscriptions"]
        self.assertEqual(subs_ep["category"], "Subscriptions")
        self.assertEqual(subs_ep["source_type"], "markdown")
        self.assertEqual(subs_ep["kind"], "rest")
        self.assertEqual(subs_ep["method"], "GET")
        self.assertEqual(subs_ep["path"], "/v1/subscriptions")
        self.assertEqual(subs_ep["tables"][0]["rows"][0][0], "status")

        supporters_ep = result["endpoints"]["Supporters"]
        self.assertEqual(supporters_ep["method"], "GET")
        self.assertEqual(supporters_ep["path"], "/v1/supporters")

        extras_ep = result["endpoints"]["Extras"]
        self.assertEqual(extras_ep["kind"], "rest")
        self.assertEqual(extras_ep["path"], "/v1/extras")

        members_ep = result["endpoints"]["Members"]
        self.assertEqual(
            members_ep["routes"],
            [
                {"method": "GET", "path": "/v1/members"},
                {"method": "POST", "path": "/v1/members"},
            ],
        )

        webhook_ep = result["endpoints"]["Webhook Notes"]
        self.assertEqual(webhook_ep["kind"], "webhook")
        self.assertEqual(webhook_ep["event_types"], ["membership.started"])

    def test_fourthwall_llms_and_markdown(self) -> None:
        """
        Verify FourthwallParser handles Mintlify ``llms.txt`` indexes and
        Markdown/MDX pages with frontmatter OpenAPI routes and webhook events.
        """
        parser = FourthwallParser()
        llms = parser.parse(SAMPLE_FOURTHWALL_LLMS)
        self._assertValidSchema(llms)
        self.assertEqual(llms["endpoints"]["Get Shop"]["kind"], "openapi")
        self.assertIn("Fourthwall Docs - Webhooks - Get Shop", llms["endpoints"])
        self.assertIn("ORDER_PLACED", llms["endpoints"]["Order Events"]["event_types"])

        md = parser.parse(SAMPLE_FOURTHWALL_MD)
        self._assertValidSchema(md)
        self.assertEqual(md["endpoints"]["Get Shop"]["path"], "/v1/shops/current")
        for event_name in ("ORDER_PLACED", "DONATION", "SUBSCRIPTION_CHANGED"):
            self.assertIn(event_name, md["endpoints"])

    def test_throne_intercom_html(self) -> None:
        """
        Verify ThroneParser extracts Ed25519 signature headers, webhook event
        types, and payload fields from Intercom Help Center HTML.
        """
        parser = ThroneParser()
        result = parser.parse(SAMPLE_THRONE_HTML)
        self._assertValidSchema(result)
        sig_ep = result["endpoints"]["Signature Verification"]
        self.assertEqual(sig_ep["signature_algorithm"], "Ed25519")
        self.assertIn("X-Throne-Signature", sig_ep["signature_headers"])
        self.assertIn("X-Throne-Timestamp", sig_ep["signature_headers"])
        for event_name in (
            "gift_purchased",
            "contribution_purchased",
            "gift_crowdfunded",
        ):
            self.assertIn(event_name, result["endpoints"])
        field_names = [
            f["name"] for f in result["endpoints"]["Payload Fields"]["fields"]
        ]
        self.assertIn("gift_id", field_names)
        self.assertIn("amount_cents", field_names)

    def test_diff_behavior_across_all_parsers(self) -> None:
        """
        Verify ``BaseParser.diff`` detects added or modified entries across every
        parser implementation.
        """
        cases = [
            (
                "streamlabs",
                StreamlabsParser(),
                SAMPLE_STREAMLABS_LLMS,
                SAMPLE_STREAMLABS_LLMS.replace("recent tips", "recent donations"),
                "Get Donations",
            ),
            (
                "streamelements",
                StreamElementsParser(),
                SAMPLE_STREAMELEMENTS_HTML,
                SAMPLE_STREAMELEMENTS_HTML.replace("new activity", "new tip activity"),
                "Message",
            ),
            (
                "tipeeestream",
                TipeeeStreamParser(),
                SAMPLE_TIPEEESTREAM_HTML,
                SAMPLE_TIPEEESTREAM_HTML.replace("simulated event", "test event"),
                "POST /v1.0/events.json",
            ),
            (
                "patreon",
                PatreonParser(),
                SAMPLE_PATREON_HTML,
                SAMPLE_PATREON_HTML.replace(
                    "Display name of the member", "Member display name"
                ),
                "Member",
            ),
            (
                "buymeacoffee",
                BuyMeACoffeeParser(),
                SAMPLE_BMC_OPENAPI,
                SAMPLE_BMC_OPENAPI.replace("paginated supporters", "active supporters"),
                "List Supporters",
            ),
            (
                "fourthwall",
                FourthwallParser(),
                SAMPLE_FOURTHWALL_LLMS,
                SAMPLE_FOURTHWALL_LLMS.replace("recent orders", "storefront orders"),
                "List Orders",
            ),
            (
                "throne",
                ThroneParser(),
                SAMPLE_THRONE_HTML,
                SAMPLE_THRONE_HTML.replace(
                    "Unique gift identifier", "Gift record identifier"
                ),
                "Payload Fields",
            ),
        ]
        for label, parser, lhs_raw, rhs_raw, expected_key in cases:
            with self.subTest(parser=label):
                diff = parser.diff(parser.parse(lhs_raw), parser.parse(rhs_raw))
                self.assertIn("endpoints", diff)
                self.assertIn(expected_key, diff["endpoints"])

    def test_cli_file_and_out_across_all_parsers(self) -> None:
        """
        Verify ``--file`` and ``--out`` write valid UTF-8 JSON and strip
        non-printable characters via ``BaseParser.printable`` for every parser.
        """
        cases = [
            ("streamlabs", StreamlabsParser(), "llms.txt", SAMPLE_STREAMLABS_LLMS),
            (
                "streamelements",
                StreamElementsParser(),
                "page.html",
                SAMPLE_STREAMELEMENTS_HTML,
            ),
            (
                "tipeeestream",
                TipeeeStreamParser(),
                "api.html",
                SAMPLE_TIPEEESTREAM_HTML,
            ),
            ("patreon", PatreonParser(), "docs.html", SAMPLE_PATREON_HTML),
            ("buymeacoffee", BuyMeACoffeeParser(), "openapi.json", SAMPLE_BMC_OPENAPI),
            ("fourthwall", FourthwallParser(), "llms.txt", SAMPLE_FOURTHWALL_LLMS),
            ("throne", ThroneParser(), "webhooks.html", SAMPLE_THRONE_HTML),
        ]
        with tempfile.TemporaryDirectory() as tmpdir:
            for label, parser, filename, sample in cases:
                with self.subTest(parser=label):
                    in_path = Path(tmpdir) / f"{label}_{filename}"
                    out_path = Path(tmpdir) / f"{label}.json"
                    in_path.write_text(f"{sample}\x0b\x0c", encoding="utf-8")
                    with patch.object(
                        sys,
                        "argv",
                        [
                            f"{label}.py",
                            "--file",
                            str(in_path),
                            "--out",
                            str(out_path),
                        ],
                    ):
                        parser.main()
                    loaded = json.loads(out_path.read_text(encoding="utf-8"))
                    self._assertValidSchema(loaded)

    def test_non_200_http_writes_stderr_and_exits_one(self) -> None:
        """
        Verify non-200 HTTP responses preserve ``streamactions.doc.parser/1``
        User-Agent, write ``<out>.stderr.txt``, and exit with status 1.
        """
        parsers = [
            ("streamlabs", StreamlabsParser()),
            ("streamelements", StreamElementsParser()),
            ("tipeeestream", TipeeeStreamParser()),
            ("patreon", PatreonParser()),
            ("buymeacoffee", BuyMeACoffeeParser()),
            ("fourthwall", FourthwallParser()),
            ("throne", ThroneParser()),
        ]
        with tempfile.TemporaryDirectory() as tmpdir:
            for label, parser in parsers:
                with self.subTest(parser=label):
                    out_path = Path(tmpdir) / f"{label}.json"
                    err_path = Path(f"{out_path}.stderr.txt")
                    mock_resp = MagicMock()
                    mock_resp.status_code = 503
                    mock_resp.headers = {"Content-Type": "text/plain"}
                    mock_resp.text = "Service Unavailable"
                    with (
                        patch(
                            "BaseParser.requests.get", return_value=mock_resp
                        ) as mock_get,
                        self.assertRaises(SystemExit) as ctx,
                    ):
                        parser.parseFromUrl(
                            f"https://example.invalid/{label}",
                            str(out_path),
                        )
                    self.assertEqual(ctx.exception.code, 1)
                    mock_get.assert_called_once_with(
                        f"https://example.invalid/{label}",
                        headers={"User-Agent": "streamactions.doc.parser/1"},
                    )
                    self.assertTrue(err_path.exists())
                    stderr_text = err_path.read_text(encoding="utf-8")
                    self.assertIn("503", stderr_text)
                    self.assertIn("Service Unavailable", stderr_text)


if __name__ == "__main__":
    unittest.main()
