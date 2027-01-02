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
# Action Blocks Reference

Generated deterministically from `IActionBlockCatalog` registrations. Download the machine-readable catalog at [action-blocks.json](action-blocks.json).

## Actions

| Action ID | Platform | Category | Display Name | Permission | Output Variable | Parameters |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| `bluesky.post` | bluesky | Integrations / Social / Bluesky | Create Post | `action.integrations.social.post` | `blueskyPostUrl` | `text` (TemplateString, required), `link_uri` (TemplateString), `link_title` (TemplateString), `link_description` (TemplateString), `media_url` (TemplateString), `alt_text` (TemplateString), `langs` (TemplateString) |
| `core.counter.increment` | core | Core / Counters | Increment Workspace Counter | `action.manage_counters` | `counterValue` | `name` (TemplateString, required), `delta` (Integer, required), `gameCategory` (TemplateString) |
| `core.http.request` | core | Core / HTTP | Safe External HTTP Request | `action.run_command` | `httpResponse` | `url` (TemplateString, required), `method` (SelectList, required), `body` (TemplateString), `contentType` (TemplateString) |
| `core.kv.increment` | core | Core / Storage / Key-Value | Increment Key-Value Entry | `action.run_command` | `kvValue` | `table` (TemplateString, required), `section` (TemplateString, required), `key` (TemplateString, required), `delta` (Integer, required) |
| `core.kv.set` | core | Core / Storage / Key-Value | Set Key-Value Entry | `action.run_command` | - | `table` (TemplateString, required), `section` (TemplateString, required), `key` (TemplateString, required), `value` (TemplateString, required) |
| `discord.add_role` | discord | Discord / Roles | Add Discord Role | `action.discord.add_role` | - | `userId` (TemplateString, required), `roleId` (TemplateString, required), `reason` (TemplateString) |
| `discord.ban_member` | discord | Discord / Moderation | Ban Discord Member | `action.discord.ban` | - | `userId` (TemplateString, required), `deleteMessageSeconds` (Integer), `reason` (TemplateString) |
| `discord.kick_member` | discord | Discord / Moderation | Kick Discord Member | `action.discord.kick` | - | `userId` (TemplateString, required), `reason` (TemplateString) |
| `discord.manage_channel` | discord | Discord / Channels | Manage Discord Channel | `action.discord.manage_channel` | - | `channelId` (TemplateString, required), `name` (TemplateString), `topic` (TemplateString), `rateLimitPerUser` (Integer), `nsfw` (Boolean), `reason` (TemplateString) |
| `discord.purge_messages` | discord | Discord / Moderation | Purge Discord Messages | `action.discord.purge` | - | `channelId` (TemplateString, required), `messageIds` (TemplateString, required), `reason` (TemplateString) |
| `discord.remove_role` | discord | Discord / Roles | Remove Discord Role | `action.discord.remove_role` | - | `userId` (TemplateString, required), `roleId` (TemplateString, required), `reason` (TemplateString) |
| `discord.reply_interaction` | discord | Discord / Interactions | Reply to Discord Interaction | `action.discord.reply_interaction` | `discordInteractionMessageId` | `interactionToken` (TemplateString, required), `content` (TemplateString, required), `ephemeral` (Boolean), `mode` (SelectList) |
| `discord.send_embed` | discord | Discord / Messaging | Send Discord Embed | `action.discord.send_embed` | `discordMessageId` | `channelId` (TemplateString, required), `title` (TemplateString), `description` (TemplateString, required), `color` (TemplateString), `content` (TemplateString), `footer` (TemplateString) |
| `discord.send_webhook` | discord | Discord / Webhooks | Send Guild-Scoped Discord Webhook | `action.discord.webhook_send` | `discordWebhookMessageId` | `webhookId` (TemplateString), `webhookToken` (TemplateString), `webhookUrl` (TemplateString), `content` (TemplateString, required), `username` (TemplateString), `avatarUrl` (TemplateString) |
| `discord.set_slowmode` | discord | Discord / Channels | Set Discord Channel Slowmode | `action.discord.slowmode` | - | `channelId` (TemplateString, required), `seconds` (Integer, required), `reason` (TemplateString) |
| `discord.temp_role` | discord | Discord / Roles | Grant Temporary Discord Role | `action.discord.temp_role` | - | `userId` (TemplateString, required), `roleId` (TemplateString, required), `durationSeconds` (Integer, required), `reason` (TemplateString) |
| `discord.timeout_member` | discord | Discord / Moderation | Timeout Discord Member | `action.discord.timeout` | - | `userId` (TemplateString, required), `durationSeconds` (Integer, required), `reason` (TemplateString) |
| `discord.unban_member` | discord | Discord / Moderation | Unban Discord Member | `action.discord.unban` | - | `userId` (TemplateString, required), `reason` (TemplateString) |
| `mastodon.post_status` | mastodon | Integrations / Social / Mastodon | Post Status | `action.integrations.social.post` | `mastodonPostUrl` | `text` (TemplateString, required), `visibility` (SelectList), `spoiler_text` (TemplateString), `sensitive` (Boolean), `media_url` (TemplateString), `media_asset_id` (TemplateString), `alt_text` (TemplateString) |
| `obs.set_text_gdi` | obs | OBS / Sources | Set OBS Text Source | `action.obs.set_text_gdi` | - | `inputName` (TemplateString, required), `text` (TemplateString, required) |
| `obs.switch_scene` | obs | OBS / Scenes | Switch OBS Scene | `action.obs.switch_scene` | - | `sceneName` (TemplateString, required) |
| `obs.toggle_source` | obs | OBS / Sources | Toggle OBS Source Visibility | `action.obs.toggle_source` | `obsSourceEnabled` | `sceneName` (TemplateString, required), `sourceName` (TemplateString, required), `enabled` (SelectList) |
| `obs.trigger_hotkey` | obs | OBS / Hotkeys | Trigger OBS Hotkey | `action.obs.trigger_hotkey` | - | `hotkeyName` (TemplateString, required) |
| `overlay.clear_queue` | core | Overlays / Alert Queue | Clear Overlay Alert Queue | `action.overlay.clear_queue` | - | - |
| `overlay.cup_clear` | core | Overlays / Bits Cup | Clear Overlay Cup | `action.overlay.cup_clear` | - | `cup_slug` (TemplateString) |
| `overlay.cup_drop` | core | Overlays / Bits Cup | Drop Tokens into Overlay Cup | `action.overlay.cup_drop` | - | `cup_slug` (TemplateString), `provider_icon_key` (TemplateString), `media_asset_id` (TemplateString), `count` (Integer), `amount` (Decimal), `actor_display_name` (TemplateString), `label` (TemplateString), `size_px` (Integer), `tint_color` (TemplateString), `is_test` (Boolean) |
| `overlay.hide_layer` | core | Overlays / Layers | Hide Overlay Layer | `action.overlay.hide_layer` | - | `overlay_id` (TemplateString, required), `layer_id` (TemplateString, required) |
| `overlay.pause_queue` | core | Overlays / Alert Queue | Pause Overlay Alert Queue | `action.overlay.pause_queue` | - | `reason` (SelectList), `channel` (TemplateString), `duration` (TemplateString) |
| `overlay.play_next_queued` | core | Overlays / Alert Queue | Play Next Queued Overlay Alert | `action.overlay.play_next_queued` | - | - |
| `overlay.resume_queue` | core | Overlays / Alert Queue | Resume Overlay Alert Queue | `action.overlay.resume_queue` | - | `reason` (SelectList), `channel` (TemplateString) |
| `overlay.show_layer` | core | Overlays / Layers | Show Overlay Layer | `action.overlay.show_layer` | - | `overlay_id` (TemplateString, required), `layer_id` (TemplateString, required) |
| `overlay.skip_alert` | core | Overlays / Alert Queue | Skip Active Overlay Alert | `action.overlay.skip_alert` | - | `overlay_id` (TemplateString) |
| `overlay.toggle_component` | core | Overlays / Components | Toggle Overlay Component | `action.overlay.toggle_component` | - | `overlay_id` (TemplateString, required), `component_id` (TemplateString, required), `visible` (SelectList) |
| `overlay.trigger_custom_alert` | core | Overlays / Alert Queue | Trigger Custom Overlay Alert | `action.overlay.trigger_custom_alert` | - | `message` (TemplateString, required), `media_file` (TemplateString), `duration_seconds` (Decimal), `volume` (Decimal), `channel_name` (TemplateString), `overlay_id` (TemplateString), `is_test` (Boolean) |
| `threads.post` | threads | Integrations / Social / Threads | Create Post | `action.integrations.social.post` | `threadsPostUrl` | `text` (TemplateString, required), `link_attachment` (TemplateString), `topic_tag` (TemplateString), `media_url` (TemplateString) |
| `twitch.api.ads.snooze_next` | twitch | Twitch / Api / Ads | Snooze Next Ad | `action.twitch.ads.snooze_next` | `nextAdAt` | - |
| `twitch.api.ads.start_commercial` | twitch | Twitch / Api / Ads | Start Commercial | `action.twitch.ads.start_commercial` | `retryAfterSeconds` | `length` (Integer, required) |
| `twitch.api.channel_points.create_reward` | twitch | Twitch / Api / Channel Points | Create Custom Reward | `action.twitch.channel_points.create_reward` | `rewardId` | `title` (TemplateString, required), `cost` (Integer, required), `prompt` (TemplateString), `isEnabled` (Boolean), `backgroundColor` (TemplateString), `isUserInputRequired` (Boolean), `maxPerStream` (Integer), `maxPerUserPerStream` (Integer), `globalCooldownSeconds` (Integer), `shouldRedemptionsSkipRequestQueue` (Boolean) |
| `twitch.api.channel_points.delete_reward` | twitch | Twitch / Api / Channel Points | Delete Custom Reward | `action.twitch.channel_points.delete_reward` | - | `rewardId` (TemplateString, required) |
| `twitch.api.channel_points.update_redemption` | twitch | Twitch / Api / Channel Points | Update Redemption Status | `action.twitch.channel_points.update_redemption` | `redemptionStatus` | `rewardId` (TemplateString, required), `redemptionIds` (TemplateString, required), `status` (SelectList, required) |
| `twitch.api.channel_points.update_reward` | twitch | Twitch / Api / Channel Points | Update Custom Reward | `action.twitch.channel_points.update_reward` | `rewardId` | `rewardId` (TemplateString, required), `title` (TemplateString), `cost` (Integer), `prompt` (TemplateString), `isEnabled` (Boolean), `isPaused` (Boolean), `backgroundColor` (TemplateString), `isUserInputRequired` (Boolean), `maxPerStream` (Integer), `maxPerUserPerStream` (Integer), `globalCooldownSeconds` (Integer), `shouldRedemptionsSkipRequestQueue` (Boolean) |
| `twitch.api.channels.add_vip` | twitch | Twitch / Api / Channels | Add Channel VIP | `action.twitch.channels.add_vip` | - | `user` (TemplateString, required) |
| `twitch.api.channels.modify` | twitch | Twitch / Api / Channels | Modify Channel Information | `action.twitch.channels.modify` | - | `title` (TemplateString), `gameId` (TemplateString), `broadcasterLanguage` (TemplateString), `delay` (Integer), `tags` (TemplateString), `contentClassificationLabels` (TemplateString), `isBrandedContent` (Boolean) |
| `twitch.api.channels.remove_vip` | twitch | Twitch / Api / Channels | Remove Channel VIP | `action.twitch.channels.remove_vip` | - | `user` (TemplateString, required) |
| `twitch.api.chat.announce` | twitch | Twitch / Api / Chat | Send Chat Announcement | `action.twitch.chat.announce` | - | `message` (TemplateString, required), `color` (SelectList) |
| `twitch.api.chat.pin_message` | twitch | Twitch / Api / Chat | Pin Chat Message | `action.twitch.chat.pin_message` | `pinnedMessageId` | `messageId` (TemplateString, required), `durationSeconds` (Integer) |
| `twitch.api.chat.send_shoutout` | twitch | Twitch / Api / Chat | Send Shoutout | `action.twitch.chat.send_shoutout` | - | `toBroadcaster` (TemplateString, required) |
| `twitch.api.chat.unpin_message` | twitch | Twitch / Api / Chat | Unpin Chat Message | `action.twitch.chat.unpin_message` | - | `messageId` (TemplateString, required) |
| `twitch.api.chat.update_pinned_message` | twitch | Twitch / Api / Chat | Update Pinned Chat Message | `action.twitch.chat.update_pinned_message` | `pinnedMessageId` | `messageId` (TemplateString, required), `durationSeconds` (Integer) |
| `twitch.api.chat.update_settings` | twitch | Twitch / Api / Chat | Update Chat Settings | `action.twitch.chat.update_settings` | - | `emoteMode` (Boolean), `followerMode` (Boolean), `followerModeDuration` (Integer), `subscriberMode` (Boolean), `slowMode` (Boolean), `slowModeWaitTime` (Integer), `uniqueChatMode` (Boolean), `nonModeratorChatDelay` (Boolean), `nonModeratorChatDelayDuration` (Integer) |
| `twitch.api.clips.create` | twitch | Twitch / Api / Clips | Create Clip | `action.twitch.clips.create` | `clipUrl` | `title` (TemplateString), `duration` (Decimal) |
| `twitch.api.guest_star.assign_slot` | twitch | Twitch / Api / Guest Star | Assign Guest Star Slot | `action.twitch.guest_star.assign_slot` | - | `sessionId` (TemplateString, required), `guest` (TemplateString, required), `slotId` (TemplateString, required) |
| `twitch.api.guest_star.create_session` | twitch | Twitch / Api / Guest Star | Create Guest Star Session | `action.twitch.guest_star.create_session` | `sessionId` | - |
| `twitch.api.guest_star.delete_invite` | twitch | Twitch / Api / Guest Star | Delete Guest Star Invite | `action.twitch.guest_star.delete_invite` | - | `sessionId` (TemplateString, required), `guest` (TemplateString, required) |
| `twitch.api.guest_star.delete_slot` | twitch | Twitch / Api / Guest Star | Delete Guest Star Slot | `action.twitch.guest_star.delete_slot` | - | `sessionId` (TemplateString, required), `guest` (TemplateString, required), `slotId` (TemplateString, required), `shouldReinviteGuest` (Boolean) |
| `twitch.api.guest_star.end_session` | twitch | Twitch / Api / Guest Star | End Guest Star Session | `action.twitch.guest_star.end_session` | - | `sessionId` (TemplateString, required) |
| `twitch.api.guest_star.send_invite` | twitch | Twitch / Api / Guest Star | Send Guest Star Invite | `action.twitch.guest_star.send_invite` | - | `sessionId` (TemplateString, required), `guest` (TemplateString, required) |
| `twitch.api.guest_star.update_settings` | twitch | Twitch / Api / Guest Star | Update Guest Star Settings | `action.twitch.guest_star.update_settings` | - | `isModeratorSendLiveEnabled` (Boolean), `slotCount` (Integer), `isBrowserSourceAudioEnabled` (Boolean), `groupLayout` (SelectList), `regenerateBrowserSources` (Boolean) |
| `twitch.api.guest_star.update_slot` | twitch | Twitch / Api / Guest Star | Update Guest Star Slot | `action.twitch.guest_star.update_slot` | - | `sessionId` (TemplateString, required), `sourceSlotId` (TemplateString, required), `destinationSlotId` (TemplateString) |
| `twitch.api.guest_star.update_slot_settings` | twitch | Twitch / Api / Guest Star | Update Guest Star Slot Settings | `action.twitch.guest_star.update_slot_settings` | - | `sessionId` (TemplateString, required), `slotId` (TemplateString, required), `isAudioEnabled` (Boolean), `isVideoEnabled` (Boolean), `isLive` (Boolean), `volume` (Integer) |
| `twitch.api.moderation.add_blocked_term` | twitch | Twitch / Api / Moderation | Add Blocked Term | `action.twitch.moderation.add_blocked_term` | `blockedTermId` | `text` (TemplateString, required) |
| `twitch.api.moderation.add_moderator` | twitch | Twitch / Api / Moderation | Add Channel Moderator | `action.twitch.moderation.add_moderator` | - | `user` (TemplateString, required) |
| `twitch.api.moderation.ban_user` | twitch | Twitch / Api / Moderation | Ban or Timeout User | `action.twitch.moderation.ban_user` | - | `user` (TemplateString, required), `durationSeconds` (Integer), `reason` (TemplateString) |
| `twitch.api.moderation.delete_messages` | twitch | Twitch / Api / Moderation | Delete Chat Messages | `action.twitch.moderation.delete_messages` | - | `messageId` (TemplateString) |
| `twitch.api.moderation.remove_blocked_term` | twitch | Twitch / Api / Moderation | Remove Blocked Term | `action.twitch.moderation.remove_blocked_term` | - | `termId` (TemplateString, required) |
| `twitch.api.moderation.remove_moderator` | twitch | Twitch / Api / Moderation | Remove Channel Moderator | `action.twitch.moderation.remove_moderator` | - | `user` (TemplateString, required) |
| `twitch.api.moderation.unban_user` | twitch | Twitch / Api / Moderation | Unban User | `action.twitch.moderation.unban_user` | - | `user` (TemplateString, required) |
| `twitch.api.moderation.update_shield_mode` | twitch | Twitch / Api / Moderation | Update Shield Mode Status | `action.twitch.moderation.update_shield_mode` | - | `isActive` (Boolean, required) |
| `twitch.api.moderation.warn_user` | twitch | Twitch / Api / Moderation | Warn Chat User | `action.twitch.moderation.warn_user` | - | `user` (TemplateString, required), `reason` (TemplateString, required) |
| `twitch.api.polls.create` | twitch | Twitch / Api / Polls | Create Poll | `action.twitch.polls.create` | `pollId` | `title` (TemplateString, required), `choices` (TemplateString, required), `duration` (Integer, required), `channelPointsVotingEnabled` (Boolean), `channelPointsPerVote` (Integer) |
| `twitch.api.polls.end` | twitch | Twitch / Api / Polls | End Poll | `action.twitch.polls.end` | `pollId` | `pollId` (TemplateString, required), `status` (SelectList, required) |
| `twitch.api.predictions.create` | twitch | Twitch / Api / Predictions | Create Prediction | `action.twitch.predictions.create` | `predictionId` | `title` (TemplateString, required), `outcomes` (TemplateString, required), `predictionWindowSeconds` (Integer, required) |
| `twitch.api.predictions.end` | twitch | Twitch / Api / Predictions | End Prediction | `action.twitch.predictions.end` | `predictionId` | `predictionId` (TemplateString, required), `status` (SelectList, required), `winningOutcomeId` (TemplateString) |
| `twitch.api.raids.cancel` | twitch | Twitch / Api / Raids | Cancel Raid | `action.twitch.raids.cancel` | - | - |
| `twitch.api.raids.start` | twitch | Twitch / Api / Raids | Start Raid | `action.twitch.raids.start` | - | `toBroadcaster` (TemplateString, required) |
| `twitch.api.schedule.create_segment` | twitch | Twitch / Api / Schedule | Create Schedule Segment | `action.twitch.schedule.create_segment` | `segmentId` | `startTime` (DateTime, required), `timezone` (TemplateString, required), `duration` (Integer, required), `isRecurring` (Boolean), `categoryId` (TemplateString), `title` (TemplateString) |
| `twitch.api.schedule.delete_segment` | twitch | Twitch / Api / Schedule | Delete Schedule Segment | `action.twitch.schedule.delete_segment` | - | `segmentId` (TemplateString, required) |
| `twitch.api.schedule.update_segment` | twitch | Twitch / Api / Schedule | Update Schedule Segment | `action.twitch.schedule.update_segment` | `segmentId` | `segmentId` (TemplateString, required), `startTime` (DateTime), `duration` (Integer), `categoryId` (TemplateString), `title` (TemplateString), `isCanceled` (Boolean), `timezone` (TemplateString) |
| `twitch.api.streams.create_marker` | twitch | Twitch / Api / Streams | Create Stream Marker | `action.twitch.streams.create_marker` | `markerId` | `description` (TemplateString) |
| `twitch.api.whispers.send` | twitch | Twitch / Api / Whispers | Send Whisper | `action.twitch.whispers.send` | - | `toUser` (TemplateString, required), `message` (TemplateString, required) |
| `twitch.channel_points.set_enabled` | twitch | Twitch / Api / Channel Points | Set Custom Reward Enabled | `action.twitch.channel_points.set_enabled` | `rewardId` | `rewardId` (TemplateString, required), `enabled` (Boolean, required) |
| `twitch.channel_points.set_paused` | twitch | Twitch / Api / Channel Points | Set Custom Reward Paused | `action.twitch.channel_points.set_paused` | `rewardId` | `rewardId` (TemplateString, required), `paused` (Boolean, required) |
| `youtube.api.broadcast.insert_cuepoint` | youtube | YouTube / Broadcast | Insert Broadcast Ad Cuepoint | `action.youtube.broadcast.cuepoint` | - | `broadcastId` (TemplateString), `durationSeconds` (Integer) |
| `youtube.api.broadcast.update_metadata` | youtube | YouTube / Broadcast | Update Broadcast Metadata | `action.youtube.broadcast.update` | - | `broadcastId` (TemplateString), `title` (TemplateString), `description` (TemplateString) |
| `youtube.api.chat.delete_message` | youtube | YouTube / Chat | Delete Live Chat Message | `action.youtube.chat.delete` | - | `messageId` (TemplateString, required) |
| `youtube.api.moderation.ban_user` | youtube | YouTube / Moderation | Ban Live Chat User | `action.youtube.moderation.ban` | - | `channelId` (TemplateString, required) |
| `youtube.api.moderation.timeout_user` | youtube | YouTube / Moderation | Timeout Live Chat User | `action.youtube.moderation.timeout` | - | `channelId` (TemplateString, required), `durationSeconds` (Integer) |
| `youtube.api.moderation.unban_user` | youtube | YouTube / Moderation | Unban Live Chat User | `action.youtube.moderation.unban` | - | `banId` (TemplateString, required) |
| `youtube.api.videos.get_latest` | youtube | YouTube / Videos | Get Latest Videos / Shorts | `action.youtube.videos.get_latest` | `youtube_latest_videos` | `type` (SelectList), `maxResults` (Integer), `excludeLive` (Boolean), `titleQuery` (TemplateString), `tag` (TemplateString), `channelId` (TemplateString) |
| `youtube.create_chapter_marker` | youtube | YouTube / Chapters | Create VOD Chapter Marker | `action.youtube.chapters.create` | `youtube_chapter_timestamp` | `label` (TemplateString, required) |

## Triggers

| Trigger ID | Platform | Category | Display Name | Schedule | Outputs | Description |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| `core.chat.message` | core | Chat | On Chat Message | No | `senderLogin`, `senderDisplayName`, `message`, `platformId` | Fires whenever a chat message is received in the workspace. |
| `discord.automod.executed` | discord | Discord / Moderation | On Discord AutoMod Executed | No | `guild_id`, `channel_id`, `user_id`, `rule_id`, `matched_keyword`, `content` | Fires when Discord native Auto Moderation executes an action on a message. |
| `discord.member.joined` | discord | Discord / Members | On Discord Member Joined | No | `guild_id`, `user_id`, `username` | Fires when a user joins the bound Discord guild. |
| `discord.member.left` | discord | Discord / Members | On Discord Member Left | No | `guild_id`, `user_id`, `username` | Fires when a member leaves or is removed from the bound Discord guild. |
| `discord.member.role_changed` | discord | Discord / Members | On Discord Member Roles Changed | No | `guild_id`, `user_id`, `username`, `role_ids` | Fires when a guild member's assigned Discord role list is updated. |
| `discord.message.bulk_deleted` | discord | Discord / Messages | On Discord Messages Bulk Deleted | No | `guild_id`, `channel_id`, `deleted_count`, `message_ids` | Fires when multiple messages are bulk-deleted in a Discord channel. |
| `discord.message.deleted` | discord | Discord / Messages | On Discord Message Deleted | No | `guild_id`, `channel_id`, `message_id`, `user_id`, `cached_content` | Fires when a single message in the bound Discord guild is deleted. |
| `discord.message.edited` | discord | Discord / Messages | On Discord Message Edited | No | `guild_id`, `channel_id`, `message_id`, `user_id`, `previous_content`, `content` | Fires when a message in the bound Discord guild is edited. |
| `discord.reaction.added` | discord | Discord / Reactions | On Discord Reaction Added | No | `guild_id`, `channel_id`, `message_id`, `user_id`, `emoji` | Fires when a user adds a reaction emoji to a message. |
| `discord.reaction.removed` | discord | Discord / Reactions | On Discord Reaction Removed | No | `guild_id`, `channel_id`, `message_id`, `user_id`, `emoji` | Fires when a user removes a reaction emoji from a message. |
| `discord.thread.created` | discord | Discord / Channels | On Discord Thread Created | No | `guild_id`, `channel_id`, `parent_id`, `thread_name`, `owner_id` | Fires when a new thread is created in the bound Discord guild. |
| `discord.voice.state_updated` | discord | Discord / Voice | On Discord Voice State Updated | No | `guild_id`, `channel_id`, `user_id`, `self_mute`, `self_deaf` | Fires when a member joins, leaves, mutes, or moves in a Discord voice channel. |

## Predicates

| Key | Category | Label | Value Kind | Key Argument | Description |
| :-- | :-- | :-- | :-- | :-- | :-- |
| `Stream.Game` | Core / Stream | Stream Game / Category | TemplateString | No | Current game or category configured for the workspace stream. |
| `Stream.IsOnline` | Core / Stream | Stream Is Online | Boolean | No | Whether the workspace stream is currently live on the active platform. |
| `Twitch.Ads.NextAdAt` | Twitch / Ads | Next Scheduled Ad (UTC) | DateTime | No | ISO-8601 UTC timestamp of the next scheduled ad break. |
| `Twitch.Ads.PrerollFreeTimeSeconds` | Twitch / Ads | Ad Pre-Roll Free Seconds | Integer | No | Remaining pre-roll-free time in seconds. |
| `Twitch.Ads.SnoozeCount` | Twitch / Ads | Ad Snooze Count | Integer | No | Number of ad snoozes remaining for the channel. |
| `Twitch.Channel.Delay` | Twitch / Channel | Channel Delay (Seconds) | Integer | No | Configured stream delay in seconds. |
| `Twitch.Channel.FollowerCount` | Twitch / Channel | Channel Follower Count | Integer | No | Total number of followers on the Twitch channel. |
| `Twitch.Channel.Game` | Twitch / Channel | Channel Game | TemplateString | No | Configured channel game or category name. |
| `Twitch.Channel.GameId` | Twitch / Channel | Channel Game ID | TemplateString | No | Configured channel game or category ID. |
| `Twitch.Channel.IsBrandedContent` | Twitch / Channel | Channel Is Branded Content | Boolean | No | Whether the channel is marked as branded content. |
| `Twitch.Channel.Language` | Twitch / Channel | Channel Language | TemplateString | No | Configured channel broadcast language. |
| `Twitch.Channel.SubscriberCount` | Twitch / Channel | Channel Subscriber Count | Integer | No | Total number of subscribers on the Twitch channel. |
| `Twitch.Channel.Tags` | Twitch / Channel | Channel Tags | TemplateString | No | Comma-separated tags configured on the channel. |
| `Twitch.Channel.Title` | Twitch / Channel | Channel Title | TemplateString | No | Configured channel stream title. |
| `Twitch.ChannelPoints.RewardCost` | Twitch / Channel Points | Reward Cost | Integer | Yes | Cost in Channel Points for the specified custom reward. |
| `Twitch.ChannelPoints.RewardIsEnabled` | Twitch / Channel Points | Reward Is Enabled | Boolean | Yes | Whether the specified Channel Points custom reward is enabled. |
| `Twitch.ChannelPoints.RewardIsInStock` | Twitch / Channel Points | Reward Is In Stock | Boolean | Yes | Whether the specified Channel Points custom reward is currently in stock. |
| `Twitch.ChannelPoints.RewardIsPaused` | Twitch / Channel Points | Reward Is Paused | Boolean | Yes | Whether the specified Channel Points custom reward is paused. |
| `Twitch.Charity.HasActiveCampaign` | Twitch / Engagement | Has Active Charity Campaign | Boolean | No | Whether the broadcaster currently has an active charity campaign. |
| `Twitch.Chat.EmoteMode` | Twitch / Chat | Chat Emote-Only Mode | Boolean | No | Whether emote-only chat mode is enabled. |
| `Twitch.Chat.FollowerMode` | Twitch / Chat | Chat Follower-Only Mode | Boolean | No | Whether follower-only chat mode is enabled. |
| `Twitch.Chat.FollowerModeDuration` | Twitch / Chat | Chat Follower-Only Duration (Minutes) | Integer | No | Required follow duration in minutes when follower-only mode is enabled. |
| `Twitch.Chat.HasPinnedMessage` | Twitch / Chat | Chat Has Pinned Message | Boolean | No | Whether the chat room currently has at least one pinned message. |
| `Twitch.Chat.NonModeratorChatDelay` | Twitch / Chat | Chat Non-Moderator Delay | Boolean | No | Whether non-moderator chat delay is enabled. |
| `Twitch.Chat.NonModeratorChatDelayDuration` | Twitch / Chat | Chat Non-Moderator Delay (Seconds) | Integer | No | Chat delay duration in seconds for non-moderators. |
| `Twitch.Chat.PinnedMessageCount` | Twitch / Chat | Chat Pinned Message Count | Integer | No | Number of currently pinned messages in the chat room. |
| `Twitch.Chat.SharedChatActive` | Twitch / Chat | Shared Chat Active | Boolean | No | Whether the channel is participating in an active shared chat session. |
| `Twitch.Chat.SlowMode` | Twitch / Chat | Chat Slow Mode | Boolean | No | Whether chat slow mode is enabled. |
| `Twitch.Chat.SlowModeWaitTime` | Twitch / Chat | Chat Slow Mode Wait Time (Seconds) | Integer | No | Minimum seconds between chat messages when slow mode is enabled. |
| `Twitch.Chat.SubscriberMode` | Twitch / Chat | Chat Subscriber-Only Mode | Boolean | No | Whether subscriber-only chat mode is enabled. |
| `Twitch.Chat.UniqueChatMode` | Twitch / Chat | Chat Unique-Message Mode | Boolean | No | Whether unique-message (R9K) chat mode is enabled. |
| `Twitch.Goals.HasActiveGoal` | Twitch / Engagement | Has Active Creator Goal | Boolean | No | Whether the broadcaster currently has at least one active creator goal. |
| `Twitch.GuestStar.IsSessionActive` | Twitch / Guest Star | Guest Star Session Active | Boolean | No | Whether a Guest Star session is currently active on the channel. |
| `Twitch.HypeTrain.IsActive` | Twitch / Engagement | Hype Train Is Active | Boolean | No | Whether a Hype Train is currently active on the channel. |
| `Twitch.HypeTrain.Level` | Twitch / Engagement | Hype Train Level | Integer | No | Current level of the active Hype Train. |
| `Twitch.Moderation.ShieldModeActive` | Twitch / Moderation | Shield Mode Active | Boolean | No | Whether Twitch Shield Mode is currently active. |
| `Twitch.Poll.IsActive` | Twitch / Polls | Poll Is Active | Boolean | No | Whether a Twitch poll is currently active. |
| `Twitch.Poll.Title` | Twitch / Polls | Latest Poll Title | TemplateString | No | Title of the most recent Twitch poll. |
| `Twitch.Prediction.IsActive` | Twitch / Predictions | Prediction Is Active | Boolean | No | Whether a Twitch prediction is currently active. |
| `Twitch.Prediction.Status` | Twitch / Predictions | Latest Prediction Status | TemplateString | No | Status of the most recent Twitch prediction. |
| `Twitch.Prediction.Title` | Twitch / Predictions | Latest Prediction Title | TemplateString | No | Title of the most recent Twitch prediction. |
| `Twitch.Schedule.IsOnVacation` | Twitch / Schedule | Schedule Is On Vacation | Boolean | No | Whether the broadcaster's schedule indicates an active vacation window. |
| `Twitch.Stream.Game` | Twitch / Stream | Stream Game | TemplateString | No | Game or category name of the currently live Twitch broadcast. |
| `Twitch.Stream.GameId` | Twitch / Stream | Stream Game ID | TemplateString | No | Game or category ID of the currently live Twitch broadcast. |
| `Twitch.Stream.IsLive` | Twitch / Stream | Stream Is Live | Boolean | No | Whether the Twitch channel is currently live. |
| `Twitch.Stream.IsMature` | Twitch / Stream | Stream Is Mature | Boolean | No | Whether the live Twitch broadcast is flagged for mature audiences. |
| `Twitch.Stream.Language` | Twitch / Stream | Stream Language | TemplateString | No | ISO 639-1 language code of the live Twitch broadcast. |
| `Twitch.Stream.Tags` | Twitch / Stream | Stream Tags | TemplateString | No | Comma-separated tags applied to the live Twitch broadcast. |
| `Twitch.Stream.Title` | Twitch / Stream | Stream Title | TemplateString | No | Title of the currently live Twitch broadcast. |
| `Twitch.Stream.UptimeMinutes` | Twitch / Stream | Stream Uptime (Minutes) | Integer | No | Elapsed broadcast duration in whole minutes. |
| `Twitch.Stream.ViewerCount` | Twitch / Stream | Stream Viewer Count | Integer | No | Current concurrent viewer count on the live Twitch broadcast. |
| `Twitch.User.IsBanned` | Twitch / User | User Is Banned | Boolean | Yes | Whether the target or triggering user is banned or timed out in the channel. |
| `Twitch.User.IsFollower` | Twitch / User | User Is Follower | Boolean | Yes | Whether the target or triggering user follows the channel. |
| `Twitch.User.IsGiftSubscription` | Twitch / User | User Subscription Is Gift | Boolean | Yes | Whether the target or triggering user's subscription was gifted. |
| `Twitch.User.IsModerator` | Twitch / User | User Is Moderator | Boolean | Yes | Whether the target or triggering user is a moderator in the channel. |
| `Twitch.User.IsSubscriber` | Twitch / User | User Is Subscriber | Boolean | Yes | Whether the target or triggering user is subscribed to the channel. |
| `Twitch.User.IsVip` | Twitch / User | User Is VIP | Boolean | Yes | Whether the target or triggering user is a VIP in the channel. |
| `Twitch.User.SubscriptionTier` | Twitch / User | User Subscription Tier | SelectList | Yes | Subscription tier (1000, 2000, or 3000) of the target or triggering user. |
| `User.Designation` | Core / User | User Designation | SelectList | No | Platform role designations held by the triggering or executing actor. |
| `User.Username` | Core / User | User Username | TemplateString | No | Username of the triggering or executing actor. |
| `YouTube.Broadcast.Id` | YouTube / Broadcast | YouTube Active Broadcast ID | TemplateString | No | The identifier of the currently active YouTube Live broadcast. |
| `YouTube.Quota.PercentUsed` | YouTube / Quota | YouTube Daily Quota Used (%) | Decimal | No | Percentage of the daily YouTube Data API v3 quota cap consumed for this client ID. |
| `YouTube.Stream.IsLive` | YouTube / Stream | YouTube Stream Is Live | Boolean | No | True when the workspace's YouTube Live broadcast is currently live. |
| `YouTube.Stream.Title` | YouTube / Stream | YouTube Stream Title | TemplateString | No | The title of the active YouTube Live broadcast. |
| `YouTube.Stream.ViewerCount` | YouTube / Stream | YouTube Concurrent Viewers | Integer | No | Current concurrent viewer count on the active YouTube Live broadcast. |
