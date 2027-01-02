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

# Migrating from Other Bots

In addition to PhantomBot, `MigrationWizard.razor` supports importing exports from six widely used streaming bots. In every case, run the wizard preview first to review translated `{tag}` expressions, counter bindings, and security exclusions before committing changes.

## Supported Bots and Export Formats

| Source Bot | Accepted Export | Notes |
| --- | --- | --- |
| **Nightbot** | JSON / CSV command and timer export | Converts standard `$(user)`, `$(touser)`, `$(count)`, `$(game)`, `$(uptime)`, and `$(channel)` expressions. Flags `$(eval ...)` and unverified `$(urlfetch ...)` calls for manual conversion to ClearScript V8 or Action Blocks. |
| **StreamElements** | JSON commands, timers, quotes, and loyalty export | Translates `${user}`, `${touser}`, `${count}`, `${game}`, and `${title}` tags. Commands with embedded custom API secrets should be moved into `$secret.NAME`. |
| **Streamlabs Chatbot** | `.acomg` archive / exported command JSON | Imports commands, aliases, quotes, cooldowns, and point costs while stripping embedded local file paths and unsafe script calls. |
| **Firebot** | Exported JSON command, counter, and quote sets | Maps compatible effects to Action Block skeletons and binds numeric counters to `WorkspaceCounters`. Review complex multi-effect stacks in the Action Blocks editor after import. |
| **Streamer.bot** | Export strings (`SBAE...`) | Decodes `SBAE...` import payloads, maps commands and common sub-actions to StreamActions Action Blocks, and flags Windows-specific local process or C# sub-actions for manual replacement. |
| **Mix It Up** | `.miu` export files | Imports commands, cooldowns, and compatible counter/chat actions. Review OS-specific executable or desktop audio actions and upload shared audio clips to the Media VFS. |

## Post-Import Review Checklist

- **Counters:** Confirm auto-incrementing commands use `CounterUsageBehavior = IncrementOnUse` and read-only lookups use `ReadOnly` with the intended `Global` or `PerGame` scope.
- **Secrets:** Verify zero API keys or bearer tokens remain inside plain-text response templates; move them into `$secret.NAME`.
- **External requests:** Replace skipped URL-fetch tags with SSRF-safe `HttpRequest` Action Blocks or ClearScript `fetch()` scripts.
- **Media paths:** Upload referenced local sounds or GIFs into the workspace Media VFS so overlays work across hosts.
- **Permissions:** Double-check moderator, VIP, subscriber, and broadcaster restrictions before enabling commands in live chat.
