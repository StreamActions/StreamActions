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

# ClearScript JavaScript

StreamActions executes user scripts inside sandboxed **ClearScript V8 per-script isolates**, giving you modern JavaScript automation without exposing the host OS, filesystem, database, or raw secrets.

Browse the searchable [ClearScript JavaScript API Reference](../reference/generated/clearscript-api.md), or download the raw TypeScript declarations at [`streamactions.d.ts`](../reference/generated/streamactions.d.ts) for editor autocomplete and type checking.

## Per-Script Isolate Sandbox Limits

Each script runs in its own isolated V8 runtime with strict safety guardrails:

- **No host OS or filesystem access:** Node.js APIs (`fs`, `child_process`, `net`, `process`) are absent.
- **CPU and wall-clock timeouts:** Infinite loops and runaway promises are terminated cleanly without stalling chat or other scripts.
- **Heap and payload bounds:** Memory consumption, log output, HTTP response sizes, and key-value entry sizes are capped per isolate and per workspace.
- **Per-workspace isolation:** One workspace's script cannot read another workspace's globals, event listeners, secrets, or key-value entries.

## The `$` Root Namespace

All host capabilities are exposed through the global `$` namespace (documented in the [ClearScript JavaScript API Reference](../reference/generated/clearscript-api.md) and [`streamactions.d.ts`](../reference/generated/streamactions.d.ts)):

- **Messaging and events:** Subscribe to normalized platform events with `$.on(...)` and bind script lifecycle or command handlers with `$.bind(...)`.
- **Chat and command context:** Read caller metadata, workspace identifiers, and evaluated `{tag}` helpers.
- **Logging:** Emit structured diagnostic messages to the workspace script log.

```javascript
$.on("chat.message", (event, context) => {
  if (event.message.toLowerCase() === "!ping") {
    context.chat.reply("Pong!");
  }
});
```

## Persistent State with `context.kv`

Use `context.kv` to persist lightweight JSON-serializable state across invocations without touching host files:

```javascript
$.bind("command.streak", async (event, context) => {
  const current = (await context.kv.get("streak")) ?? 0;
  const next = current + 1;
  await context.kv.set("streak", next);
  context.chat.reply(`Current streak: ${next}`);
});
```

Keep keys concise and scoped cleanly (for example, `streak:current` or `greeted:${event.userId}`).

## SSRF-Safe `fetch()` and `$secret.NAME`

Outbound HTTP requests use the host-mediated, SSRF-safe `fetch()` bridge:

- Private, loopback, link-local, and cloud-metadata IP ranges are blocked after DNS resolution.
- Redirects are re-validated at each hop against the same allow/deny policy.
- Secrets are injected strictly by placeholder reference (`$secret.NAME`) inside headers or authorized fields so raw tokens never appear in script source code, exports, or error logs.

```javascript
const response = await fetch("https://api.example.com/v1/status", {
  method: "GET",
  headers: {
    "Authorization": "Bearer $secret.EXAMPLE_API_TOKEN"
  }
});

if (response.ok) {
  const data = await response.json();
  context.log.info(`Upstream status: ${data.state}`);
}
```

## Modular Scripts with `require()`

Organize shared helpers inside the workspace virtual script filesystem (VFS) and import them with `require()`:

```javascript
const { formatDuration } = require("./helpers/time.js");
```

Module resolution is strictly confined to the workspace script VFS and rejects path-traversal segments (`..`) or external URLs.

## Event-Bound `$.bind` and `$.on`

- Use **`$.on(eventName, handler)`** to react to streaming events (chat messages, follows, subscriptions, raids, tips, or custom triggers).
- Use **`$.bind(bindingKey, handler)`** to register named command, timer, or Action Block script entrypoints managed cleanly during script reloads and shutdown.

StreamActions automatically unregisters previous bindings when a script is reloaded or stopped, preventing duplicate handlers.

## Script Licensing

User-authored JavaScript scripts (as well as templates, commands, and Action Block configurations) are user inputs processed by the StreamActions runtime. They are not derivative works of StreamActions and are not subject to StreamActions' AGPLv3 copyleft solely by virtue of being authored for, stored in, or executed by StreamActions. See [LICENSE](https://github.com/StreamActions/StreamActions/blob/main/LICENSE) for the full terms.
