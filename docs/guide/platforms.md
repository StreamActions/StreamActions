<!--
/*
 * This file is part of StreamActions.
 * Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */
-->

# Platforms and Integrations

StreamActions ships with first-party platform plugins for Twitch, YouTube Live, Discord, and external creator services. Enable only the modules you need per workspace.

## Twitch

The Twitch plugin connects via Helix REST API, EventSub WebSockets/webhooks, and OAuth:

- **EventSub events:** Follows, subscriptions, gifted subs, cheers, raids, hype trains, shoutouts, and moderation updates.
- **Channel Points and Redemptions:** Map custom rewards to Action Blocks, auto-fulfill successful runs, or auto-refund on failure.
- **Polls and Predictions:** Create, lock, resolve, or cancel polls and predictions from the panel or automated triggers.
- **Simulcast support:** Route shared commands and chat responses alongside YouTube Live or Discord while preserving Twitch-specific event triggers and reply targets.

## YouTube Live

The YouTube Live plugin integrates YouTube Data API v3, Live Streaming API, OAuth, and gRPC live chat streaming:

- **Google Cloud OAuth (`RequireStreamerOAuthApp`):** Because Google API quota belongs to each Cloud project, self-hosted multi-tenant instances can enable `RequireStreamerOAuthApp` so every workspace brings its own Google Cloud OAuth client ID and secret (including public PKCE clients without a client secret where appropriate).
- **gRPC `StreamList` live chat:** Streams live chat messages in real time over `LiveChatMessages.StreamList`, reducing polling latency and conserving quota units compared with repeated HTTP list polling.
- **Super Chats and Memberships:** Fires normalized event payloads for Super Chats, Super Stickers, channel memberships, and milestone chats inside Action Blocks and overlays.
- **VOD Chapters (`!marker`):** Moderators or broadcasters run `!marker <label>` during a broadcast to record timestamped chapter markers for post-stream VOD summaries and editing.

## Discord

The Discord plugin supports two operating modes:

| Mode | Best For |
| --- | --- |
| **Primary Standalone** | Communities running StreamActions primarily as a Discord server bot, moderation hub, and automation host without linking a livestream channel first. |
| **Workspace Addon** | Streamers attaching a Discord guild to an existing Twitch or YouTube Live workspace for announcements, role sync, and chat relay. |

Key Discord capabilities include:

- **Slash commands:** Automatically syncs enabled workspace commands as Discord slash commands.
- **Role Sync:** Mirrors Twitch/YouTube subscriber, VIP, or supporter tiers to Discord roles using least-privilege role hierarchy checks.
- **Live Announcements:** Posts customizable go-live notifications with game, title, and stream preview metadata, updating or cleaning up messages when the stream ends.
- **Moderation, AutoMod, and Audit Log:** Surfaces Discord moderation actions, bounded message caches, filtered chat relay, role panels, and content feed posters.

## External Integrations

The external integrations plugin provides modular per-provider toggles, constant-time verified webhook ingress (`/webhooks/{pluginId}`), `{tag}` handlers, and Action Block events across:

- **Tips and memberships:** Streamlabs, StreamElements, Ko-fi, TipeeeStream, Patreon, and Buy Me a Coffee.
- **Commerce and wishlists:** Fourthwall and Throne.
- **Charity fundraising:** Tiltify, DonorDrive, JustGiving, and Streamlabs Charity.
- **Social media:** Mastodon, Bluesky, and Threads (shared posting, polling, and repost-reward services).

Store every webhook signing secret and API token in the encrypted workspace secret vault rather than pasting them into command templates or scripts.
