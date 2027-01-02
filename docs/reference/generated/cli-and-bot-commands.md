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
# Daemon CLI, IPC Commands, and Built-In Bot Commands

Generated deterministically from `IBuiltInCommandRegistry`, `DaemonCliParser`, and `DaemonCommandProcessor`.

## Built-In Chat Commands

| Command ID | Default `!bot` Sub-Command | Sub-Command Aliases | Optional Top-Level Triggers | Permission | Cooldowns (Global / User) | Description |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| `bot.8ball` | `!bot 8ball` | `8ball`, `eightball` | `!8ball` | `action.run_command` | 0s / 0s | Ask the Magic 8-Ball a yes/no question. |
| `bot.addquote` | `!bot addquote` | `addquote` | `!addquote` | `ui.quotes.manage` | 0s / 0s | Adds a new channel quote and captures the live game category. |
| `bot.adventure` | `!bot adventure` | `adventure`, `heist` | `!adventure` | `action.run_command` | 0s / 0s | Start or join a multiplayer chat adventure by wagering loyalty points. |
| `bot.alert` | `!bot alert` | `alert` | `!alert` | - | 0s / 0s | Controls overlay announcement queues, panic mute/pause, and held alert moderation. |
| `bot.bet` | `!bot bet` | `bet`, `betting`, `wager` | `!bet` | `action.run_command` | 0s / 0s | Place wagers or manage multi-option workspace betting pools. |
| `bot.command` | `!bot command` | `cmd`, `command` | - | `ui.commands.edit` | 0s / 0s | Manages custom chat commands for the workspace. |
| `bot.cup` | `!bot cup` | `cup` | `!cup` | - | 0s / 0s | Controls overlay physics cups such as clearing active tokens. |
| `bot.currentsong` | `!bot currentsong` | `currentsong` | `!currentsong` | `action.run_command` | 0s / 0s | Display the currently playing song. |
| `bot.delquote` | `!bot delquote` | `deletequote`, `delquote`, `removequote` | `!delquote` | `ui.quotes.manage` | 0s / 0s | Deletes a channel quote by number without renumbering remaining quotes. |
| `bot.editquote` | `!bot editquote` | `editquote` | `!editquote` | `ui.quotes.manage` | 0s / 0s | Updates the text of an existing channel quote by number. |
| `bot.filter` | `!bot filter` | `filter`, `filters` | `!filter` | `moderation.manage_filters` | 0s / 0s | Configures and tests automated chat moderation filters. |
| `bot.forgive` | `!bot forgive` | `forgive` | `!forgive` | `moderation.unban` | 0s / 0s | Clears accumulated moderation strikes for a user. |
| `bot.groupcmd` | `!bot groupcmd` | `groupcmd` | `!groupcmd` | `action.run_command` | 0s / 0s | Lists enabled custom commands belonging to a command group. |
| `bot.lockdown` | `!bot lockdown` | `lockdown` | `!lockdown` | `moderation.manage_filters` | 0s / 0s | Toggles emergency chat lockdown mode. |
| `bot.lurk` | `!bot lurk` | `lurk` | `!lurk` | `action.run_command` | 0s / 0s | Marks the invoking viewer as lurking in chat. |
| `bot.permit` | `!bot permit` | `permit` | `!permit` | `moderation.manage_filters` | 0s / 0s | Temporarily permits a user to bypass link and spam filters. |
| `bot.plugin` | `!bot plugin` | `plugin`, `plugins` | - | `feature.plugins` | 0s / 0s | Enables, disables, or inspects workspace plugins. |
| `bot.points` | `!bot points` | `points` | `!points` | `action.run_command` | 0s / 0s | View, transfer, or manage viewer loyalty points. |
| `bot.poll` | `!bot poll` | `poll`, `polls` | `!poll` | `action.run_command` | 0s / 0s | View results or manage multi-instance workspace polls. |
| `bot.queue` | `!bot queue` | `queue`, `queues` | `!queue` | `action.run_command` | 0s / 0s | Join, view, or manage multi-instance viewer queues. |
| `bot.quote` | `!bot quote` | `quote`, `quotes` | `!quote` | `action.run_command` | 0s / 0s | Displays a random, numbered, or searched quote, or manages quotes via !bot quote. |
| `bot.raffle` | `!bot raffle` | `giveaway`, `raffle`, `raffles` | `!giveaway`, `!raffle` | `action.run_command` | 0s / 0s | Enter, check status, draw winners, or manage multi-instance workspace raffles. |
| `bot.redeem` | `!bot redeem` | `redeem` | `!redeem` | `action.run_command` | 0s / 0s | Redeem a loyalty store reward. |
| `bot.roll` | `!bot roll` | `roll` | `!roll` | `action.run_command` | 0s / 0s | Roll two dice for a chance at a doubles bonus. |
| `bot.roulette` | `!bot roulette` | `roulette` | `!roulette` | `action.run_command` | 0s / 0s | Test your luck in roulette for survival points. |
| `bot.slot` | `!bot slot` | `slot`, `slots` | `!slot` | `action.run_command` | 0s / 0s | Spin the 3-reel slot machine for pair and jackpot payouts. |
| `bot.so` | `!bot so` | `shoutout`, `so` | `!shoutout`, `!so` | `action.trigger_alert` | 0s / 0s | Shouts out a target broadcaster in chat, sends a native platform shoutout, and optionally triggers a clip highlight. |
| `bot.songlist` | `!bot songlist` | `songlist` | `!songlist` | `action.run_command` | 0s / 0s | List upcoming songs in the stream media queue. |
| `bot.sr` | `!bot sr` | `songrequest`, `sr` | `!songrequest`, `!sr` | `action.run_command` | 0s / 0s | Request a YouTube song for the stream media queue. |
| `bot.ticket` | `!bot ticket` | `ticket`, `tickets` | `!ticket` | `action.run_command` | 0s / 0s | Purchase or claim entry tickets in the active primary raffle or a specified workspace raffle. |
| `bot.unlurk` | `!bot unlurk` | `unlurk` | `!unlurk` | `action.run_command` | 0s / 0s | Ends the invoking viewer's lurk and welcomes them back to chat. |
| `bot.user` | `!bot user` | `user` | - | `ui.loyalty.manage` | 0s / 0s | Merge cross-platform viewer profiles or erase viewer data. |
| `bot.vote` | `!bot vote` | `v`, `vote` | `!vote` | `action.run_command` | 0s / 0s | Cast a vote in the active primary poll or a specified workspace poll. |
| `bot.voteskip` | `!bot voteskip` | `voteskip` | `!voteskip` | `action.run_command` | 0s / 0s | Vote to skip the currently playing song. |
| `bot.wrongsong` | `!bot wrongsong` | `wrongsong` | `!wrongsong` | `action.run_command` | 0s / 0s | Remove your most recent unplayed song request from the queue. |
| `integrations.bluesky` | `!bot bluesky` | `bluesky` | `!bluesky` | - | 0s / 0s | Displays latest Bluesky activity and manages Bluesky handle links for repost rewards. |
| `integrations.mastodon` | `!bot mastodon` | `mastodon` | `!mastodon` | - | 0s / 0s | Displays latest Mastodon activity and manages Mastodon handle links for repost rewards. |
| `integrations.social` | `!bot social` | `social` | `!social` | - | 0s / 0s | Displays latest social posts, mentions, or reposts and manages viewer repost-reward handle links. |
| `integrations.threads` | `!bot threads` | `threads` | `!threads` | - | 0s / 0s | Displays latest Threads activity. |
| `youtube.marker` | `!bot marker` | `marker` | `!marker` | `action.youtube.chapters.create` | 0s / 0s | Creates a timestamped VOD chapter marker at the current stream elapsed time. |

## Daemon CLI Flags

| Flag | Value | Description |
| :-- | :-- | :-- |
| `--allow-unsigned-local-plugins[=true\|false]` | Boolean | Allows loading unsigned local plugins when permitted by policy. |
| `--auto-migrate[=true\|false]` | Boolean | Controls automatic application of pending core and plugin database migrations on startup (`Bootstrap:Database:AutoMigrate`). |
| `--backplane-url <url>` | URL | Configures the remote SignalR cluster backplane hub URL. |
| `--backup-dir <path>` | Directory path | Overrides the backup archive directory. |
| `--bootstrap-log-level <level>` | `Trace`..`Critical` | Overrides the minimum startup bootstrap log level. |
| `--cluster-shared-secret <secret>` | String | Sets the shared secret authenticating cluster event-bus traffic. |
| `--config-dir <path>` | Directory path | Overrides the bootstrap configuration directory. |
| `--data-dir <path>` | Directory path | Overrides the persistent data directory. |
| `--disable-external-plugins[=true\|false]` | Boolean | Disables loading startup external `.saplugin` assemblies. |
| `--drain-timeout-seconds <int>` | Integer | Sets graceful shutdown drain timeout in seconds. |
| `--expose-metrics[=true\|false]` | Boolean | Controls exposure of the cluster Prometheus metrics endpoint. |
| `--generate-docs [outputDir]` | Optional path (`docs/reference/generated`) | Generates all deterministic reference catalogs, `streamactions.d.ts`, and `openapi.json` offline before database or Kestrel startup. |
| `--healthcheck` | Boolean flag | Runs a lightweight loopback HTTP `/healthz` probe and exits with `0` or `1`. |
| `--host-cluster-hub[=true\|false]` | Boolean | Hosts the SignalR cluster event-bus hub on this node. |
| `--host-web[=true\|false]` | Boolean | Enables hosting the web panel frontend on this node. |
| `--hub-peer-url <url>` | URL | Sets this hub node's advertised peer URL. |
| `--lease-duration-seconds <int>` | Integer | Sets cluster shard lease duration in seconds. |
| `--lease-renew-seconds <int>` | Integer | Sets cluster shard lease renewal interval in seconds. |
| `--log-dir <path>` | Directory path | Overrides the structured log directory. |
| `--media-storage-access-key-id <id>` | String | Sets the S3-compatible access key identifier. |
| `--media-storage-bucket <name>` | String | Sets the target S3-compatible bucket name. |
| `--media-storage-endpoint <url>` | URL | Sets the S3-compatible object storage endpoint URL. |
| `--media-storage-force-path-style[=true\|false]` | Boolean | Enables path-style S3 addressing for compatible endpoints. |
| `--media-storage-key-prefix <prefix>` | String | Sets an optional key prefix inside the object storage bucket. |
| `--media-storage-provider <value>` | `local` \| `s3` | Selects the overlay media and backup blob storage provider. |
| `--media-storage-region <region>` | String | Sets the S3-compatible region identifier. |
| `--media-storage-secret-access-key <secret>` | String | Sets the S3-compatible secret access key. |
| `--migrate-only` | Boolean flag | Applies pending core and plugin database migrations and exits with `0` without starting Kestrel or hosted services. |
| `--mode <value>` | `all` \| `source` \| `sink` \| `web` \| `hub` | Selects the daemon node role for single-node or distributed cluster deployments. |
| `--no-web` | Boolean flag | Disables the Blazor UI and SignalR hubs while keeping health check probes active. |
| `--peer-hub-urls <urls>` | Comma-separated URLs | Sets peer hub URLs for multi-hub mesh discovery. |
| `--plugin-signature-policy <value>` | `PreferPqcWithFallback` \| `RequirePqc` | Sets the cryptographic signature policy enforced for external plugins. |
| `--plugins-dir <path>` | Directory path | Overrides the external plugins directory. |
| `--sentry-opt-in` | Boolean flag | Enables upstream Sentry error reporting opt-in (`Bootstrap:Sentry:Enabled=true`). |
| `--shard-id <int>` | Integer | Sets this node's zero-based shard identifier. |
| `--sharding-mode <value>` | `dynamic` \| `static` | Selects dynamic lease or static shard assignment. |
| `--total-shards <int>` | Integer | Sets the total shard count for distributed partitioning. |
| `--trusted-cluster-certs <thumbprints>` | Comma-separated thumbprints | Configures trusted peer certificate thumbprints for cluster mTLS. |
| `--verify-no-changes` | Boolean flag | Compares generated documentation byte-for-byte against files on disk and exits `1` on drift without overwriting. |
| `--virtual-buckets <int>` | Integer | Sets the consistent-hash virtual bucket count. |
| `exec <command...>` | Subcommand | Sends an administrative command to the running daemon over local IPC. |

## Daemon IPC `exec` Commands

| Command | Description |
| :-- | :-- |
| `backup` | Triggers an on-demand database backup and prints the resulting archive path. |
| `backup-root-key <output-path> [passphrase]` | Exports the DPAPI Data Protection root key to a passphrase-encrypted `.sarootkey` file (reads `STREAMACTIONS_ROOTKEY_PASSPHRASE` when passphrase is omitted). |
| `bootstrap-token` | Issues or reuses the active 5-minute single-use console bootstrap token. |
| `help` | Displays the summary of available local IPC commands. |
| `lift-lockout <username>` | Clears persisted account lockout counters for the panel user while preserving MFA credentials. |
| `restore-root-key <input-path> [passphrase]` | Restores a passphrase-protected `.sarootkey` backup into the host Data Protection key store (reads `STREAMACTIONS_ROOTKEY_PASSPHRASE` when passphrase is omitted). |
| `rotate-root-key` | Generates a new Data Protection root key and re-encrypts persisted key-ring XML entries without downtime. |
| `status` | Reports daemon mode, shard assignment, database connectivity, and loaded plugin count. |
| `unlock-user <username>` | Clears all MFA credentials and active lockout counters for the panel user to restore access. |
