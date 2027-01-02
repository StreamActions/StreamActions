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
Offline unit tests for the YouTube and Google Identity documentation parsers.
"""

import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

_YOUTUBE_PARSERS_DIR = str(
    Path(__file__).resolve().parent.parent / "parsers" / "youtube"
)
if _YOUTUBE_PARSERS_DIR not in sys.path:
    sys.path.insert(0, _YOUTUBE_PARSERS_DIR)

from YouTubeGenericDocumentationParser import YouTubeGenericDocumentationParser
from YouTubeMarkdownBaseParser import YouTubeMarkdownBaseParser
from YouTubeQuotaParser import YouTubeQuotaParser
from YouTubeReferenceParser import YouTubeReferenceParser
from YouTubeScopesParser import YouTubeScopesParser
from YouTubeStreamingChatParser import YouTubeStreamingChatParser

SAMPLE_LIVE_REST_MD = """\
# YouTube Live Streaming API Reference

## Overview

Manage live broadcasts and live chat streams.

## Resource types

### LiveBroadcasts

For more information about this resource, see its [resource representation](https://developers.google.com/youtube/data/live/reference/rest/v3/liveBroadcasts.md.txt#resource).

| Method | HTTP request | Description |
|---|---|---|
| URIs relative to `https://www.googleapis.com/youtube/v3` |||
| `list` | `GET /liveBroadcasts` | Returns a list of YouTube broadcasts that match the API request parameters. |
| `insert` | `POST /liveBroadcasts` | Creates a broadcast. |
| `bind` | `POST /liveBroadcasts/bind` | Binds a YouTube broadcast to a stream. |

### LiveChatMessages

For more information about this resource, see its [resource representation](https://developers.google.com/youtube/data/live/reference/rest/v3/liveChatMessages.md.txt#resource).

| Method | HTTP request | Description |
|---|---|---|
| URIs relative to `https://www.googleapis.com/youtube/v3` |||
| `list` | `GET /liveChatMessages` | Lists live chat messages for a specific chat. |
| `streamList` | Enables a server-streaming connection for receiving live chat messages for a specific chat in low latency. |
| `insert` | `POST /liveChatMessages` | Adds a message to a live chat. |
"""

SAMPLE_DATA_V3_REST_MD = """\
# YouTube Data API v3 Reference

## Resource types

### Channels

For more information about this resource, see its [resource representation](https://developers.google.com/youtube/data/reference/rest/v3/channels.md.txt#resource).

| Method | HTTP request | Description |
|---|---|---|
| URIs relative to `https://www.googleapis.com/youtube/v3` |||
| `list` | `GET /channels` | Returns a collection of zero or more `channel` resources that match the request criteria. |
| `update` | `PUT /channels` | Updates a channel's metadata. |

### Videos

For more information about this resource, see its [resource representation](https://developers.google.com/youtube/data/reference/rest/v3/videos.md.txt#resource).

| Method | HTTP request | Description |
|---|---|---|
| URIs relative to `https://www.googleapis.com/youtube/v3` |||
| `list` | `GET /videos` | Returns a list of videos that match the API request parameters. |
| `insert` | `POST /videos` | Uploads a video to YouTube and optionally sets the video's metadata. |
| `update` | `PUT /videos` | Updates a video's metadata. |
"""

SAMPLE_LIVE_BROADCASTS_LIST_SUBPAGE_MD = """\
# liveBroadcasts.list

## Request

### HTTP request

```
GET https://www.googleapis.com/youtube/v3/liveBroadcasts
```

### Parameters

| Parameter name | Value | Description |
|---|---|---|
| **Required parameters** |||
| `part` | `string` | The `part` parameter specifies a comma-separated list of one or more `liveBroadcast` resource properties. |
| **Optional parameters** |||
| `broadcastStatus` | `string` | Filters the API response to only include broadcasts with the specified status. |

### Authorization

This request requires authorization with at least one of the following scopes:

- `https://www.googleapis.com/auth/youtube.readonly`
- `https://www.googleapis.com/auth/youtube`
- `https://www.googleapis.com/auth/youtube.force-ssl`

## Response

### Properties

| Property name | Value | Description |
|---|---|---|
| `kind` | `string` | Identifies the API resource's type (`youtube#liveBroadcastListResponse`). |
| `items[]` | `list` | A list of broadcasts that match the request criteria. |
"""

SAMPLE_QUOTA_MD = """\
# YouTube Data API Quota Costs

Projects that enable the YouTube Data API have a default quota allocation of 10,000 units per day, an amount sufficient for the majority of our API users.

Daily quotas reset at midnight Pacific Time.

Note that `search.list` and `videos.insert` also have separate 100-request-per-day buckets in addition to standard quota costs.

| Quota costs |||
|---|---|---|
| resource | method | cost |
| ### liveBroadcasts | bind | 1 |
|   | list | 1 |
| ### liveChatBans | delete | 200 |
|   | insert | 200 |
| ### liveChatMessages | delete | 20 |
|   | insert | 20 |
|   | list | 5 |
|   | streamList | 5 |
|   | transition | 20 |
| ### videos | list | 1 |
|   | update | 50 |
"""

SAMPLE_STREAMING_CHAT_MD = """\
# Streaming Live Chat

## Before you begin

Enable the YouTube Data API v3 in your Google Cloud project.

## Demo

### stream_list_demo.py

```python
# Initialize the gRPC channel and stub
# Call StreamList and iterate responses
def run_stream():
    pass
```

### stream_list.proto

`````protobuf
// Example usage notes with nested backticks:
// ```json
// {"live_chat_id": "..."}
// ```
syntax = "proto2";

package youtube.api.v3;

service V3DataLiveChatMessageService {
  rpc StreamList(LiveChatMessageListRequest) returns (stream LiveChatMessageListResponse) {}
}

message LiveChatMessageListRequest {
  optional string live_chat_id = 1;
  optional string hl = 2;
  optional uint32 profile_image_size = 3;
  optional uint32 max_results = 98;
  optional string page_token = 99;
}

message LiveChatMessageListResponse {
  optional string kind = 1;
  optional string etag = 2;
  optional string next_page_token = 4;
  optional uint32 polling_interval_millis = 5;
  repeated LiveChatMessage items = 7;
}

message LiveChatMessage {
  optional string kind = 1;
  optional string id = 3;
  optional LiveChatMessageSnippet snippet = 4;
  optional LiveChatMessageAuthorDetails author_details = 5;
}

message LiveChatMessageAuthorDetails {
  optional string channel_id = 1;
  optional string display_name = 4;
  optional bool is_chat_moderator = 7;
}

message LiveChatMessageSnippet {
  message TypeWrapper {
    enum Type {
      INVALID_TYPE = 0;
      TEXT_MESSAGE_EVENT = 1;
      SUPER_CHAT_EVENT = 15;
    }
  }
  optional TypeWrapper.Type type = 1;
  optional string live_chat_id = 2;
  optional string display_message = 16;
}
`````

## Managing Connections for High-Load Streaming

If a `StreamList` connection drops due to a timeout or transient error, reconnect using the latest `nextPageToken` as the `pageToken` parameter so no chat messages are missed.
"""

SAMPLE_AUTHENTICATION_MD = """\
# Implementing OAuth 2.0 Authorization

## Project setup

Create OAuth 2.0 credentials in the Google Cloud Console.

## Access and refresh tokens

Send a `POST` request to `https://oauth2.googleapis.com/token` to exchange an authorization code for access and refresh tokens, or pass `grant_type=refresh_token` to refresh an expired token.

To revoke a token, send a request to `https://oauth2.googleapis.com/revoke?token=<REFRESH_TOKEN>`.

## API scopes

| Scope | Description |
|---|---|
| `https://www.googleapis.com/auth/youtube` | Manage your YouTube account. |
| `https://www.googleapis.com/auth/youtube.readonly` | View your YouTube account. |
| `https://www.googleapis.com/auth/youtube.force-ssl` | See, edit, and permanently delete your YouTube videos, ratings, comments and captions. |
| `https://www.googleapis.com/auth/youtube.upload` | Manage your YouTube videos. |

## OAuth 2.0 flows

Choose the web server, installed app, or device flow depending on your client.
"""

SAMPLE_WEB_SERVER_MD = """\
# Using OAuth 2.0 for Web Server Applications

## Prerequisites

Enable the API in your project.

## Step 1: Set authorization parameters

Configure the authorization URL with scopes and access type.

### Python

```python
# Specify the scopes your application needs
# Do not treat this Python comment as a heading
SCOPES = ["https://www.googleapis.com/auth/youtube.readonly"]
```

### HTTP/REST

Send users to the Google authorization endpoint.

## Step 2: Redirect to Google's OAuth 2.0 server

Redirect the user agent.

### Python

```python
# Redirect to authorization_url
authorization_url = "https://accounts.google.com/o/oauth2/v2/auth"
```
"""

SAMPLE_OPENID_CONNECT_MD = """\
# OpenID Connect

## Setting up OAuth 2.0

Register your redirect URI and obtain client credentials.

## Obtaining user profile information {#user-profile}

Decode the ID token or query the UserInfo endpoint.

### Validating an ID token

Verify the `iss`, `aud`, and `exp` claims before trusting the token.

```python
# Validate JWT signature and claims
def verify_token(id_token: str) -> None:
    pass
```
"""


class YouTubeMarkdownBaseParserTests(unittest.TestCase):
    """
    Tests for URL normalization, fenced code blocks, and Markdown helpers on
    YouTubeMarkdownBaseParser.
    """

    def test_to_markdown_url_normalization(self) -> None:
        """
        Verify Google Devsite URLs normalize to .md across trailing slashes,
        fragments, and existing .md/.md.txt suffixes.
        """
        cases = [
            (
                "https://developers.google.com/youtube/data/live/reference/rest",
                "https://developers.google.com/youtube/data/live/reference/rest.md",
            ),
            (
                "https://developers.google.com/youtube/data/live/reference/rest/",
                "https://developers.google.com/youtube/data/live/reference/rest.md",
            ),
            (
                "https://developers.google.com/youtube/data/live/reference/rest/#livebroadcasts",
                "https://developers.google.com/youtube/data/live/reference/rest.md",
            ),
            (
                "https://developers.google.com/youtube/data/reference/rest.md#resource",
                "https://developers.google.com/youtube/data/reference/rest.md",
            ),
            (
                "https://developers.google.com/youtube/data/live/reference/rest/v3/liveBroadcasts.md.txt#resource",
                "https://developers.google.com/youtube/data/live/reference/rest/v3/liveBroadcasts.md.txt",
            ),
        ]
        for raw_url, expected in cases:
            with self.subTest(raw_url=raw_url):
                self.assertEqual(
                    YouTubeMarkdownBaseParser.toMarkdownUrl(raw_url),
                    expected,
                )

    def test_fetch_url_normalizes_and_handles_errors(self) -> None:
        """
        Verify fetchUrl sends normalized .md requests and writes .stderr.txt on
        non-200 responses.
        """
        parser = YouTubeMarkdownBaseParser()
        ok_resp = MagicMock()
        ok_resp.status_code = 200
        ok_resp.text = "# Title\x0b\nBody"

        with patch("BaseParser.requests.get", return_value=ok_resp) as mock_get:
            text = parser.fetchUrl(
                "https://developers.google.com/youtube/data/guides/authentication/#scopes"
            )

        mock_get.assert_called_once_with(
            "https://developers.google.com/youtube/data/guides/authentication.md",
            headers={"User-Agent": "streamactions.doc.parser/1"},
        )
        self.assertEqual(text, "# Title\nBody")

        err_resp = MagicMock()
        err_resp.status_code = 404
        err_resp.headers = {"Content-Type": "text/plain"}
        err_resp.text = "Not Found"

        with tempfile.TemporaryDirectory() as tmpdir:
            out_path = str(Path(tmpdir) / "youtube.json")
            parser._out = out_path
            with (
                patch("BaseParser.requests.get", return_value=err_resp),
                self.assertRaises(SystemExit) as exit_ctx,
            ):
                parser.fetchUrl("https://developers.google.com/youtube/missing")

            self.assertEqual(exit_ctx.exception.code, 1)
            stderr_file = Path(f"{out_path}.stderr.txt")
            self.assertTrue(stderr_file.exists())
            self.assertIn("404", stderr_file.read_text(encoding="utf8"))

    def test_iter_headings_and_extract_code_blocks_respect_fence_length(self) -> None:
        """
        Verify longer backtick fences containing inner triple backticks and Python
        comments do not leak headings.
        """
        md = (
            "## Real Section\n\n"
            "`````protobuf\n"
            "// ```\n"
            "# Fake heading inside fence\n"
            'syntax = "proto2";\n'
            "```\n"
            "`````\n\n"
            "### After Fence {#custom-id}\n"
        )
        headings = list(YouTubeMarkdownBaseParser.iterHeadings(md))
        self.assertEqual(
            [(h["level"], h["title"], h["slug"]) for h in headings],
            [
                (2, "Real Section", "#real-section"),
                (3, "After Fence", "#custom-id"),
            ],
        )
        blocks = YouTubeMarkdownBaseParser.extractCodeBlocks(md)
        self.assertEqual(len(blocks), 1)
        self.assertEqual(blocks[0][0], "protobuf")
        self.assertIn('syntax = "proto2";', blocks[0][1])


class YouTubeReferenceParserTests(unittest.TestCase):
    """
    Tests for YouTubeReferenceParser across Live Streaming and Data API v3 fixtures.
    """

    def setUp(self) -> None:
        """
        Create a fresh YouTubeReferenceParser instance for each test.
        """
        self.parser = YouTubeReferenceParser()

    def test_parse_live_and_data_v3_reference_fixtures_offline(self) -> None:
        """
        Verify both Live Streaming and Data API v3 REST reference pages parse
        2-column and 3-column rows while skipping banner rows.
        """
        live_res = self.parser.parse(SAMPLE_LIVE_REST_MD)
        self.assertIn("LiveBroadcasts", live_res["toc"])
        self.assertIn("LiveChatMessages", live_res["toc"])
        self.assertEqual(
            [e["endpoint"] for e in live_res["toc"]["LiveChatMessages"]],
            [
                "LiveChatMessages.list",
                "LiveChatMessages.streamList",
                "LiveChatMessages.insert",
            ],
        )
        self.assertEqual(
            live_res["endpoints"]["LiveBroadcasts.list"],
            {
                "slug": "rest/v3/liveBroadcasts/list",
                "http_method": "GET",
                "path": "/liveBroadcasts",
                "description": "Returns a list of YouTube broadcasts that match the API request parameters.",
            },
        )
        self.assertEqual(
            live_res["endpoints"]["LiveChatMessages.streamList"],
            {
                "slug": "rest/v3/liveChatMessages/streamList",
                "http_method": None,
                "path": None,
                "description": "Enables a server-streaming connection for receiving live chat messages for a specific chat in low latency.",
            },
        )

        v3_res = self.parser.parse(SAMPLE_DATA_V3_REST_MD)
        self.assertEqual(
            [e["endpoint"] for e in v3_res["toc"]["Videos"]],
            ["Videos.list", "Videos.insert", "Videos.update"],
        )
        self.assertEqual(v3_res["endpoints"]["Channels.update"]["http_method"], "PUT")
        self.assertEqual(v3_res["endpoints"]["Channels.update"]["path"], "/channels")

    def test_parse_from_url_hydrates_subpages_and_survives_404(self) -> None:
        """
        Verify parseFromUrl hydrates method subpage details when HTTP 200 and
        gracefully ignores non-200 subpage responses.
        """

        def fake_get(url: str, headers: dict[str, str]) -> MagicMock:
            resp = MagicMock()
            if url.endswith("/youtube/data/live/reference/rest.md"):
                resp.status_code = 200
                resp.text = SAMPLE_LIVE_REST_MD
            elif url.endswith("/youtube/data/reference/rest/v3/liveBroadcasts/list.md"):
                resp.status_code = 200
                resp.text = SAMPLE_LIVE_BROADCASTS_LIST_SUBPAGE_MD
            else:
                resp.status_code = 404
                resp.text = "Not Found"
            return resp

        with patch("BaseParser.requests.get", side_effect=fake_get):
            result = self.parser.parseFromUrl(
                "https://developers.google.com/youtube/data/live/reference/rest"
            )

        hydrated = result["endpoints"]["LiveBroadcasts.list"]
        self.assertEqual(
            [p["name"] for p in hydrated["parameters"]],
            ["part", "broadcastStatus"],
        )
        self.assertEqual(
            hydrated["scopes"],
            [
                "https://www.googleapis.com/auth/youtube.readonly",
                "https://www.googleapis.com/auth/youtube",
                "https://www.googleapis.com/auth/youtube.force-ssl",
            ],
        )
        self.assertEqual(
            [f["name"] for f in hydrated["response_fields"]],
            ["kind", "items[]"],
        )
        self.assertNotIn(
            "parameters", result["endpoints"]["LiveChatMessages.streamList"]
        )

    def test_diff_detects_added_method(self) -> None:
        """
        Verify BaseParser.diff detects newly added REST methods.
        """
        lhs = self.parser.parse(SAMPLE_DATA_V3_REST_MD)
        rhs_md = (
            SAMPLE_DATA_V3_REST_MD
            + "| `delete` | `DELETE /videos` | Deletes a YouTube video. |\n"
        )
        rhs = self.parser.parse(rhs_md)
        diff = self.parser.diff(lhs, rhs)
        self.assertEqual(diff["endpoints"]["Videos.delete"], {"_operation": "add"})


class YouTubeQuotaParserTests(unittest.TestCase):
    """
    Tests for YouTubeQuotaParser table parsing and daily quota metadata.
    """

    def setUp(self) -> None:
        """
        Create a fresh YouTubeQuotaParser instance for each test.
        """
        self.parser = YouTubeQuotaParser()

    def test_parse_quota_costs_and_metadata(self) -> None:
        """
        Verify quota costs for continuation rows and quota metadata are extracted.
        """
        result = self.parser.parse(SAMPLE_QUOTA_MD)

        expected_costs = {
            "liveBroadcasts.bind": 1,
            "liveBroadcasts.list": 1,
            "liveChatBans.delete": 200,
            "liveChatBans.insert": 200,
            "liveChatMessages.delete": 20,
            "liveChatMessages.insert": 20,
            "liveChatMessages.list": 5,
            "liveChatMessages.streamList": 5,
            "liveChatMessages.transition": 20,
            "videos.list": 1,
            "videos.update": 50,
        }
        for endpoint_name, expected_cost in expected_costs.items():
            with self.subTest(endpoint=endpoint_name):
                self.assertIn(endpoint_name, result["endpoints"])
                self.assertEqual(
                    result["endpoints"][endpoint_name]["cost"], expected_cost
                )

        self.assertEqual(
            [e["endpoint"] for e in result["toc"]["liveChatMessages"]],
            [
                "liveChatMessages.delete",
                "liveChatMessages.insert",
                "liveChatMessages.list",
                "liveChatMessages.streamList",
                "liveChatMessages.transition",
            ],
        )

        overview = result["endpoints"]["Quota Overview"]
        self.assertEqual(overview["default_daily_quota"], 10000)
        self.assertEqual(overview["reset_timezone"], "Pacific Time")
        self.assertTrue(
            any(
                "search.list" in note and "videos.insert" in note
                for note in overview["quota_notes"]
            )
        )

    def test_diff_detects_quota_cost_change(self) -> None:
        """
        Verify BaseParser.diff detects quota cost changes.
        """
        lhs = self.parser.parse(SAMPLE_QUOTA_MD)
        rhs = self.parser.parse(
            SAMPLE_QUOTA_MD.replace("|   | update | 50 |", "|   | update | 100 |")
        )
        diff = self.parser.diff(lhs, rhs)
        self.assertEqual(diff["endpoints"]["videos.update"]["cost"]["rhs"], 100)


class YouTubeStreamingChatParserTests(unittest.TestCase):
    """
    Tests for YouTubeStreamingChatParser guide sections and protobuf extraction.
    """

    def setUp(self) -> None:
        """
        Create a fresh YouTubeStreamingChatParser instance for each test.
        """
        self.parser = YouTubeStreamingChatParser()

    def test_parse_guide_and_five_backtick_protobuf(self) -> None:
        """
        Verify guide headings, 5-backtick protobuf parsing, nested enums, and
        reconnect notes are extracted while ignoring Python comments in fences.
        """
        result = self.parser.parse(SAMPLE_STREAMING_CHAT_MD)

        guide_names = [entry["endpoint"] for entry in result["toc"]["Guide"]]
        self.assertEqual(
            guide_names,
            [
                "Before you begin",
                "Demo",
                "stream_list_demo.py",
                "stream_list.proto",
                "Managing Connections for High-Load Streaming",
            ],
        )
        self.assertNotIn(
            "Initialize the gRPC channel and stub",
            result["endpoints"],
        )

        rpc = result["endpoints"]["V3DataLiveChatMessageService.StreamList"]
        self.assertEqual(rpc["package"], "youtube.api.v3")
        self.assertEqual(rpc["request"], "LiveChatMessageListRequest")
        self.assertEqual(rpc["response"], "LiveChatMessageListResponse")
        self.assertTrue(rpc["server_streaming"])
        self.assertTrue(any("nextPageToken" in note for note in rpc["reconnect_notes"]))

        snippet = result["endpoints"]["LiveChatMessageSnippet"]
        self.assertEqual(
            [f["name"] for f in snippet["fields"]],
            ["type", "live_chat_id", "display_message"],
        )
        enum_values = snippet["nested_messages"]["TypeWrapper"]["enums"]["Type"]
        self.assertEqual(
            enum_values,
            [
                {"name": "INVALID_TYPE", "number": 0},
                {"name": "TEXT_MESSAGE_EVENT", "number": 1},
                {"name": "SUPER_CHAT_EVENT", "number": 15},
            ],
        )


class YouTubeScopesParserTests(unittest.TestCase):
    """
    Tests for YouTubeScopesParser scopes table and OAuth endpoint extraction.
    """

    def setUp(self) -> None:
        """
        Create a fresh YouTubeScopesParser instance for each test.
        """
        self.parser = YouTubeScopesParser()

    def test_parse_scopes_and_oauth_endpoints(self) -> None:
        """
        Verify API scopes table rows and token, refresh, and revoke endpoints are
        populated in toc and endpoints.
        """
        result = self.parser.parse(SAMPLE_AUTHENTICATION_MD)

        self.assertEqual(
            [e["endpoint"] for e in result["toc"]["API scopes"]],
            [
                "https://www.googleapis.com/auth/youtube",
                "https://www.googleapis.com/auth/youtube.readonly",
                "https://www.googleapis.com/auth/youtube.force-ssl",
                "https://www.googleapis.com/auth/youtube.upload",
            ],
        )
        self.assertEqual(
            result["endpoints"]["https://www.googleapis.com/auth/youtube.readonly"],
            {
                "slug": "#api-scopes",
                "description": "View your YouTube account.",
            },
        )
        self.assertEqual(
            result["endpoints"]["OAuth Token"]["url"],
            "https://oauth2.googleapis.com/token",
        )
        self.assertEqual(
            result["endpoints"]["OAuth Refresh"]["grant_type"],
            "refresh_token",
        )
        self.assertEqual(
            result["endpoints"]["OAuth Revoke"]["url"],
            "https://oauth2.googleapis.com/revoke",
        )


class YouTubeGenericDocumentationParserTests(unittest.TestCase):
    """
    Tests for YouTubeGenericDocumentationParser on OAuth 2.0 and OIDC fixtures.
    """

    def setUp(self) -> None:
        """
        Create a fresh YouTubeGenericDocumentationParser instance for each test.
        """
        self.parser = YouTubeGenericDocumentationParser()

    def test_parse_web_server_ignores_python_comments_and_disambiguates_tabs(
        self,
    ) -> None:
        """
        Verify Python comments inside fenced code blocks are ignored and repeated
        subsection headings are disambiguated.
        """
        result = self.parser.parse(SAMPLE_WEB_SERVER_MD)

        self.assertNotIn(
            "Specify the scopes your application needs",
            result["endpoints"],
        )
        self.assertNotIn(
            "Do not treat this Python comment as a heading",
            result["endpoints"],
        )
        self.assertIn("Python", result["endpoints"])
        self.assertIn(
            "Step 2: Redirect to Google's OAuth 2.0 server - Python",
            result["endpoints"],
        )
        self.assertEqual(
            result["endpoints"]["Step 1: Set authorization parameters"]["slug"],
            "#step-1-set-authorization-parameters",
        )

    def test_parse_openid_connect_and_diff(self) -> None:
        """
        Verify OpenID Connect sections preserve explicit anchor slugs and diffing
        tracks section updates.
        """
        lhs = self.parser.parse(SAMPLE_OPENID_CONNECT_MD)
        self.assertEqual(
            lhs["endpoints"]["Obtaining user profile information"]["slug"],
            "#user-profile",
        )
        self.assertNotIn("Validate JWT signature and claims", lhs["endpoints"])

        rhs = self.parser.parse(
            SAMPLE_OPENID_CONNECT_MD.replace(
                "Register your redirect URI", "Register your HTTPS redirect URI"
            )
        )
        diff = self.parser.diff(lhs, rhs)
        self.assertIn("Setting up OAuth 2.0", diff["endpoints"])
        self.assertEqual(
            diff["endpoints"]["Setting up OAuth 2.0"]["body"]["_operation"],
            "insert",
        )


if __name__ == "__main__":
    unittest.main()
