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

# Quick Start

This guide walks you from a fresh StreamActions installation to your first connected channel, bot account, and working chat command.

## 1. Retrieve the First-Run Console Bootstrap Token

On first launch, StreamActions does not ship with a default password. Instead, the daemon prints a single-use **Console Bootstrap Token** to its console output and logs.

- **Foreground / Docker:** Inspect container logs with `docker logs streamactions`.
- **Running daemon (IPC):** Request or inspect the active token with:

  ```bash
  StreamActions.Daemon exec bootstrap-token
  ```

Keep this token private. Anyone with the unused bootstrap token can claim the initial root administrator account during first-run setup.

## 2. Complete the Blazor Setup Wizard

Open your StreamActions web URL in a browser (for example, `http://localhost:8080` on a local installation). The Blazor Setup Wizard guides you through:

1. **Bootstrap verification:** Paste the Console Bootstrap Token.
2. **Root administrator account:** Create your primary admin username and password, then optionally enroll a passkey or TOTP authenticator app.
3. **Database and workspace initialization:** Confirm the active database provider and create your first channel workspace.
4. **OAuth app credentials:** Enter platform OAuth client details for Twitch, YouTube Live, or Discord if you want to connect accounts immediately (you can also finish this later under workspace settings).

After setup finishes, the bootstrap token is invalidated and cannot be reused.

## 3. Connect Broadcaster and Bot Accounts

StreamActions keeps **Broadcaster** and **Bot** credentials isolated for every platform:

- **Broadcaster account:** Authorizes channel-owner events, Channel Point redemptions, polls, predictions, VOD chapters, and moderation scopes that platforms only grant to the broadcaster.
- **Bot account:** Sends automated chat replies, announcements, shoutouts, and command responses under a dedicated chat identity.

You can use the same account for both roles during testing, or link a dedicated bot account so chat messages clearly come from your bot. Never reuse a broadcaster token on a public overlay or external trigger; use scoped Verifier Tokens instead (see [Overlays and Stream Deck](overlays-and-stream-deck.md)).

## 4. Verify Your First Command

1. Navigate to **Commands** (`Commands.razor`) in your workspace.
2. Run a built-in check in chat such as `!bot` or create a custom `!hello` command returning `Hello, {user}!`.
3. Send the command in your connected chat and confirm the bot responds.

## Next Steps

- Configure reusable commands, aliases, and counters in [Commands and Counters](commands-and-counters.md).
- Build dynamic replies with `{tag}` syntax in [Tags and Legacy Migration](tags-and-legacy-migration.md).
- Automate alerts, OBS scenes, and rewards in [Action Blocks](action-blocks.md).
- Enable chat protection in [Moderation and Safety](moderation-and-safety.md).
