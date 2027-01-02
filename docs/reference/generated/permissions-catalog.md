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
# Permissions Catalog Reference

Generated deterministically from `IPermissionRegistry` registrations across core and first-party plugins. Download the machine-readable catalog at [permissions-catalog.json](permissions-catalog.json).

| Category | Key | Display Name | Globally Gated | Restricted | Default State | Default Designations | Description |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| Actions | `action.discord.add_role` | Discord: Add Member Role | No | No | Inherit | Broadcaster, Moderator | Allows assigning guild roles to Discord members. |
| Actions | `action.discord.ban` | Discord: Ban Member | No | No | Inherit | Broadcaster, Moderator | Allows banning members from a Discord guild. |
| Actions | `action.discord.kick` | Discord: Kick Member | No | No | Inherit | Broadcaster, Moderator | Allows kicking members from a Discord guild. |
| Actions | `action.discord.manage_channel` | Discord: Manage Channel | No | No | Inherit | Broadcaster | Allows modifying Discord channel name, topic, or slowmode settings. |
| Actions | `action.discord.purge` | Discord: Purge Messages | No | No | Inherit | Broadcaster, Moderator | Allows bulk-deleting messages in a Discord channel. |
| Actions | `action.discord.remove_role` | Discord: Remove Member Role | No | No | Inherit | Broadcaster, Moderator | Allows removing guild roles from Discord members. |
| Actions | `action.discord.reply_interaction` | Discord: Reply to Interaction | No | No | Inherit | Broadcaster, Moderator | Allows sending or editing Discord slash command and component interaction responses. |
| Actions | `action.discord.send_embed` | Discord: Send Embed | No | No | Inherit | Broadcaster, Moderator | Allows sending rich embed messages to Discord channels. |
| Actions | `action.discord.slowmode` | Discord: Set Channel Slowmode | No | No | Inherit | Broadcaster, Moderator | Allows configuring slowmode intervals in Discord channels. |
| Actions | `action.discord.temp_role` | Discord: Temporary Role | No | No | Inherit | Broadcaster, Moderator | Allows temporarily assigning guild roles with automatic expiration. |
| Actions | `action.discord.timeout` | Discord: Timeout Member | No | No | Inherit | Broadcaster, Moderator | Allows temporarily timing out Discord guild members. |
| Actions | `action.discord.unban` | Discord: Unban Member | No | No | Inherit | Broadcaster, Moderator | Allows removing bans for users in a Discord guild. |
| Actions | `action.discord.webhook_send` | Discord: Send Webhook Message | No | No | Inherit | Broadcaster, Moderator | Allows posting messages through validated guild-scoped Discord webhooks. |
| Actions | `action.manage_counters` | Manage Counters | No | No | Inherit | Broadcaster, Moderator | Allows incrementing or modifying counters via chat actions. |
| Actions | `action.manage_quotes` | Manage Quotes | No | No | Inherit | Broadcaster, Moderator | Allows adding, editing, or removing quotes via chat actions. |
| Actions | `action.obs.set_text_gdi` | OBS Set Text Source | No | No | Inherit | Broadcaster | Allows updating text on OBS Studio text inputs. |
| Actions | `action.obs.switch_scene` | OBS Switch Scene | No | No | Inherit | Broadcaster | Allows switching the active OBS Studio program scene. |
| Actions | `action.obs.toggle_source` | OBS Toggle Source | No | No | Inherit | Broadcaster | Allows toggling or setting OBS Studio scene source visibility. |
| Actions | `action.obs.trigger_hotkey` | OBS Trigger Hotkey | No | No | Inherit | Broadcaster | Allows triggering OBS Studio hotkeys by name. |
| Actions | `action.overlay.clear_queue` | Overlay Clear Queue | No | No | Inherit | Broadcaster, Moderator | Allows clearing queued overlay announcements from Action Blocks or scripts. |
| Actions | `action.overlay.cup_clear` | Overlay Cup Clear | No | No | Inherit | Broadcaster, Moderator | Allows clearing items from the overlay physics cup from Action Blocks or scripts. |
| Actions | `action.overlay.cup_drop` | Overlay Cup Drop | No | No | Inherit | Broadcaster, Moderator | Allows dropping items into the overlay physics cup from Action Blocks or triggers. |
| Actions | `action.overlay.hide_layer` | Overlay Hide Layer | No | No | Inherit | Broadcaster, Moderator | Allows hiding a specific overlay layer from Action Blocks or scripts. |
| Actions | `action.overlay.pause_queue` | Overlay Pause Queue | No | No | Inherit | Broadcaster, Moderator | Allows pausing the workspace overlay announcement queue. |
| Actions | `action.overlay.play_next_queued` | Overlay Play Next Queued | No | No | Inherit | Broadcaster, Moderator | Allows immediately playing the next queued overlay announcement from Action Blocks or scripts. |
| Actions | `action.overlay.resume_queue` | Overlay Resume Queue | No | No | Inherit | Broadcaster, Moderator | Allows resuming the workspace overlay announcement queue. |
| Actions | `action.overlay.show_layer` | Overlay Show Layer | No | No | Inherit | Broadcaster, Moderator | Allows showing a specific overlay layer from Action Blocks or scripts. |
| Actions | `action.overlay.skip_alert` | Overlay Skip Alert | No | No | Inherit | Broadcaster, Moderator | Allows skipping the active overlay alert from Action Blocks or scripts. |
| Actions | `action.overlay.toggle_component` | Overlay Toggle Component | No | No | Inherit | Broadcaster, Moderator | Allows toggling visibility of a specific overlay component from Action Blocks or scripts. |
| Actions | `action.overlay.trigger_custom_alert` | Overlay Trigger Custom Alert | No | No | Inherit | Broadcaster, Moderator | Allows triggering a custom overlay alert from Action Blocks or scripts. |
| Actions | `action.run_command` | Run Command | No | No | Allow | Everyone | Allows executing custom chat commands. |
| Actions | `action.trigger_alert` | Trigger Alert | No | No | Inherit | Broadcaster, Moderator | Allows triggering stream alerts. |
| Actions | `action.trigger_soundboard` | Trigger Soundboard | No | No | Inherit | Broadcaster, Moderator | Allows triggering soundboard clips. |
| Actions | `action.twitch.ads.snooze_next` | Twitch: Snooze Next Ad | No | No | Inherit | Broadcaster | Allows executing the Twitch Snooze Next Ad Action Block. |
| Actions | `action.twitch.ads.start_commercial` | Twitch: Start Commercial | No | No | Inherit | Broadcaster | Allows executing the Twitch Start Commercial Action Block. |
| Actions | `action.twitch.channel_points.create_reward` | Twitch: Create Custom Reward | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Create Custom Reward Action Block. |
| Actions | `action.twitch.channel_points.delete_reward` | Twitch: Delete Custom Reward | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Delete Custom Reward Action Block. |
| Actions | `action.twitch.channel_points.set_enabled` | Twitch: Set Custom Reward Enabled | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Set Custom Reward Enabled Action Block. |
| Actions | `action.twitch.channel_points.set_paused` | Twitch: Set Custom Reward Paused | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Set Custom Reward Paused Action Block. |
| Actions | `action.twitch.channel_points.update_redemption` | Twitch: Update Redemption Status | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Update Redemption Status Action Block. |
| Actions | `action.twitch.channel_points.update_reward` | Twitch: Update Custom Reward | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Update Custom Reward Action Block. |
| Actions | `action.twitch.channels.add_vip` | Twitch: Add Channel VIP | No | No | Inherit | Broadcaster | Allows executing the Twitch Add Channel VIP Action Block. |
| Actions | `action.twitch.channels.modify` | Twitch: Modify Channel Information | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Modify Channel Information Action Block. |
| Actions | `action.twitch.channels.remove_vip` | Twitch: Remove Channel VIP | No | No | Inherit | Broadcaster | Allows executing the Twitch Remove Channel VIP Action Block. |
| Actions | `action.twitch.chat.announce` | Twitch: Send Chat Announcement | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Send Chat Announcement Action Block. |
| Actions | `action.twitch.chat.pin_message` | Twitch: Pin Chat Message | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Pin Chat Message Action Block. |
| Actions | `action.twitch.chat.send_shoutout` | Twitch: Send Shoutout | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Send Shoutout Action Block. |
| Actions | `action.twitch.chat.unpin_message` | Twitch: Unpin Chat Message | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Unpin Chat Message Action Block. |
| Actions | `action.twitch.chat.update_pinned_message` | Twitch: Update Pinned Chat Message | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Update Pinned Chat Message Action Block. |
| Actions | `action.twitch.chat.update_settings` | Twitch: Update Chat Settings | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Update Chat Settings Action Block. |
| Actions | `action.twitch.clips.create` | Twitch: Create Clip | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Create Clip Action Block. |
| Actions | `action.twitch.guest_star.assign_slot` | Twitch: Assign Guest Star Slot | No | No | Inherit | Broadcaster | Allows executing the Twitch Assign Guest Star Slot Action Block. |
| Actions | `action.twitch.guest_star.create_session` | Twitch: Create Guest Star Session | No | No | Inherit | Broadcaster | Allows executing the Twitch Create Guest Star Session Action Block. |
| Actions | `action.twitch.guest_star.delete_invite` | Twitch: Delete Guest Star Invite | No | No | Inherit | Broadcaster | Allows executing the Twitch Delete Guest Star Invite Action Block. |
| Actions | `action.twitch.guest_star.delete_slot` | Twitch: Delete Guest Star Slot | No | No | Inherit | Broadcaster | Allows executing the Twitch Delete Guest Star Slot Action Block. |
| Actions | `action.twitch.guest_star.end_session` | Twitch: End Guest Star Session | No | No | Inherit | Broadcaster | Allows executing the Twitch End Guest Star Session Action Block. |
| Actions | `action.twitch.guest_star.send_invite` | Twitch: Send Guest Star Invite | No | No | Inherit | Broadcaster | Allows executing the Twitch Send Guest Star Invite Action Block. |
| Actions | `action.twitch.guest_star.update_settings` | Twitch: Update Guest Star Settings | No | No | Inherit | Broadcaster | Allows executing the Twitch Update Guest Star Settings Action Block. |
| Actions | `action.twitch.guest_star.update_slot` | Twitch: Update Guest Star Slot | No | No | Inherit | Broadcaster | Allows executing the Twitch Update Guest Star Slot Action Block. |
| Actions | `action.twitch.guest_star.update_slot_settings` | Twitch: Update Guest Star Slot Settings | No | No | Inherit | Broadcaster | Allows executing the Twitch Update Guest Star Slot Settings Action Block. |
| Actions | `action.twitch.moderation.add_blocked_term` | Twitch: Add Blocked Term | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Add Blocked Term Action Block. |
| Actions | `action.twitch.moderation.add_moderator` | Twitch: Add Channel Moderator | No | No | Inherit | Broadcaster | Allows executing the Twitch Add Channel Moderator Action Block. |
| Actions | `action.twitch.moderation.ban_user` | Twitch: Ban or Timeout User | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Ban or Timeout User Action Block. |
| Actions | `action.twitch.moderation.delete_messages` | Twitch: Delete Chat Messages | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Delete Chat Messages Action Block. |
| Actions | `action.twitch.moderation.remove_blocked_term` | Twitch: Remove Blocked Term | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Remove Blocked Term Action Block. |
| Actions | `action.twitch.moderation.remove_moderator` | Twitch: Remove Channel Moderator | No | No | Inherit | Broadcaster | Allows executing the Twitch Remove Channel Moderator Action Block. |
| Actions | `action.twitch.moderation.unban_user` | Twitch: Unban User | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Unban User Action Block. |
| Actions | `action.twitch.moderation.update_shield_mode` | Twitch: Update Shield Mode Status | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Update Shield Mode Status Action Block. |
| Actions | `action.twitch.moderation.warn_user` | Twitch: Warn Chat User | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Warn Chat User Action Block. |
| Actions | `action.twitch.polls.create` | Twitch: Create Poll | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Create Poll Action Block. |
| Actions | `action.twitch.polls.end` | Twitch: End Poll | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch End Poll Action Block. |
| Actions | `action.twitch.predictions.create` | Twitch: Create Prediction | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Create Prediction Action Block. |
| Actions | `action.twitch.predictions.end` | Twitch: End Prediction | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch End Prediction Action Block. |
| Actions | `action.twitch.raids.cancel` | Twitch: Cancel Raid | No | No | Inherit | Broadcaster | Allows executing the Twitch Cancel Raid Action Block. |
| Actions | `action.twitch.raids.start` | Twitch: Start Raid | No | No | Inherit | Broadcaster | Allows executing the Twitch Start Raid Action Block. |
| Actions | `action.twitch.schedule.create_segment` | Twitch: Create Schedule Segment | No | No | Inherit | Broadcaster | Allows executing the Twitch Create Schedule Segment Action Block. |
| Actions | `action.twitch.schedule.delete_segment` | Twitch: Delete Schedule Segment | No | No | Inherit | Broadcaster | Allows executing the Twitch Delete Schedule Segment Action Block. |
| Actions | `action.twitch.schedule.update_segment` | Twitch: Update Schedule Segment | No | No | Inherit | Broadcaster | Allows executing the Twitch Update Schedule Segment Action Block. |
| Actions | `action.twitch.streams.create_marker` | Twitch: Create Stream Marker | No | No | Inherit | Broadcaster, Moderator | Allows executing the Twitch Create Stream Marker Action Block. |
| Actions | `action.twitch.whispers.send` | Twitch: Send Whisper | No | No | Inherit | Broadcaster | Allows executing the Twitch Send Whisper Action Block. |
| Actions | `action.youtube.broadcast.cuepoint` | YouTube: Insert Broadcast Cuepoint | No | No | Inherit | Broadcaster | Allows inserting ad cuepoints into a YouTube Live broadcast. |
| Actions | `action.youtube.broadcast.update` | YouTube: Update Broadcast Metadata | No | No | Inherit | Broadcaster, Moderator | Allows updating YouTube Live broadcast titles and descriptions. |
| Actions | `action.youtube.chapters.create` | YouTube: Create Chapter Marker | No | No | Inherit | Broadcaster, Moderator | Allows creating timestamped VOD chapter markers. |
| Actions | `action.youtube.chapters.update_description` | YouTube: Update Video Description Chapters | No | No | Inherit | Broadcaster | Allows updating YouTube video descriptions with generated VOD chapters. |
| Actions | `action.youtube.chat.delete` | YouTube: Delete Live Chat Message | No | No | Inherit | Broadcaster, Moderator | Allows deleting messages in a YouTube Live chat. |
| Actions | `action.youtube.chat.send` | YouTube: Send Live Chat Message | No | No | Inherit | Broadcaster, Moderator | Allows sending messages to a YouTube Live chat. |
| Actions | `action.youtube.moderation.ban` | YouTube: Ban Chat User | No | No | Inherit | Broadcaster, Moderator | Allows permanently banning users in a YouTube Live chat. |
| Actions | `action.youtube.moderation.timeout` | YouTube: Timeout Chat User | No | No | Inherit | Broadcaster, Moderator | Allows temporarily timing out users in a YouTube Live chat. |
| Actions | `action.youtube.moderation.unban` | YouTube: Unban Chat User | No | No | Inherit | Broadcaster, Moderator | Allows removing bans in a YouTube Live chat. |
| Actions | `action.youtube.videos.get_latest` | YouTube: Get Latest Videos & Shorts | No | No | Inherit | Broadcaster, Moderator | Allows querying a channel's latest videos and Shorts in Action Blocks. |
| Actions | `command.user.erase` | Erase Viewer Data | No | No | Inherit | Broadcaster | Allows permanently erasing all stored workspace data for a viewer. |
| Actions | `command.user.merge` | Merge Viewer Profiles | No | No | Inherit | Broadcaster, Moderator | Allows merging cross-platform viewer loyalty profiles and permissions. |
| Features | `feature.action_blocks.offline_schedule` | Action Blocks Off-Stream Schedules | Yes | Yes | Inherit | None | Allows Timer and Cron Action Block profiles to execute after the 30-minute post-stream grace period expires. |
| Features | `feature.addon.discord` | Discord Add-On | Yes | No | Inherit | None | Enables connecting the Discord add-on platform adapter within a workspace. |
| Features | `feature.alerts` | Alerts | Yes | No | Inherit | None | Enables stream alert triggers within a workspace. |
| Features | `feature.counters` | Counters | Yes | No | Inherit | None | Enables channel counters within a workspace. |
| Features | `feature.custom_bot_account` | Custom Bot Account | Yes | Yes | Inherit | None | Enables connecting and using a custom per-workspace bot chat account. |
| Features | `feature.custom_commands` | Custom Commands | Yes | No | Inherit | None | Enables custom chat commands within a workspace. |
| Features | `feature.custom_oauth_app` | Custom OAuth Application | Yes | Yes | Inherit | None | Enables configuring and using custom per-workspace platform OAuth application credentials. |
| Features | `feature.custom_oidc_provider` | Custom OIDC Provider | Yes | Yes | Inherit | None | Enables configuring and using custom per-workspace external OIDC identity providers. |
| Features | `feature.discord.message_cache` | Discord Message Cache | Yes | Yes | Inherit | None | Enables bounded in-memory Discord message caching for moderation and deletion audit logging. |
| Features | `feature.loyalty` | Loyalty | Yes | No | Inherit | None | Enables viewer loyalty points within a workspace. |
| Features | `feature.moderation` | Moderation | Yes | No | Inherit | None | Enables automated chat moderation within a workspace. |
| Features | `feature.overlays` | Overlays | Yes | No | Inherit | None | Enables browser source overlays within a workspace. |
| Features | `feature.overlays.custom_css` | Overlay Custom CSS | Yes | No | Inherit | None | Enables authoring custom CSS on workspace overlays. |
| Features | `feature.overlays.external_fonts` | Overlay External Fonts | Yes | Yes | Inherit | None | Enables loading external font stylesheets within workspace overlays. |
| Features | `feature.overlays.media_upload` | Overlay Media Upload | Yes | No | Inherit | None | Enables uploading custom media assets to workspace overlays. |
| Features | `feature.platform.discord.standalone` | Standalone Discord Primary Workspace | Yes | Yes | Inherit | None | Enables creating and operating a standalone Discord primary workspace without a streaming platform anchor. |
| Features | `feature.plugins` | Plugins | Yes | Yes | Inherit | None | Enables third-party plugin execution within a workspace. |
| Features | `feature.public.anonymous_access` | Public Portal Anonymous Access | Yes | No | Inherit | None | Enables anonymous viewer access to the public workspace portal. |
| Features | `feature.public.viewer_actions` | Public Portal Viewer Actions | Yes | No | Inherit | None | Enables interactive viewer actions on the public workspace portal. |
| Features | `feature.public.viewer_login` | Public Portal Viewer Login | Yes | No | Inherit | None | Enables viewer login on the public workspace portal. |
| Features | `feature.quotes` | Quotes | Yes | No | Inherit | None | Enables channel quotes within a workspace. |
| Features | `feature.scripting.clearscript` | ClearScript V8 Scripting | Yes | Yes | Inherit | None | Enables user-authored JavaScript execution in the ClearScript V8 sandbox within a workspace. |
| Features | `feature.scripting.clearscript.persistent` | Persistent ClearScript Resident Scripts | Yes | Yes | Inherit | None | Allows workspace ClearScript scripts to remain permanently loaded in memory across stream sessions. |
| Features | `feature.soundboard` | Soundboard | Yes | No | Inherit | None | Enables soundboard playback within a workspace. |
| Features | `feature.timers` | Timers | Yes | No | Inherit | None | Enables scheduled chat timers within a workspace. |
| Moderation | `moderation.ban` | Ban Users | No | No | Inherit | Broadcaster, Moderator | Allows banning users in chat. |
| Moderation | `moderation.bypass_caps` | Bypass Caps Filter | No | No | Inherit | Broadcaster, Moderator | Allows bypassing automated caps filters in chat. |
| Moderation | `moderation.bypass_links` | Bypass Link Filter | No | No | Inherit | Broadcaster, Moderator | Allows bypassing automated link filters in chat. |
| Moderation | `moderation.bypass_spam` | Bypass Spam Filter | No | No | Inherit | Broadcaster, Moderator | Allows bypassing automated spam filters in chat. |
| Moderation | `moderation.delete_message` | Delete Messages | No | No | Inherit | Broadcaster, Moderator | Allows deleting individual chat messages. |
| Moderation | `moderation.manage_filters` | Manage Filters | No | No | Inherit | Broadcaster, Moderator | Allows modifying moderation filters via chat commands. |
| Moderation | `moderation.timeout` | Timeout Users | No | No | Inherit | Broadcaster, Moderator | Allows timing out users in chat. |
| Moderation | `moderation.unban` | Unban Users | No | No | Inherit | Broadcaster, Moderator | Allows unbanning users in chat. |
| UI | `ui.action_blocks.manage` | Manage Action Blocks | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, testing, and deleting Action Block profiles and tasks in the web panel. |
| UI | `ui.action_blocks.view` | View Action Blocks | No | No | Inherit | Broadcaster, Moderator | Allows viewing Action Block profiles, tasks, and condition rules in the web panel. |
| UI | `ui.audit_log.rollback` | Rollback Audit Log | No | No | Inherit | Broadcaster | Allows rolling back eligible configuration changes from the workspace audit log. |
| UI | `ui.audit_log.view` | View Audit Log | No | No | Inherit | Broadcaster, Moderator | Allows viewing the workspace audit log in the web panel. |
| UI | `ui.betting.manage` | Manage Betting Pools | No | No | Inherit | Broadcaster, Moderator | Allows opening, locking, resolving, and canceling/refunding workspace betting pools. |
| UI | `ui.betting.view` | View Betting Pools | No | No | Inherit | Broadcaster, Moderator | Allows viewing workspace betting pools, options, wagers, and payout ratios in the web panel. |
| UI | `ui.commands.actions.discord_guild_manage` | Manage Discord Guild Actions | No | No | Inherit | Broadcaster | Allows creating or editing command actions that modify Discord channels or execute guild-scoped webhooks. |
| UI | `ui.commands.actions.discord_moderation` | Manage Discord Moderation Actions | No | No | Inherit | Broadcaster | Allows creating or editing command actions that time out, kick, ban, unban, purge, or slowmode Discord members and channels. |
| UI | `ui.commands.actions.discord_roles` | Manage Discord Role Actions | No | No | Inherit | Broadcaster | Allows creating or editing command actions that assign or remove Discord roles. |
| UI | `ui.commands.builtin.edit` | Edit Built-In Commands | No | No | Inherit | Broadcaster, Moderator | Allows editing built-in command settings and overrides in the web panel. |
| UI | `ui.commands.create` | Create Commands | No | No | Inherit | Broadcaster, Moderator | Allows creating custom commands in the web panel. |
| UI | `ui.commands.delete` | Delete Commands | No | No | Inherit | Broadcaster, Moderator | Allows deleting custom commands in the web panel. |
| UI | `ui.commands.edit` | Edit Commands | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, and deleting custom commands in the web panel. |
| UI | `ui.commands.script.edit` | Edit Command Scripts | No | No | Inherit | Broadcaster | Allows editing custom command script routines in the web panel. |
| UI | `ui.commands.toggle` | Toggle Commands | No | No | Inherit | Broadcaster, Moderator | Allows enabling and disabling custom commands in the web panel. |
| UI | `ui.commands.view` | View Commands | No | No | Inherit | Broadcaster, Moderator | Allows viewing custom commands in the web panel. |
| UI | `ui.countdown_timers.manage` | Manage Countdown Timers | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, controlling, and deleting countdown timers in the web panel. |
| UI | `ui.countdown_timers.view` | View Countdown Timers | No | No | Inherit | Broadcaster, Moderator | Allows viewing countdown timers in the web panel. |
| UI | `ui.counters.manage` | Manage Counters | No | No | Inherit | Broadcaster, Moderator | Allows managing counters in the web panel. |
| UI | `ui.dashboard.view` | View Dashboard | No | No | Inherit | Broadcaster, Moderator | Allows viewing the workspace dashboard in the web panel. |
| UI | `ui.datastore.delete` | Delete Datastore Entries | No | No | Inherit | Broadcaster | Allows deleting workspace key-value datastore entries in the web panel. |
| UI | `ui.datastore.edit` | Edit Datastore | No | No | Inherit | Broadcaster | Allows creating and updating workspace key-value datastore entries in the web panel. |
| UI | `ui.datastore.view` | View Datastore | No | No | Inherit | Broadcaster, Moderator | Allows viewing workspace key-value datastore entries in the web panel. |
| UI | `ui.discord.manage` | Discord: Manage Server & Integration | No | No | Inherit | Broadcaster, Moderator | Allows configuring Discord guild onboarding, slash commands, role panels, moderation rules, and add-on sync settings in the web panel. |
| UI | `ui.discord.view` | Discord: View Server & Integration | No | No | Inherit | Broadcaster, Moderator | Allows viewing Discord bot status, guild roles, slash commands, moderation rules, and add-on sync configuration in the web panel. |
| UI | `ui.giveaways.draw` | Draw Giveaway Winners | No | No | Inherit | Broadcaster, Moderator | Allows drawing and rerolling giveaway winners in the web panel. |
| UI | `ui.giveaways.manage` | Manage Giveaways | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, opening, locking, closing, and deleting giveaways in the web panel. |
| UI | `ui.giveaways.view` | View Giveaways | No | No | Inherit | Broadcaster, Moderator | Allows viewing giveaways and entrants in the web panel. |
| UI | `ui.integrations.manage` | Integrations: Manage Providers & Settings | No | No | Inherit | Broadcaster | Allows enabling, disabling, and configuring external tipping, commerce, charity, and social media integration providers in the web panel. |
| UI | `ui.integrations.test_events` | Integrations: Send Test Events | No | No | Inherit | Broadcaster, Moderator | Allows emitting synthetic test events from external integration providers without affecting persisted ledgers or totals. |
| UI | `ui.integrations.view` | Integrations: View Status & Ledgers | No | No | Inherit | Broadcaster, Moderator | Allows viewing external tips, commerce, charity, and social media integration status, recent activity, and diagnostics in the web panel. |
| UI | `ui.localization.edit` | Edit Localization | No | No | Inherit | Broadcaster | Allows editing workspace localization overrides in the web panel. |
| UI | `ui.localization.view` | View Localization | No | No | Inherit | Broadcaster, Moderator | Allows viewing localization strings and workspace overrides in the web panel. |
| UI | `ui.loyalty.manage` | Manage Loyalty | No | No | Inherit | Broadcaster, Moderator | Allows managing viewer loyalty points and settings in the web panel and chat templates. |
| UI | `ui.loyalty.store.manage` | Manage Loyalty Store | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, deleting, and moderating loyalty store items and redemptions. |
| UI | `ui.loyalty.view` | View Loyalty | No | No | Inherit | Broadcaster, Moderator | Allows viewing viewer loyalty points, leaderboards, and settings in the web panel. |
| UI | `ui.minigames.manage` | Manage Minigames | No | No | Inherit | Broadcaster, Moderator | Allows configuring workspace chat minigames (!roll, !slot, !roulette, !8ball, !adventure). |
| UI | `ui.moderation.manage` | Manage Moderation | No | No | Inherit | Broadcaster, Moderator | Allows managing moderation settings and filters in the web panel. |
| UI | `ui.moderation.view` | View Moderation | No | No | Inherit | Broadcaster, Moderator | Allows viewing moderation settings, filters, and activity in the web panel. |
| UI | `ui.overlays.css` | Edit Overlay CSS | No | No | Inherit | Broadcaster, Moderator | Allows editing custom CSS and font configuration on workspace overlays in the web panel. |
| UI | `ui.overlays.edit` | Edit Overlays | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, and deleting browser source overlays and components in the web panel. |
| UI | `ui.overlays.media.manage` | Manage Overlay Media | No | No | Inherit | Broadcaster, Moderator | Allows uploading, browsing, and deleting workspace overlay media assets in the web panel. |
| UI | `ui.overlays.panic` | Overlay Panic Controls | No | No | Inherit | Broadcaster, Moderator | Allows triggering emergency overlay pause, TTS mute, and skip controls in the web panel. |
| UI | `ui.overlays.queue.manage` | Manage Overlay Queue | No | No | Inherit | Broadcaster, Moderator | Allows managing queued overlay announcements in the web panel. |
| UI | `ui.overlays.queue.moderate` | Moderate Overlay Queue | No | No | Inherit | Broadcaster, Moderator | Allows approving or rejecting held overlay announcements in the moderation queue. |
| UI | `ui.overlays.url.view` | View Overlay URLs | No | No | Inherit | Broadcaster, Moderator | Allows viewing and rotating private browser source overlay URLs in the web panel. |
| UI | `ui.overlays.view` | View Overlays | No | No | Inherit | Broadcaster, Moderator | Allows viewing browser source overlay configuration and live status in the web panel. |
| UI | `ui.panel.access` | Panel Access | No | No | Inherit | Broadcaster, Moderator | Allows accessing the workspace web panel. |
| UI | `ui.permissions.manage` | Manage Permissions | No | No | Inherit | Broadcaster | Allows managing workspace permission groups and overrides in the web panel. |
| UI | `ui.polls.manage` | Manage Polls | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, opening, locking, unlocking, closing, resetting, and deleting workspace polls. |
| UI | `ui.polls.view` | View Polls | No | No | Inherit | Broadcaster, Moderator | Allows viewing workspace polls and option results in the web panel. |
| UI | `ui.public.commands.view` | View Public Commands | No | No | Allow | Everyone | Allows viewing public commands on the public workspace portal. |
| UI | `ui.public.giveaway.view` | View Public Giveaways | No | No | Allow | Everyone | Allows viewing active giveaways and raffles on the public workspace portal. |
| UI | `ui.public.leaderboards.view` | View Public Leaderboards | No | No | Allow | Everyone | Allows viewing loyalty leaderboards on the public workspace portal. |
| UI | `ui.public.points.transfer` | Transfer Points | No | No | Allow | Everyone | Allows transferring loyalty points on the public workspace portal. |
| UI | `ui.public.polls.view` | View Public Polls | No | No | Allow | Everyone | Allows viewing polls on the public workspace portal. |
| UI | `ui.public.polls.vote` | Vote in Public Polls | No | No | Allow | Everyone | Allows voting in active polls on the public workspace portal. |
| UI | `ui.public.profile.link` | Link Public Profile | No | No | Allow | Everyone | Allows linking platform accounts on the public workspace portal. |
| UI | `ui.public.profile.view` | View Public Profile | No | No | Allow | Everyone | Allows viewing viewer profiles on the public workspace portal. |
| UI | `ui.public.queue.view` | View Public Queues | No | No | Allow | Everyone | Allows viewing viewer queues on the public workspace portal. |
| UI | `ui.public.queues.join` | Join Public Queues | No | No | Allow | Everyone | Allows joining viewer queues on the public workspace portal. |
| UI | `ui.public.quotes.view` | View Public Quotes | No | No | Allow | Everyone | Allows viewing channel quotes on the public workspace portal. |
| UI | `ui.public.raffles.enter` | Enter Public Raffles | No | No | Allow | Everyone | Allows entering active raffles on the public workspace portal. |
| UI | `ui.public.songs.view` | View Public Song Queue | No | No | Allow | Everyone | Allows viewing song request queues on the public workspace portal. |
| UI | `ui.public.store.redeem` | Redeem Public Store Items | No | No | Allow | Everyone | Allows redeeming loyalty store items on the public workspace portal. |
| UI | `ui.public.store.view` | View Public Store | No | No | Allow | Everyone | Allows viewing loyalty store items on the public workspace portal. |
| UI | `ui.queues.manage` | Manage Viewer Queues | No | No | Inherit | Broadcaster, Moderator | Allows creating, opening, locking, unlocking, closing, and clearing viewer queues. |
| UI | `ui.queues.pick` | Pick Queue Entrants | No | No | Inherit | Broadcaster, Moderator | Allows picking or advancing entrants from viewer queues in the web panel. |
| UI | `ui.queues.view` | View Viewer Queues | No | No | Inherit | Broadcaster, Moderator | Allows viewing viewer queues and waiting lists in the web panel. |
| UI | `ui.quotes.manage` | Manage Quotes | No | No | Inherit | Broadcaster, Moderator | Allows managing quotes in the web panel. |
| UI | `ui.quotes.view` | View Quotes | No | No | Inherit | Broadcaster, Moderator | Allows viewing channel quotes in the web panel. |
| UI | `ui.raffles.manage` | Manage Raffles | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, opening, locking, unlocking, drawing, rerolling, canceling, closing, and deleting workspace raffles. |
| UI | `ui.raffles.view` | View Raffles | No | No | Inherit | Broadcaster, Moderator | Allows viewing workspace raffles, ticket entrants, and winner feeds in the web panel. |
| UI | `ui.scripts.view` | View Scripts | No | No | Inherit | Broadcaster, Moderator | Allows viewing workspace ClearScript V8 scripts and virtual files in the web panel. |
| UI | `ui.secrets.manage` | Manage Secrets | No | No | Inherit | Broadcaster | Allows creating, updating, and deleting workspace secrets in the web panel. |
| UI | `ui.secrets.view` | View Secrets | No | No | Inherit | Broadcaster | Allows viewing workspace secrets metadata in the web panel. |
| UI | `ui.settings.manage` | Manage Settings | No | No | Inherit | Broadcaster | Allows managing general workspace settings in the web panel. |
| UI | `ui.songs.manage` | Manage Song Queue | No | No | Inherit | Broadcaster, Moderator | Allows promoting, skipping, removing, blocking, and configuring song requests. |
| UI | `ui.songs.view` | View Song Queue | No | No | Inherit | Broadcaster, Moderator | Allows viewing the song request queue, backup playlist, and player page. |
| UI | `ui.task_manager.terminate` | Terminate Tasks & Scripts | No | No | Inherit | Broadcaster | Allows terminating running Action Block flows and unloading ClearScript V8 script instances in the workspace Task Manager. |
| UI | `ui.task_manager.view` | View Task Manager | No | No | Inherit | Broadcaster, Moderator | Allows viewing running Action Block flows and loaded ClearScript V8 instances in the workspace Task Manager. |
| UI | `ui.timers.manage` | Manage Timers | No | No | Inherit | Broadcaster, Moderator | Allows managing timers in the web panel. |
| UI | `ui.timers.view` | View Timers | No | No | Inherit | Broadcaster, Moderator | Allows viewing scheduled chat timers in the web panel. |
| UI | `ui.tokens.manage` | Manage Verifier Tokens | No | No | Inherit | Broadcaster | Allows creating, rotating, revoking, and configuring verifier tokens in the web panel. |
| UI | `ui.twitch.channel_points.manage` | Twitch: Manage Channel Points Rewards | No | No | Inherit | Broadcaster, Moderator | Allows creating, editing, enabling, pausing, and deleting custom Channel Points rewards. |
| UI | `ui.twitch.channel_points.view` | Twitch: View Channel Points Rewards | No | No | Inherit | Broadcaster, Moderator | Allows viewing custom Channel Points rewards in the web panel. |
| UI | `ui.twitch.eventsub.view` | Twitch: View EventSub Status | No | No | Inherit | Broadcaster, Moderator | Allows viewing Twitch EventSub WebSocket shards and connection status in the web panel. |
| UI | `ui.twitch.polls.manage` | Twitch: Manage Native Polls | No | No | Inherit | Broadcaster, Moderator | Allows creating, terminating, and archiving Twitch native polls in the web panel. |
| UI | `ui.twitch.polls.view` | Twitch: View Native Polls | No | No | Inherit | Broadcaster, Moderator | Allows viewing Twitch native polls in the web panel. |
| UI | `ui.twitch.predictions.manage` | Twitch: Manage Predictions | No | No | Inherit | Broadcaster, Moderator | Allows creating and locking Twitch Channel Points predictions in the web panel. |
| UI | `ui.twitch.predictions.resolve` | Twitch: Resolve Predictions | No | No | Inherit | Broadcaster, Moderator | Allows resolving winners or canceling and refunding Twitch Channel Points predictions. |
| UI | `ui.twitch.predictions.view` | Twitch: View Predictions | No | No | Inherit | Broadcaster, Moderator | Allows viewing Twitch Channel Points predictions in the web panel. |
| UI | `ui.twitch.redemptions.manage` | Twitch: Manage Redemptions | No | No | Inherit | Broadcaster, Moderator | Allows completing and refunding Twitch Channel Points redemptions in the web panel. |
| UI | `ui.twitch.redemptions.view` | Twitch: View Redemption Queue | No | No | Inherit | Broadcaster, Moderator | Allows viewing Twitch Channel Points redemptions in the web panel. |
| UI | `ui.workspace.backup` | Manage Workspace Backups | No | No | Inherit | Broadcaster | Allows exporting and importing portable workspace backup archives in the web panel. |
| UI | `ui.workspace.migration` | Bot Migration Wizard | No | No | Inherit | Broadcaster | Allows previewing and importing legacy chatbot data into the workspace in the web panel. |
| UI | `ui.youtube.manage` | YouTube: Manage Live & Chapters | No | No | Inherit | Broadcaster, Moderator | Allows adding or clearing VOD chapter markers and toggling chapter auto-append on stream end in the web panel. |
| UI | `ui.youtube.view` | YouTube: View Live & Chapters | No | No | Inherit | Broadcaster, Moderator | Allows viewing YouTube Live broadcast status, quota usage, VOD chapters, and latest videos in the web panel. |
