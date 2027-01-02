<!--
/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

# Action Blocks

Action Blocks provide a visual workflow engine for reacting to chat commands, platform events, Channel Point redemptions, alerts, timers, webhooks, and Stream Deck triggers without writing code.

See the generated [Action Blocks Catalog](../reference/generated/action-blocks.md) for every built-in and plugin-contributed block, input schema, and output variable.

## Profiles and Tasks

Action Blocks are organized into two layers:

- **Profiles:** Group related automation workflows and bind them to trigger events (for example, *Stream Alerts*, *Channel Points*, or *Raid Automations*). You can enable, disable, or reorder entire profiles without deleting individual rules.
- **Tasks:** Ordered sequences of Action Blocks executed when a profile's trigger fires. Tasks execute within bounded concurrency and timeout limits so a slow external API cannot stall chat handling.

## Core Control-Flow and Integration Blocks

| Block | Purpose |
| --- | --- |
| `If/Else` | Branches execution based on comparisons, role checks, event properties, or task variables. |
| `Delay` | Waits a configured duration before running the next block (useful for staging shoutouts, scene resets, or temporary filters). |
| `SetVariable` | Stores or transforms a scoped value for later blocks in the same task. |
| `SendChatMessage` | Sends a `{tag}`-evaluated message through the workspace's bot account to one or more connected platforms. |
| `ObsWebSocket` | Controls OBS Studio scenes, source visibility, audio mute states, and filters over an authenticated WebSocket connection. |
| `HttpRequest` | Sends SSRF-safe outbound HTTP requests using `$secret.NAME` headers or tokens without exposing secrets in task definitions. |

## Recipes

### Walk-On Themes

Greet returning VIPs, moderators, or regulars with a custom sound or overlay alert the first time they speak each stream:

1. Create a profile triggered on **First Chat Message per Session** (or chat message gated by a session flag).
2. Add an `If/Else` block checking the chatter's username or role.
3. Play the assigned Media VFS audio clip or dispatch an overlay alert, optionally followed by `SendChatMessage` with a personalized greeting.

### Raid Auto-Shoutout and Clip Player

Celebrate incoming raids automatically:

1. Trigger on the platform **Raid Received** event.
2. Add a `SetVariable` block capturing the raider's display name and viewer count.
3. Use `If/Else` to require a minimum viewer count if desired.
4. Send a shoutout via `SendChatMessage` (and platform shoutout block if enabled).
5. Trigger the raid overlay clip player, wait with `Delay` (for example, `15s`), and hide the clip source via `ObsWebSocket` or overlay completion event.

### Channel Point Auto-Refunds

Protect against failed redemptions when an external service is offline or a game scene is unavailable:

1. Trigger on **Channel Point Redemption Created**.
2. Run your downstream action (for example, `ObsWebSocket` or `HttpRequest`) and check its success variable with `If/Else`.
3. On success, mark the redemption **Fulfilled**; on failure, invoke the platform **Cancel/Refund Redemption** block and notify chat with `SendChatMessage`.

### Loyalty Store Soundboard

Let viewers spend channel loyalty points to trigger curated soundboard cues:

1. Configure a loyalty store item or command cost linked to an Action Block profile.
2. Gate execution with cooldowns and the Moderator Panic Bar mute state.
3. Dispatch the selected audio cue from the Media VFS to your Alert/TTS Queue overlay so clips never overlap chaotically.
