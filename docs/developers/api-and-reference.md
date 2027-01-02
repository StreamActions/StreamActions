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

# API and Reference

StreamActions publishes generated reference catalogs, machine-readable contracts, and C# XMLDoc API documentation directly from source metadata so documentation stays synchronized with releases.

## Generated Reference Catalogs

- [Tags Catalog](../reference/generated/tags-catalog.md) — every built-in and plugin `{tag}` handler, parameters, and examples.
- [Action Blocks Catalog](../reference/generated/action-blocks.md) — every Action Block type, input schema, and output variables.
- [Permissions Catalog](../reference/generated/permissions-catalog.md) — two-tier SMF-style permission nodes, built-in designations, and global feature gates.
- [CLI and Bot Commands](../reference/generated/cli-and-bot-commands.md) — daemon CLI flags, IPC `exec` commands, and in-chat `!bot` subcommands.
- [ClearScript JavaScript API](../reference/generated/clearscript-api.md) — global runtime objects, host proxy interfaces, and reflected platform API declarations.
- [HTTP and Webhook API (OpenAPI 3.1)](../reference/generated/openapi.md) — HTTP, webhook, and management endpoints rendered from the OpenAPI 3.1 specification.

## Machine-Readable Contracts

- **OpenAPI 3.1 specification:** [`openapi.json`](../reference/generated/openapi.json) ([web reference](../reference/generated/openapi.md))
- **ClearScript TypeScript declarations:** [`streamactions.d.ts`](../reference/generated/streamactions.d.ts) ([web reference](../reference/generated/clearscript-api.md))
- **Tags catalog JSON:** [`tags-catalog.json`](../reference/generated/tags-catalog.json) ([web reference](../reference/generated/tags-catalog.md))
- **Action Blocks catalog JSON:** [`action-blocks.json`](../reference/generated/action-blocks.json) ([web reference](../reference/generated/action-blocks.md))
- **Permissions catalog JSON:** [`permissions-catalog.json`](../reference/generated/permissions-catalog.json) ([web reference](../reference/generated/permissions-catalog.md))

## C# SDK API Reference

DocFX extracts XMLDoc metadata from the public SDK and platform client libraries into `docs/reference/api/`:

- `StreamActions.Abstractions`
- `StreamActions.Web.Abstractions`
- `StreamActions.Common`
- `StreamActions.Twitch`
- `StreamActions.YouTube`
- `StreamActions.Discord`
- `StreamActions.Integrations`

## Regenerating Documentation Artifacts

1. Generate catalogs, OpenAPI 3.1 JSON, and `streamactions.d.ts` from the daemon:

   ```bash
   dotnet run --project StreamActions.Daemon -- --generate-docs ./docs/reference/generated
   ```

2. Build the standard Release documentation site:

   ```bash
   docfx docs/docfx.json
   ```

3. Build the **Canary (`main`)** site with the unreleased-branch banner and `<meta name="robots" content="noindex, nofollow">`:

   ```bash
   docfx docs/docfx.json -t default,modern,templates/streamactions,templates/canary-overlay
   ```

4. Serve locally with `docfx docs/docfx.json --serve` and inspect the version switcher and links before opening a pull request.
