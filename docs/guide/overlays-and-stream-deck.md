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

# Overlays and Stream Deck

The **Stream Overlays Studio** lets you build live Browser Source scenes, alert queues, TTS playback, and media widgets backed by scoped Verifier Tokens and real-time SignalR updates.

## Scoped Verifier Tokens

Never embed a broadcaster session cookie or administrator API key in an OBS Browser Source URL or Stream Deck button. Create a dedicated Verifier Token with the narrowest scope required:

| Scope | Purpose |
| --- | --- |
| `overlay:view` | Authenticates a Browser Source renderer against SignalR `OverlayHub`. Bind it to a specific `OverlayId` so a leaked source URL cannot view other overlays in the workspace. |
| `api:triggers:invoke` | Lets external hardware or software (such as Stream Deck, Bitfocus Companion, or local scripts) fire authorized Action Block triggers. |
| `api:overlays:cup:drop` | Allows dropping items into the physics/cup overlay endpoint without granting general overlay or trigger access. |
| `api:commands:read` | Read-only command metadata access for companion apps. |
| `api:queues:write` | Enqueues items into workspace queues. |
| `api:timers:trigger` | Fires workspace timers on demand. |

Tokens are displayed only once at creation and can be revoked instantly from workspace settings.

## Fragment Browser Source URLs

Browser Source overlays authenticate using a **URL fragment** rather than a query string:

```text
https://streamactions.example.com/overlay/{overlayId}#token={secret}
```

Why fragments matter: browsers never transmit the `#token=...` fragment in HTTP `GET` requests, so your token stays out of reverse-proxy access logs, CDN logs, and `Referer` headers. The overlay JavaScript reads the fragment locally and sends it over WebSocket when calling `JoinOverlayAsync` on `OverlayHub`.

Treat the full URL as a secret and avoid showing Browser Source URLs on stream.

## Media VFS

Upload audio clips, images, GIFs, and short WebM/MP4 alerts into the workspace **Media VFS** instead of scattering local file paths across machines:

- Works identically whether OBS runs on the same PC, a dedicated streaming PC, or a remote host.
- Supports local disk or S3-compatible object storage backends configured by your root administrator.
- Validates MIME types and enforces upload quotas per workspace.

## Paired AST Styling Tags and Scoped Custom CSS

Overlay text templates support paired `{tag}` AST styling blocks for inline highlights, animations, and semantic formatting without permitting raw unsafe HTML injection.

When you need custom visual polish, attach **scoped custom CSS** to the overlay widget. Custom rules are scoped to the overlay container so a theme tweak on an alert box cannot break unrelated widgets or studio controls.

## Alert/TTS Queue and Moderator Panic Bar

All visual alerts, soundboard clips, and text-to-speech messages flow through the ordered **Alert/TTS Queue** so overlapping events play cleanly one after another.

The **Moderator Panic Bar** gives broadcasters and trusted moderators instant live controls during stream:

- **Skip** the currently playing alert or TTS item.
- **Mute / Pause** queue playback immediately (ideal during raids, DMCA risks, or follow-bot bursts).
- **Clear** pending queued items before they reach the broadcast.

## Stream Deck Bindings

Connect Elgato Stream Deck or compatible macro pads via HTTP requests authenticated with an `api:triggers:invoke` Verifier Token:

1. Create a Verifier Token scoped solely to `api:triggers:invoke`.
2. Create an Action Block profile triggered by an external trigger ID.
3. Configure your Stream Deck button to send an authenticated `POST` request with `Authorization: Bearer <token>` to the workspace trigger endpoint.
4. Test the trigger in the studio before going live; rotate the token if you ever export or share your Stream Deck profile.
