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
Offline unit tests for the six Charity and Social Media ``DocParser``
implementations.
"""

import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

_PARSERS_ROOT = Path(__file__).resolve().parent.parent / "parsers"
for _subdir in (
    "tiltify",
    "donordrive",
    "justgiving",
    "mastodon",
    "bluesky",
    "threads",
):
    _path = str(_PARSERS_ROOT / _subdir)
    if _path not in sys.path:
        sys.path.insert(0, _path)

from BlueskyParser import BlueskyParser
from DonorDriveParser import DonorDriveParser
from JustGivingParser import JustGivingParser
from MastodonParser import MastodonParser
from ThreadsParser import ThreadsParser
from TiltifyParser import TiltifyParser

SAMPLE_TILTIFY_OPENAPI = json.dumps(
    {
        "openapi": "3.1.0",
        "info": {"title": "Tiltify API v5", "version": "5.0.0"},
        "paths": {
            "/api/public/campaigns/{campaign_id}/donations": {
                "get": {
                    "tags": ["Donations"],
                    "summary": "List Donations",
                    "operationId": "listDonations",
                    "description": "Returns paginated donations for a campaign.",
                    "parameters": [
                        {
                            "name": "limit",
                            "in": "query",
                            "required": False,
                            "schema": {"type": "integer"},
                        }
                    ],
                    "responses": {"200": {"description": "OK"}},
                }
            },
            "/api/public/campaigns/{campaign_id}/polls": {
                "get": {
                    "summary": "List Polls",
                    "responses": {"200": {"description": "OK"}},
                },
                "post": {
                    "summary": "List Polls",
                    "responses": {"201": {"description": "Created"}},
                },
            },
            "/api/public/campaigns/{campaign_id}/rewards": {
                "get": {
                    "summary": "List Rewards",
                    "responses": {"200": {"description": "OK"}},
                }
            },
            "/api/public/campaigns/{campaign_id}/milestones": {
                "get": {
                    "summary": "List Milestones",
                    "responses": {"200": {"description": "OK"}},
                }
            },
            "/api/public/facts": {
                "get": {
                    "summary": "List Facts",
                    "responses": {"200": {"description": "OK"}},
                }
            },
        },
        "webhooks": {
            "donationUpdated": {
                "post": {
                    "tags": ["Webhooks"],
                    "summary": "Donation Updated Webhook",
                    "description": "Verify X-Tiltify-Signature and X-Tiltify-Verision headers.",
                    "parameters": [
                        {
                            "name": "X-Tiltify-Signature",
                            "in": "header",
                            "required": True,
                            "schema": {"type": "string"},
                        },
                        {
                            "name": "X-Tiltify-Verision",
                            "in": "header",
                            "required": True,
                            "schema": {"type": "string"},
                        },
                    ],
                    "requestBody": {
                        "content": {
                            "application/json": {
                                "schema": {
                                    "$ref": "#/components/schemas/DonationWebhook"
                                }
                            }
                        }
                    },
                    "responses": {"200": {"description": "Accepted"}},
                }
            }
        },
        "components": {
            "schemas": {
                "DonationWebhook": {
                    "type": "object",
                    "description": "Webhook event payload for campaign donations.",
                    "required": ["meta", "data"],
                    "properties": {
                        "event_type": {
                            "type": "string",
                            "enum": [
                                "public:direct:donation_updated",
                                "public:direct:fact_updated",
                            ],
                        },
                        "data": {"type": "object"},
                    },
                }
            }
        },
    }
)

SAMPLE_TILTIFY_REDOCLY_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <div class="redoc-wrap">
      <div class="api-content">
        <div data-section-id="section/overview">
          <h1>Tiltify v5 API</h1>
          <div data-section-id="tag/Donations">
            <h2>Donations</h2>
            <div data-section-id="operation/getCampaignDonations">
              <h3>Get Campaign Donations</h3>
              <p>GET /api/public/campaigns/{campaign_id}/donations returns recent donations.</p>
            </div>
          </div>
          <div data-section-id="tag/Webhooks">
            <h2>Webhooks</h2>
            <div data-section-id="operation/webhookHeaders">
              <h3>Webhook Headers</h3>
              <p>Requests include X-Tiltify-Signature and X-Tiltify-Verision for event public:direct:donation_updated.</p>
              <table>
                <thead><tr><th>Header</th><th>Description</th></tr></thead>
                <tbody>
                  <tr><td>X-Tiltify-Signature</td><td>HMAC-SHA256 signature</td></tr>
                  <tr><td>X-Tiltify-Verision</td><td>Webhook payload version header</td></tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>
      </div>
    </div>
  </body>
</html>
"""

SAMPLE_DONORDRIVE_MD = """\
---
title: DonorDrive API
---

# DonorDrive API

## Polling Guidelines

Poll endpoints no faster than every 15s and send If-None-Match with the ETag header to receive 304 Not Modified responses.

## Participants

### Get Participant

GET /api/participants/{participantID}

Returns participant profile totals and metadata.

| Field | Type | Description |
| --- | --- | --- |
| participantID | integer | Unique participant identifier |
| sumDonations | number | Total funds raised |

### Get Participant Donations

GET /api/participants/{participantID}/donations

Returns donations received by a participant.

## Incentives

GET /api/events/{eventID}/incentives

Lists incentives for an event.

## Milestones

GET /api/participants/{participantID}/milestones

Lists fundraising milestones.

## Donors

GET /api/events/{eventID}/donors

Lists top donors.

## Teams

GET /api/teams/{teamID}

Returns team details.

## Events

GET /api/events/{eventID}

Returns event configuration.

```markdown
## Ignored Heading Inside Fence
```

## Notes

### Details

First details entry.

## Teams

### Details

Duplicate heading for disambiguation.
"""

SAMPLE_JUSTGIVING_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <main class="sky-docs">
      <h1>JustGiving SKY API</h1>
      <h2 id="auth">Authentication</h2>
      <p>Requests require OAuth 2.0 with PKCE (code_challenge, S256) and the Bb-Api-Subscription-Key header.</p>
      <h2 id="consumer-fundraising">Consumer Fundraising</h2>
      <h3 id="get-page">Get Fundraising Page</h3>
      <p>GET /jg/consumer/fundraising/pages/{pageShortName} returns fundraising page totals.</p>
      <h2 id="data-api">Data API</h2>
      <h3 id="get-donations">Get Donations Feed</h3>
      <p>GET /jg/data/campaigns/{campaignId}/donations retrieves donation rows.</p>
      <h2 id="quotas">Quota Tiers</h2>
      <p>Standard tier allows 5 calls per second and 50,000 calls per day.</p>
      <table>
        <thead><tr><th>Tier</th><th>Calls Per Second</th><th>Calls Per Day</th></tr></thead>
        <tbody>
          <tr><td>Standard</td><td>5</td><td>50,000</td></tr>
          <tr><td>Enterprise</td><td>50</td><td>1,000,000</td></tr>
        </tbody>
      </table>
      <h2 id="duplicates">Details</h2>
      <p>First details section.</p>
      <h3 id="duplicates-2">Details</h3>
      <p>Second details section.</p>
    </main>
  </body>
</html>
"""

SAMPLE_JUSTGIVING_OPENAPI = json.dumps(
    {
        "openapi": "3.0.3",
        "info": {
            "title": "JustGiving SKY API",
            "version": "1.0.0",
            "description": "Free tier quota allows 5 calls per second.",
        },
        "paths": {
            "/jg/consumer/v1/donations": {
                "get": {
                    "summary": "List Consumer Donations",
                    "description": "Requires Bb-Api-Subscription-Key and OAuth2 PKCE.",
                    "parameters": [
                        {
                            "name": "Bb-Api-Subscription-Key",
                            "in": "header",
                            "required": True,
                            "schema": {"type": "string"},
                        }
                    ],
                    "responses": {"200": {"description": "OK"}},
                }
            },
            "/jg/data/v1/campaigns": {
                "get": {
                    "summary": "List Data Campaigns",
                    "responses": {"200": {"description": "OK"}},
                }
            },
        },
        "components": {
            "securitySchemes": {
                "subscriptionKey": {
                    "type": "apiKey",
                    "in": "header",
                    "name": "Bb-Api-Subscription-Key",
                    "description": "Subscription key required on every call.",
                },
                "oauthPkce": {
                    "type": "oauth2",
                    "description": "OAuth2 PKCE authorization code flow.",
                },
            }
        },
    }
)

SAMPLE_MASTODON_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <article class="td-content">
      <h1>Statuses API</h1>
      <h2 id="post-status">Post a new status<a class="anchor" href="#post-status">#</a></h2>
      <p>Create a new status with optional media attachments.</p>
      <pre><code>POST /api/v1/statuses HTTP/1.1</code></pre>
      <p>OAuth: write:statuses</p>
      <table>
        <thead><tr><th>Parameter</th><th>Type</th><th>Description</th></tr></thead>
        <tbody>
          <tr><td>status</td><td>string</td><td>Text content of the status</td></tr>
          <tr><td>visibility</td><td>string</td><td>Visibility level</td></tr>
        </tbody>
      </table>
      <h2 id="search-v2">Search</h2>
      <p>GET /api/v2/search returns matching accounts, hashtags, and statuses.</p>
      <p>OAuth scopes: read:search</p>
      <h2 id="oauth-discovery">OAuth Authorization Server Metadata</h2>
      <p>GET /.well-known/oauth-authorization-server discovers server OAuth endpoints.</p>
      <h2 id="status-entity">Status Entity Attributes</h2>
      <dl>
        <dt>id</dt>
        <dd>Unique identifier of the status</dd>
        <dt>content</dt>
        <dd>HTML-encoded status body</dd>
      </dl>
      <pre><code>{"id": "123", "uri": "https://example.social/statuses/123"}</code></pre>
    </article>
  </body>
</html>
"""

SAMPLE_MASTODON_MD = """\
+++
title = "Statuses"
+++

# Statuses

## Read Timeline

GET /api/v1/timelines/home

OAuth scope: read:statuses

- `limit` - Maximum results to return

## OAuth Discovery

GET /.well-known/oauth-authorization-server

Returns authorization metadata.

## Search v2

GET /api/v2/search

OAuth scope: read:search

## Notes

### Read Timeline

Duplicate title for disambiguation.
"""

SAMPLE_BLUESKY_LEXICON = json.dumps(
    {
        "lexicon": 1,
        "id": "app.bsky.feed.post",
        "defs": {
            "main": {
                "type": "record",
                "description": "Record containing a Bluesky post.",
                "record": {
                    "type": "object",
                    "properties": {
                        "text": {
                            "type": "string",
                            "maxLength": 3000,
                            "maxGraphemes": 300,
                        },
                        "langs": {"type": "array"},
                    },
                },
            },
            "replyRef": {
                "type": "object",
                "description": "Reference to a parent and root post.",
                "properties": {
                    "parent": {"type": "ref"},
                },
            },
        },
    }
)

SAMPLE_BLUESKY_QUERY_LEXICON = json.dumps(
    {
        "lexicon": 1,
        "id": "com.atproto.server.getSession",
        "defs": {
            "main": {
                "type": "query",
                "description": "Get information about the current auth session.",
                "output": {
                    "schema": {
                        "type": "object",
                        "properties": {
                            "handle": {"type": "string", "maxLength": 253},
                        },
                    }
                },
            }
        },
    }
)

SAMPLE_BLUESKY_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <article class="theme-doc-markdown markdown">
      <h1>ATProto Guide</h1>
      <h2 id="oauth">OAuth 2.1<a class="hash-link" href="#oauth">#</a></h2>
      <p>Bluesky uses OAuth 2.1 with PAR (Pushed Authorization Requests), PKCE (S256), and DPoP sender-constrained tokens.</p>
      <h2 id="timeline">Get Timeline</h2>
      <p>GET /xrpc/app.bsky.feed.getTimeline returns posts from followed accounts.</p>
      <p>Record posts enforce maxGraphemes: 300 and maxLength: 3000.</p>
      <h2 id="duplicate">Overview</h2>
      <p>First overview section.</p>
      <h3>Overview</h3>
      <p>Nested overview section.</p>
    </article>
  </body>
</html>
"""

SAMPLE_BLUESKY_MD = """\
---
title: ATProto Specification
---

# ATProto Specification

## Create Session

POST /xrpc/com.atproto.server.createSession

Creates an authenticated session.

## OAuth 2.1 Requirements

Clients must implement PAR, PKCE, and DPoP proofs.

| Constraint | Value |
| --- | --- |
| maxSize | 1000000 |
"""

SAMPLE_BLUESKY_OPENAPI = json.dumps(
    {
        "openapi": "3.1.0",
        "info": {"title": "Bluesky AppView API", "version": "1.0.0"},
        "paths": {
            "/xrpc/app.bsky.feed.getAuthorFeed": {
                "parameters": [
                    {
                        "name": "actor",
                        "in": "query",
                        "required": True,
                        "schema": {"type": "string"},
                    }
                ],
                "get": {
                    "tags": ["app.bsky.feed"],
                    "summary": "Get Author Feed",
                    "operationId": "getAuthorFeed",
                    "description": "Retrieve posts authored by an account.",
                    "responses": {"200": {"description": "OK"}},
                },
            },
            "/xrpc/app.bsky.actor.getProfile": {
                "get": {
                    "summary": "Get Profile",
                    "responses": {"200": {"description": "OK"}},
                }
            },
            "/xrpc/com.atproto.sync.getBlob": {
                "get": {
                    "responses": {"200": {"description": "Blob bytes"}},
                }
            },
            "/xrpc/custom.example.ping": {
                "get": {"responses": {"200": {"description": "OK"}}},
                "post": {"responses": {"200": {"description": "OK"}}},
            },
            "/health": {
                "get": {
                    "summary": "Health Check",
                    "responses": {"200": {"description": "Healthy"}},
                }
            },
        },
    }
)

SAMPLE_THREADS_HTML = """\
<!DOCTYPE html>
<html>
  <body>
    <main class="devsite-article-body">
      <h1>Threads API</h1>
      <h2 id="oauth-scopes">OAuth2 Scopes</h2>
      <p>Request threads_basic, threads_content_publish, threads_manage_replies, and threads_manage_mentions permissions.</p>
      <table>
        <thead><tr><th>Scope</th><th>Description</th></tr></thead>
        <tbody>
          <tr><td>threads_basic</td><td>Read profile and media</td></tr>
          <tr><td>threads_read_replies</td><td>Read replies on owned posts</td></tr>
        </tbody>
      </table>
      <h2 id="token-exchange">Exchange Token</h2>
      <p>GET https://graph.threads.net/access_token uses grant_type th_exchange_token for a long-lived 60-day token. Authorization grants expire after 90 days if unused.</p>
      <h2 id="token-refresh">Refresh Token</h2>
      <p>GET https://graph.threads.net/refresh_access_token uses grant_type th_refresh_token to refresh a long-lived token.</p>
      <h2 id="create-container">Create Media Container</h2>
      <p>POST /{user-id}/threads creates a media container for step 1 of publishing.</p>
      <h2 id="publish-container">Publish Media Container</h2>
      <p>POST /{user-id}/threads_publish publishes the container created in step 1. Limit is 250 posts per 24 hours.</p>
      <h2 id="list-threads">List User Threads</h2>
      <p>GET /{user-id}/threads returns published Threads posts.</p>
      <h2 id="replies">Manage Replies</h2>
      <p>GET /{media-id}/replies retrieves replies. Rate limit is 1,000 replies per 24 hours.</p>
      <h2 id="mentions">List Mentions</h2>
      <p>GET /{user-id}/mentions returns posts mentioning the user.</p>
      <h2 id="dupe">Summary</h2>
      <p>First summary.</p>
      <h3>Summary</h3>
      <p>Second summary.</p>
    </main>
  </body>
</html>
"""


class CharityAndSocialParsersTests(unittest.TestCase):
    """
    Offline unit tests validating schema compliance, extraction accuracy, diff
    semantics, CLI file I/O, and non-200 HTTP error handling for all six
    charity and social media parsers.
    """

    def _assertValidSchema(self, result: dict) -> None:
        """
        Verify a parsed output dictionary obeys the shared ``DocParser`` schema.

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

    def test_tiltify_openapi_and_redocly_html(self) -> None:
        """
        Verify ``TiltifyParser`` parses OpenAPI JSON and Redocly HTML,
        including v5 resource groups and ``X-Tiltify-Signature`` /
        ``X-Tiltify-Verision`` headers and events.
        """
        parser = TiltifyParser()
        openapi = parser.parse(SAMPLE_TILTIFY_OPENAPI)
        self._assertValidSchema(openapi)
        self.assertEqual(
            openapi["endpoints"]["List Donations"]["resource_group"], "donations"
        )
        self.assertEqual(openapi["endpoints"]["List Facts"]["resource_group"], "facts")
        self.assertEqual(
            openapi["endpoints"]["List Rewards"]["resource_group"], "rewards"
        )
        self.assertEqual(
            openapi["endpoints"]["List Milestones"]["resource_group"], "milestones"
        )
        self.assertIn("List Polls", openapi["endpoints"])
        self.assertIn("Polls - List Polls", openapi["endpoints"])
        webhook = openapi["endpoints"]["Donation Updated Webhook"]
        self.assertEqual(webhook["kind"], "webhook")
        self.assertIn("X-Tiltify-Signature", webhook["webhook_headers"])
        self.assertIn("X-Tiltify-Verision", webhook["webhook_headers"])
        self.assertIn("public:direct:donation_updated", webhook["event_types"])
        self.assertIn("public:direct:fact_updated", webhook["event_types"])

        html_res = parser.parse(SAMPLE_TILTIFY_REDOCLY_HTML)
        self._assertValidSchema(html_res)
        self.assertEqual(
            html_res["endpoints"]["Get Campaign Donations"]["slug"],
            "#operation/getCampaignDonations",
        )
        self.assertEqual(
            html_res["endpoints"]["Get Campaign Donations"]["resource_group"],
            "donations",
        )
        hdr_ep = html_res["endpoints"]["Webhook Headers"]
        self.assertIn("X-Tiltify-Signature", hdr_ep["webhook_headers"])
        self.assertIn("X-Tiltify-Verision", hdr_ep["webhook_headers"])
        self.assertIn("public:direct:donation_updated", hdr_ep["event_types"])

    def test_donordrive_markdown(self) -> None:
        """
        Verify ``DonorDriveParser`` extracts ``/api/...`` resource endpoints,
        field tables, ``ETag`` / ``15s`` polling notes, and ignores fenced
        headings.
        """
        parser = DonorDriveParser()
        result = parser.parse(SAMPLE_DONORDRIVE_MD)
        self._assertValidSchema(result)
        poll_ep = result["endpoints"]["Polling Guidelines"]
        self.assertTrue(poll_ep["supports_etag"])
        self.assertEqual(poll_ep["recommended_poll_interval"], "15s")
        self.assertEqual(
            result["endpoints"]["Get Participant"]["resource"], "participants"
        )
        self.assertEqual(
            result["endpoints"]["Get Participant"]["fields"][0]["name"],
            "participantID",
        )
        self.assertEqual(
            result["endpoints"]["Get Participant Donations"]["resource"],
            "donations",
        )
        for ep_name, expected in (
            ("Incentives", "incentives"),
            ("Milestones", "milestones"),
            ("Donors", "donors"),
            ("Teams", "teams"),
            ("Events", "events"),
        ):
            self.assertEqual(result["endpoints"][ep_name]["resource"], expected)
        self.assertNotIn("Ignored Heading Inside Fence", result["endpoints"])
        self.assertIn("Details", result["endpoints"])
        self.assertIn("Teams - Details", result["endpoints"])

    def test_justgiving_html_and_openapi(self) -> None:
        """
        Verify ``JustGivingParser`` parses Blackbaud SKY API portal HTML and
        OpenAPI JSON for consumer/data routes, OAuth2 PKCE,
        ``Bb-Api-Subscription-Key``, and quota tiers.
        """
        parser = JustGivingParser()
        html_res = parser.parse(SAMPLE_JUSTGIVING_HTML)
        self._assertValidSchema(html_res)
        auth_ep = html_res["endpoints"]["Authentication"]
        self.assertTrue(auth_ep["auth_requirements"]["oauth2_pkce"])
        self.assertTrue(auth_ep["auth_requirements"]["requires_subscription_key"])
        self.assertEqual(
            html_res["endpoints"]["Get Fundraising Page"]["api_surface"], "consumer"
        )
        self.assertEqual(
            html_res["endpoints"]["Get Donations Feed"]["api_surface"], "data"
        )
        quotas_ep = html_res["endpoints"]["Quota Tiers"]
        self.assertEqual(len(quotas_ep["quota_tiers"]), 2)
        self.assertEqual(quotas_ep["quota_tiers"][0]["tier"], "Standard")
        self.assertIn("Details", html_res["endpoints"])
        self.assertIn("Details (2)", html_res["endpoints"])

        openapi = parser.parse(SAMPLE_JUSTGIVING_OPENAPI)
        self._assertValidSchema(openapi)
        self.assertEqual(
            openapi["endpoints"]["List Consumer Donations"]["api_surface"], "consumer"
        )
        self.assertEqual(
            openapi["endpoints"]["List Data Campaigns"]["api_surface"], "data"
        )
        self.assertIn("subscriptionKey", openapi["endpoints"])
        self.assertIn("oauthPkce", openapi["endpoints"])
        self.assertTrue(
            openapi["endpoints"]["oauthPkce"]["auth_requirements"]["oauth2_pkce"]
        )

    def test_justgiving_openapi_servers_and_api_surface(self) -> None:
        """
        Verify ``JustGivingParser`` combines OpenAPI ``servers[0].url`` with
        each path to record ``base_url`` and ``full_url`` and detect
        ``api_surface``, while preserving behavior when ``servers`` is absent
        or empty.
        """
        parser = JustGivingParser()
        cases = (
            (
                "consumer_server_url",
                [{"url": "https://api.sky.blackbaud.com/jg/consumer/app"}],
                "/consumer/v1/fundraising/pages/{pageShortName}",
                "https://api.sky.blackbaud.com/jg/consumer/app",
                "https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/{pageShortName}",
                "consumer",
            ),
            (
                "data_trailing_slash_and_relative_path",
                [
                    {},
                    {"url": "   "},
                    {"url": "https://api.sky.blackbaud.com/jg/data/app/"},
                ],
                "data/v1/campaigns",
                "https://api.sky.blackbaud.com/jg/data/app",
                "https://api.sky.blackbaud.com/jg/data/app/data/v1/campaigns",
                "data",
            ),
            (
                "empty_servers",
                [],
                "/jg/consumer/v1/donations",
                None,
                None,
                "consumer",
            ),
            (
                "missing_servers",
                None,
                "/jg/data/v1/campaigns",
                None,
                None,
                "data",
            ),
        )
        for (
            name,
            servers,
            route_path,
            expected_base,
            expected_full,
            expected_surface,
        ) in cases:
            with self.subTest(case=name):
                spec: dict = {
                    "openapi": "3.0.1",
                    "info": {"title": "JustGiving API", "version": "1.0.0"},
                    "paths": {
                        route_path: {
                            "get": {
                                "summary": "Test Operation",
                                "responses": {"200": {"description": "OK"}},
                            }
                        }
                    },
                }
                if servers is not None:
                    spec["servers"] = servers
                result = parser.parse(json.dumps(spec))
                entry = result["endpoints"]["Test Operation"]
                self.assertEqual(entry["path"], route_path)
                self.assertEqual(entry["api_surface"], expected_surface)
                if expected_base is None:
                    self.assertNotIn("base_url", entry)
                    self.assertNotIn("full_url", entry)
                else:
                    self._assertValidSchema(result)
                    self.assertEqual(entry["base_url"], expected_base)
                    self.assertEqual(entry["full_url"], expected_full)

    def test_mastodon_hugo_html_and_markdown(self) -> None:
        """
        Verify ``MastodonParser`` extracts ``/api/v1/...``, ``/api/v2/...``,
        and ``/.well-known/oauth-authorization-server`` routes, OAuth scopes,
        parameters, and response entity fields from both Hugo HTML and Markdown.
        """
        parser = MastodonParser()
        html_res = parser.parse(SAMPLE_MASTODON_HTML)
        self._assertValidSchema(html_res)
        post_ep = html_res["endpoints"]["Post a new status"]
        self.assertEqual(post_ep["api_version"], "v1")
        self.assertEqual(post_ep["path"], "/api/v1/statuses")
        self.assertIn("write:statuses", post_ep["oauth_scopes"])
        self.assertEqual(post_ep["parameters"][0]["name"], "status")
        self.assertEqual(html_res["endpoints"]["Search"]["api_version"], "v2")
        self.assertIn("read:search", html_res["endpoints"]["Search"]["oauth_scopes"])
        disc = html_res["endpoints"]["OAuth Authorization Server Metadata"]
        self.assertEqual(disc["api_version"], "oauth-discovery")
        self.assertEqual(disc["path"], "/.well-known/oauth-authorization-server")
        entity_names = [
            f["name"]
            for f in html_res["endpoints"]["Status Entity Attributes"]["entity_fields"]
        ]
        self.assertIn("id", entity_names)
        self.assertIn("content", entity_names)
        self.assertIn("uri", entity_names)

        md_res = parser.parse(SAMPLE_MASTODON_MD)
        self._assertValidSchema(md_res)
        self.assertEqual(
            md_res["endpoints"]["Read Timeline"]["path"], "/api/v1/timelines/home"
        )
        self.assertIn(
            "read:statuses", md_res["endpoints"]["Read Timeline"]["oauth_scopes"]
        )
        self.assertIn("Notes - Read Timeline", md_res["endpoints"])
        self.assertEqual(
            md_res["endpoints"]["OAuth Discovery"]["api_version"], "oauth-discovery"
        )

    def test_bluesky_lexicon_html_and_markdown(self) -> None:
        """
        Verify ``BlueskyParser`` handles ATProto Lexicon JSON, Docusaurus HTML,
        and ATProto specification Markdown including OAuth 2.1 PAR/PKCE/DPoP and
        schema limits.
        """
        parser = BlueskyParser()
        record_lex = parser.parse(SAMPLE_BLUESKY_LEXICON)
        self._assertValidSchema(record_lex)
        post_ep = record_lex["endpoints"]["app.bsky.feed.post"]
        self.assertEqual(post_ep["kind"], "record")
        self.assertEqual(post_ep["limits"]["main.record.text"]["maxGraphemes"], 300)
        self.assertEqual(post_ep["limits"]["main.record.text"]["maxLength"], 3000)
        self.assertIn("app.bsky.feed.post#replyRef", record_lex["endpoints"])

        query_lex = parser.parse(SAMPLE_BLUESKY_QUERY_LEXICON)
        self._assertValidSchema(query_lex)
        sess_ep = query_lex["endpoints"]["com.atproto.server.getSession"]
        self.assertEqual(sess_ep["method"], "GET")
        self.assertEqual(sess_ep["path"], "/xrpc/com.atproto.server.getSession")

        html_res = parser.parse(SAMPLE_BLUESKY_HTML)
        self._assertValidSchema(html_res)
        oauth_ep = html_res["endpoints"]["OAuth 2.1"]
        for feature in ("oauth2.1", "par", "pkce", "dpop"):
            self.assertIn(feature, oauth_ep["oauth_features"])
        tl_ep = html_res["endpoints"]["Get Timeline"]
        self.assertEqual(tl_ep["kind"], "xrpc")
        self.assertIn("app.bsky.feed.getTimeline", tl_ep["nsids"])
        self.assertEqual(tl_ep["limits"]["maxGraphemes"], 300)
        self.assertIn("Overview", html_res["endpoints"])
        self.assertIn("Overview (2)", html_res["endpoints"])

        md_res = parser.parse(SAMPLE_BLUESKY_MD)
        self._assertValidSchema(md_res)
        self.assertIn(
            "com.atproto.server.createSession",
            md_res["endpoints"]["Create Session"]["nsids"],
        )
        self.assertEqual(
            md_res["endpoints"]["OAuth 2.1 Requirements"]["limits"]["maxSize"],
            1000000,
        )

    def test_threads_meta_html(self) -> None:
        """
        Verify ``ThreadsParser`` extracts OAuth2 scopes, token grant flows,
        two-step container publishing, ``GET /{user-id}/threads``, replies,
        mentions, and rate-limit/90-day-grant notes.
        """
        parser = ThreadsParser()
        result = parser.parse(SAMPLE_THREADS_HTML)
        self._assertValidSchema(result)
        scope_ep = result["endpoints"]["OAuth2 Scopes"]
        for scope in (
            "threads_basic",
            "threads_content_publish",
            "threads_manage_replies",
            "threads_manage_mentions",
            "threads_read_replies",
        ):
            self.assertIn(scope, scope_ep["oauth_scopes"])
        exch_ep = result["endpoints"]["Exchange Token"]
        self.assertIn("th_exchange_token", exch_ep["grant_types"])
        self.assertTrue(any("90 days" in note for note in exch_ep["token_grant_notes"]))
        self.assertIn(
            "th_refresh_token", result["endpoints"]["Refresh Token"]["grant_types"]
        )
        create_ep = result["endpoints"]["Create Media Container"]
        self.assertEqual(create_ep["publish_step"], "container_create")
        self.assertEqual(create_ep["path"], "/{user-id}/threads")
        pub_ep = result["endpoints"]["Publish Media Container"]
        self.assertEqual(pub_ep["publish_step"], "container_publish")
        self.assertEqual(pub_ep["path"], "/{user-id}/threads_publish")
        self.assertNotIn("threads_publish", pub_ep.get("oauth_scopes", []))
        self.assertTrue(any("250 posts" in note for note in pub_ep["rate_limit_notes"]))
        self.assertEqual(result["endpoints"]["List User Threads"]["method"], "GET")
        self.assertEqual(
            result["endpoints"]["List User Threads"]["path"], "/{user-id}/threads"
        )
        self.assertEqual(result["endpoints"]["Manage Replies"]["kind"], "replies")
        self.assertTrue(
            any(
                "1,000 replies" in note
                for note in result["endpoints"]["Manage Replies"]["rate_limit_notes"]
            )
        )
        self.assertEqual(result["endpoints"]["List Mentions"]["kind"], "mentions")
        self.assertIn("Summary", result["endpoints"])
        self.assertIn("Summary (2)", result["endpoints"])

    def test_diff_behavior_across_all_parsers(self) -> None:
        """
        Verify ``BaseParser.diff`` detects modified entries across all six
        parsers.
        """
        cases = [
            (
                "tiltify",
                TiltifyParser(),
                SAMPLE_TILTIFY_OPENAPI,
                SAMPLE_TILTIFY_OPENAPI.replace(
                    "paginated donations", "recent donations"
                ),
                "List Donations",
            ),
            (
                "donordrive",
                DonorDriveParser(),
                SAMPLE_DONORDRIVE_MD,
                SAMPLE_DONORDRIVE_MD.replace("every 15s", "every 30s"),
                "Polling Guidelines",
            ),
            (
                "justgiving",
                JustGivingParser(),
                SAMPLE_JUSTGIVING_HTML,
                SAMPLE_JUSTGIVING_HTML.replace("50,000", "75,000"),
                "Quota Tiers",
            ),
            (
                "mastodon",
                MastodonParser(),
                SAMPLE_MASTODON_HTML,
                SAMPLE_MASTODON_HTML.replace(
                    "Visibility level", "Post visibility level"
                ),
                "Post a new status",
            ),
            (
                "bluesky",
                BlueskyParser(),
                SAMPLE_BLUESKY_LEXICON,
                SAMPLE_BLUESKY_LEXICON.replace("300", "350", 1),
                "app.bsky.feed.post",
            ),
            (
                "threads",
                ThreadsParser(),
                SAMPLE_THREADS_HTML,
                SAMPLE_THREADS_HTML.replace("250 posts", "300 posts"),
                "Publish Media Container",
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
        non-printable characters via ``BaseParser.printable`` for all six
        parsers.
        """
        cases = [
            ("tiltify", TiltifyParser(), "openapi.json", SAMPLE_TILTIFY_OPENAPI),
            ("donordrive", DonorDriveParser(), "api.md", SAMPLE_DONORDRIVE_MD),
            ("justgiving", JustGivingParser(), "sky.html", SAMPLE_JUSTGIVING_HTML),
            ("mastodon", MastodonParser(), "api.html", SAMPLE_MASTODON_HTML),
            ("bluesky", BlueskyParser(), "lexicon.json", SAMPLE_BLUESKY_LEXICON),
            ("threads", ThreadsParser(), "docs.html", SAMPLE_THREADS_HTML),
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
            ("tiltify", TiltifyParser()),
            ("donordrive", DonorDriveParser()),
            ("justgiving", JustGivingParser()),
            ("mastodon", MastodonParser()),
            ("bluesky", BlueskyParser()),
            ("threads", ThreadsParser()),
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

    def test_justgiving_fetch_url_accept_header(self) -> None:
        """
        Verify ``JustGivingParser.fetchUrl`` adds the OpenAPI ``Accept`` header
        only for Blackbaud APIM ``export=true`` URLs and preserves non-200
        ``.stderr.txt`` + exit(1) handling.
        """
        parser = JustGivingParser()
        export_url = (
            "https://developer.sky.blackbaud.com/developer/apis/"
            "jg-consumer?export=true&api-version=2022-04-01-preview"
        )
        expected_headers = {
            "User-Agent": "streamactions.doc.parser/1",
            "Accept": "application/vnd.oai.openapi+json",
        }
        default_headers = {"User-Agent": "streamactions.doc.parser/1"}

        with tempfile.TemporaryDirectory() as tmpdir:
            with self.subTest(case="export_200"):
                mock_resp = MagicMock()
                mock_resp.status_code = 200
                mock_resp.text = f"{SAMPLE_JUSTGIVING_OPENAPI}\x0b\x0c"
                with patch(
                    "BaseParser.requests.get", return_value=mock_resp
                ) as mock_get:
                    body = parser.fetchUrl(export_url)
                mock_get.assert_called_once_with(export_url, headers=expected_headers)
                self.assertNotIn("\x0b", body)
                self.assertNotIn("\x0c", body)
                self._assertValidSchema(parser.parse(body))

            with self.subTest(case="export_500"):
                out_path = Path(tmpdir) / "jg_export.json"
                err_path = Path(f"{out_path}.stderr.txt")
                mock_resp = MagicMock()
                mock_resp.status_code = 500
                mock_resp.headers = {"Content-Type": "text/plain"}
                mock_resp.text = "Internal Server Error"
                with (
                    patch(
                        "BaseParser.requests.get", return_value=mock_resp
                    ) as mock_get,
                    self.assertRaises(SystemExit) as ctx,
                ):
                    parser.parseFromUrl(export_url, str(out_path))
                self.assertEqual(ctx.exception.code, 1)
                mock_get.assert_called_once_with(export_url, headers=expected_headers)
                self.assertTrue(err_path.exists())
                stderr_text = err_path.read_text(encoding="utf-8")
                self.assertIn("500", stderr_text)
                self.assertIn("Internal Server Error", stderr_text)

            for label, other_url in (
                (
                    "export_false",
                    "https://developer.sky.blackbaud.com/developer/apis/jg-consumer?export=false",
                ),
                (
                    "no_export_param",
                    "https://developer.sky.blackbaud.com/developer/apis/jg-consumer",
                ),
                (
                    "different_host",
                    "https://developer.sky.blackbaud.com.example.invalid/developer/apis/jg-consumer?export=true",
                ),
            ):
                with self.subTest(case=label):
                    mock_resp = MagicMock()
                    mock_resp.status_code = 200
                    mock_resp.text = "<html><body><h1>Docs</h1></body></html>"
                    with patch(
                        "BaseParser.requests.get", return_value=mock_resp
                    ) as mock_get:
                        parser.fetchUrl(other_url)
                    mock_get.assert_called_once_with(other_url, headers=default_headers)

    def test_bluesky_openapi_json(self) -> None:
        """
        Verify ``BlueskyParser`` parses OpenAPI JSON ``paths`` grouped by tag
        or NSID prefix into schema-compliant ``toc`` and ``endpoints``.
        """
        parser = BlueskyParser()
        result = parser.parse(SAMPLE_BLUESKY_OPENAPI)
        self._assertValidSchema(result)

        self.assertIn("app.bsky.feed", result["toc"])
        self.assertIn("app.bsky.actor", result["toc"])
        self.assertIn("com.atproto.sync", result["toc"])
        self.assertIn("custom.example", result["toc"])
        self.assertIn("Paths", result["toc"])

        author_feed = result["endpoints"]["Get Author Feed"]
        self.assertEqual(author_feed["category"], "app.bsky.feed")
        self.assertEqual(author_feed["kind"], "xrpc")
        self.assertEqual(author_feed["method"], "GET")
        self.assertEqual(author_feed["path"], "/xrpc/app.bsky.feed.getAuthorFeed")
        self.assertEqual(author_feed["slug"], "/xrpc/app.bsky.feed.getAuthorFeed")
        self.assertEqual(author_feed["nsid"], "app.bsky.feed.getAuthorFeed")
        self.assertIn("app.bsky.feed.getAuthorFeed", author_feed["nsids"])
        self.assertEqual(author_feed["operation_id"], "getAuthorFeed")
        self.assertEqual(author_feed["parameters"][0]["name"], "actor")
        self.assertEqual(author_feed["responses"]["200"], "OK")
        self.assertEqual(author_feed["source_type"], "openapi")

        self.assertEqual(
            result["endpoints"]["Get Profile"]["category"], "app.bsky.actor"
        )
        self.assertIn("com.atproto.sync.getBlob", result["endpoints"])
        self.assertEqual(
            result["endpoints"]["custom.example.ping"]["slug"],
            "/xrpc/custom.example.ping#get",
        )
        self.assertEqual(
            result["endpoints"]["custom.example - custom.example.ping"]["slug"],
            "/xrpc/custom.example.ping#post",
        )
        self.assertEqual(result["endpoints"]["Health Check"]["kind"], "rest")


if __name__ == "__main__":
    unittest.main()
