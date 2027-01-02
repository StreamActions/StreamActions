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

# Bot Migration Guides

StreamActions includes a guided **Migration Wizard** (`MigrationWizard.razor`) and chat-based migration helpers so you can move existing commands, counters, quotes, loyalty balances, and virtual text files without starting over from scratch.

## How the Migration Wizard Works

1. **Take a backup first:** Export your current bot's database or JSON/archive export and keep an untouched copy offline.
2. **Choose your source bot:** Open **Migration** (`MigrationWizard.razor`) in your workspace and select PhantomBot, Nightbot, StreamElements, Streamlabs Chatbot, Firebot, Streamer.bot, or Mix It Up.
3. **Upload and inspect preview:** StreamActions parses the upload in memory, translates compatible expressions via the [Legacy Tag Translator](../guide/tags-and-legacy-migration.md), and flags:
   - Exact conflicts with existing commands or counters.
   - Tokens or secrets moved to `$secret.NAME` placeholders.
   - Unsupported inline JavaScript, unsafe URL fetches, or OS-level script actions excluded for security.
4. **Apply the import:** Choose skip, overwrite, or rename handling per item and commit the batch.
5. **Test in chat:** Verify high-traffic commands, counters, and permissions before shutting down your previous bot.

## Slash-Command Migration

If your existing community is used to Discord slash commands or structured `!bot` command trees, run the post-import sync in the Discord plugin settings to register enabled workspace commands as Discord slash commands automatically. Review every command's permission tier before enabling global guild sync.

## Supported Source Guides

- [Migrating from PhantomBot](phantombot.md)
- [Migrating from Nightbot, StreamElements, Streamlabs, Firebot, Streamer.bot, and Mix It Up](other-bots.md)
