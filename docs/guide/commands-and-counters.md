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

# Commands and Counters

StreamActions lets you manage chat commands, shared-state aliases, cooldowns, permissions, and persistent counters from both the web panel (`Commands.razor`) and in-chat `!bot` subcommands.

## Managing Commands in the Web Panel and Chat

In **Commands** (`Commands.razor`), each command defines:

- **Trigger name:** The command keyword without or with your workspace prefix (default `!`).
- **Response template:** A message evaluated by the `{tag}` AST engine (see [Tags and Legacy Migration](tags-and-legacy-migration.md)).
- **Aliases:** Alternate triggers that share the same underlying command definition.
- **Required permission:** Controls who can invoke the command (everyone, regular, VIP, subscriber, moderator, or broadcaster).
- **Cooldowns:** Separate global and per-user cooldown timers to prevent spam.
- **Cost / loyalty points:** Optional point cost charged on successful invocation.
- **Counter binding:** Optional link to a named workspace counter (`BoundCounterName`).

Moderators and broadcasters can also manage commands directly in chat with `!bot command` (for example, adding, editing, toggling, binding a counter, setting cooldowns, or removing a command). See the generated [CLI and Bot Commands](../reference/generated/cli-and-bot-commands.md) catalog for the complete subcommand reference.

## Shared-State Aliases

When you create an alias pointing to an existing command, the alias shares the primary command's state:

- Editing the primary response immediately updates every alias.
- Cooldowns and usage counts apply uniformly so chatters cannot bypass cooldowns by alternating between aliases.
- Counter bindings stay synchronized across the primary trigger and every alias.

## Custom-Named and Game-Scoped Counters

Workspace counters track arbitrary numeric values such as deaths, wins, hugs, coffee cups, or boss attempts. Instead of creating hard-coded counter types, bind any command to a custom name via `BoundCounterName`.

### Counter Behavior Options

| Property | Values / Meaning |
| --- | --- |
| `BoundCounterName` | Name of the workspace counter (for example, `deaths`, `wins`, or `bonk`). |
| `CounterUsageBehavior` | Controls what happens when the command runs with no mutating arguments. Use `IncrementOnUse` to auto-increment on every invocation, or `ReadOnly` to report the current value without changing it (authorized editors can still pass `+`, `-`, or `reset`). |
| Scope Mode | `Global` shares one counter across the entire workspace. `PerGame` isolates separate totals per active game or category automatically. |

### Common Counter Patterns

- **Auto-incrementing gag command:** Create `!bonk` bound to `BoundCounterName = "bonk"` with `CounterUsageBehavior = IncrementOnUse` and `Global` scope. Each `!bonk` raises the counter by 1 and prints the new total.
- **Read-only death counter with mod updates:** Create `!deaths` bound to `BoundCounterName = "deaths"` with `CounterUsageBehavior = ReadOnly` and `PerGame` scope. Viewers see the current game's death count while moderators run `!deaths +`, `!deaths -`, or `!deaths reset`.
- **Multiple commands sharing one counter:** Bind `!RIP` and `!deaths` to the same `BoundCounterName` so both read and update the same total.

For exact tag syntax inside command responses (such as displaying a counter value or evaluating conditional text), see [Tags and Legacy Migration](tags-and-legacy-migration.md) and the [Tags Catalog](../reference/generated/tags-catalog.md).
