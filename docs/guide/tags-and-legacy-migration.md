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

# Tags and Legacy Migration

Command responses, timers, overlay templates, and Action Block messages use StreamActions' structured `{tag}` AST syntax. Unlike naive string-substitution engines, the AST parser validates nesting, enforces argument typing, prevents recursion bombs, and evaluates tags safely without executing arbitrary code.

## `{tag}` AST Syntax Basics

- Tags are wrapped in curly braces: `{user}`, `{channel}`, `{counter:deaths}`.
- Arguments follow colons or the tag's documented parameter syntax and can nest cleanly inside other tags.
- Unknown tags are left safe rather than interpreted as executable code.
- Literal braces can be escaped when you need to display `{` or `}` directly in chat output.

Browse every registered built-in and plugin tag in the generated [Tags Catalog](../reference/generated/tags-catalog.md).

## Translating Legacy Bot Tags

When importing commands from legacy bots (such as PhantomBot, Nightbot, StreamElements, or Streamlabs Chatbot), the built-in **Legacy Tag Translator** converts common parenthesized or variable expressions into `{tag}` AST form automatically.

| Legacy Syntax Example | Translated StreamActions `{tag}` Form |
| --- | --- |
| `(sender)` / `$(user)` / `${user}` | `{user}` |
| `(touser)` / `$(touser)` / `${touser}` | `{touser}` |
| `(channelname)` / `$(channel)` / `${channel}` | `{channel}` |
| `(count)` / `$(count)` / `${count}` | `{count}` (paired with `BoundCounterName`) |
| `(game)` / `$(game)` / `${game}` | `{game}` |
| `(title)` / `$(title)` / `${title}` | `{title}` |
| `(uptime)` / `$(uptime)` / `${uptime}` | `{uptime}` |
| `(random)` / `$(random ...)` | `{random}` (with typed range or choice parameters) |

Always review translated commands inside the Migration Wizard preview before applying them, especially commands that call external APIs or mutate stored variables.

## Security Exclusions

For safety, the Legacy Tag Translator intentionally **refuses to auto-translate** legacy constructs that could expose secrets, perform unrestricted outbound requests, or run arbitrary code:

- **Inline JavaScript / eval tags:** Nightbot `$(eval ...)`, StreamElements `${eval ...}`, or arbitrary script snippets are flagged for manual rewrite in a sandboxed ClearScript V8 script (see [ClearScript JavaScript](../developers/clearscript-javascript.md)).
- **Raw URL fetch tags with embedded credentials:** Legacy `(customapi ...)` or `$(urlfetch ...)` expressions containing query-string tokens or private internal URLs are excluded. Move secrets into the workspace secret vault (`$secret.NAME`) and invoke them via SSRF-safe Action Blocks (`HttpRequest`) or scripts (`fetch()`).
- **Host file-system and shell-execution tags:** Tags that read arbitrary OS paths or spawn local processes are never imported. Virtual `.txt` files from legacy bots are imported into the workspace data store (`DataStoreEditor.razor`) instead.

For full per-bot import procedures, see [Bot Migration Guides](../migration/index.md).
