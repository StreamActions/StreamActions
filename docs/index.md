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

# StreamActions Documentation

StreamActions is a self-hosted, multi-platform streaming automation daemon, web control panel, overlay studio, and plugin host built on .NET 10 and Blazor Server.

Use the version switcher in the top navigation bar to move between the **Latest Release** (`/`) and **Canary (`main`)** (`/canary/`) documentation channels.

## Choose Your Path

| Section | Audience | What You Will Find |
| --- | --- | --- |
| [Streamer and Moderator Guide](guide/quick-start.md) | Streamers, channel editors, and moderators | First-run setup, commands, counters, `{tag}` templates, visual Action Blocks, safety shields, Browser Source overlays, Stream Deck triggers, and Twitch, YouTube Live, Discord, and external integrations |
| [Bot Migration Guides](migration/index.md) | Channels moving from another bot | Importing PhantomBot, Nightbot, StreamElements, Streamlabs Chatbot, Firebot, Streamer.bot, and Mix It Up data with the Migration Wizard and slash-command tools |
| [Self-Hoster, Docker, and Root Admin Guide](deployment/installation.md) | Server operators and root administrators | Single-container SQLite, PostgreSQL, MySQL, MariaDB, SQL Server, distributed `Source`/`Sink`/`Web`/`Hub` clusters, reverse proxies, hybrid post-quantum TLS 1.3, OIDC, passkeys, backups, and Data Protection root keys |
| [Scripting, Plugin SDK, and Contributor Reference](developers/clearscript-javascript.md) | Script authors, plugin developers, and contributors | Sandboxed ClearScript V8 JavaScript, `StreamActions.Abstractions` and `StreamActions.Web.Abstractions`, `streamactions-plugin` signing and repository hosting, OpenAPI 3.1, and generated catalogs |

## Quick Links

- **First run:** [Quick Start](guide/quick-start.md)
- **Generated catalogs:** [Tags Catalog](reference/generated/tags-catalog.md) | [Action Blocks](reference/generated/action-blocks.md) | [Permissions Catalog](reference/generated/permissions-catalog.md) | [CLI and Bot Commands](reference/generated/cli-and-bot-commands.md)
- **Machine-readable contracts:** [API and Reference](developers/api-and-reference.md)
- **Docker Compose examples:** [SQLite](deployment/examples/docker-compose.sqlite.yml) | [PostgreSQL](deployment/examples/docker-compose.postgres.yml) | [Distributed](deployment/examples/docker-compose.distributed.yml)
