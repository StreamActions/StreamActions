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

using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Defines granular permission keys and descriptors for Twitch Action Blocks.
/// </summary>
public static class TwitchActionPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed for standard broadcaster and moderator channel operations.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key for <c>twitch.api.clips.create</c>.
    /// </summary>
    public const string ClipsCreate = "action.twitch.clips.create";

    /// <summary>
    /// Permission key for <c>twitch.api.streams.create_marker</c>.
    /// </summary>
    public const string StreamsCreateMarker = "action.twitch.streams.create_marker";

    /// <summary>
    /// Permission key for <c>twitch.api.channels.modify</c>.
    /// </summary>
    public const string ChannelsModify = "action.twitch.channels.modify";

    /// <summary>
    /// Permission key for <c>twitch.api.channels.add_vip</c>.
    /// </summary>
    public const string ChannelsAddVip = "action.twitch.channels.add_vip";

    /// <summary>
    /// Permission key for <c>twitch.api.channels.remove_vip</c>.
    /// </summary>
    public const string ChannelsRemoveVip = "action.twitch.channels.remove_vip";

    /// <summary>
    /// Permission key for <c>twitch.api.channel_points.create_reward</c>.
    /// </summary>
    public const string ChannelPointsCreateReward = "action.twitch.channel_points.create_reward";

    /// <summary>
    /// Permission key for <c>twitch.api.channel_points.update_reward</c>.
    /// </summary>
    public const string ChannelPointsUpdateReward = "action.twitch.channel_points.update_reward";

    /// <summary>
    /// Permission key for <c>twitch.api.channel_points.delete_reward</c>.
    /// </summary>
    public const string ChannelPointsDeleteReward = "action.twitch.channel_points.delete_reward";

    /// <summary>
    /// Permission key for <c>twitch.api.channel_points.update_redemption</c>.
    /// </summary>
    public const string ChannelPointsUpdateRedemption = "action.twitch.channel_points.update_redemption";

    /// <summary>
    /// Permission key for <c>twitch.channel_points.set_enabled</c>.
    /// </summary>
    public const string ChannelPointsSetEnabled = "action.twitch.channel_points.set_enabled";

    /// <summary>
    /// Permission key for <c>twitch.channel_points.set_paused</c>.
    /// </summary>
    public const string ChannelPointsSetPaused = "action.twitch.channel_points.set_paused";

    /// <summary>
    /// Permission key for <c>twitch.api.chat.announce</c>.
    /// </summary>
    public const string ChatAnnounce = "action.twitch.chat.announce";

    /// <summary>
    /// Permission key for <c>twitch.api.chat.send_shoutout</c>.
    /// </summary>
    public const string ChatSendShoutout = "action.twitch.chat.send_shoutout";

    /// <summary>
    /// Permission key for <c>twitch.api.chat.update_settings</c>.
    /// </summary>
    public const string ChatUpdateSettings = "action.twitch.chat.update_settings";

    /// <summary>
    /// Permission key for <c>twitch.api.chat.pin_message</c>.
    /// </summary>
    public const string ChatPinMessage = "action.twitch.chat.pin_message";

    /// <summary>
    /// Permission key for <c>twitch.api.chat.update_pinned_message</c>.
    /// </summary>
    public const string ChatUpdatePinnedMessage = "action.twitch.chat.update_pinned_message";

    /// <summary>
    /// Permission key for <c>twitch.api.chat.unpin_message</c>.
    /// </summary>
    public const string ChatUnpinMessage = "action.twitch.chat.unpin_message";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.ban_user</c>.
    /// </summary>
    public const string ModerationBanUser = "action.twitch.moderation.ban_user";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.unban_user</c>.
    /// </summary>
    public const string ModerationUnbanUser = "action.twitch.moderation.unban_user";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.warn_user</c>.
    /// </summary>
    public const string ModerationWarnUser = "action.twitch.moderation.warn_user";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.delete_messages</c>.
    /// </summary>
    public const string ModerationDeleteMessages = "action.twitch.moderation.delete_messages";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.update_shield_mode</c>.
    /// </summary>
    public const string ModerationUpdateShieldMode = "action.twitch.moderation.update_shield_mode";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.add_blocked_term</c>.
    /// </summary>
    public const string ModerationAddBlockedTerm = "action.twitch.moderation.add_blocked_term";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.remove_blocked_term</c>.
    /// </summary>
    public const string ModerationRemoveBlockedTerm = "action.twitch.moderation.remove_blocked_term";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.add_moderator</c>.
    /// </summary>
    public const string ModerationAddModerator = "action.twitch.moderation.add_moderator";

    /// <summary>
    /// Permission key for <c>twitch.api.moderation.remove_moderator</c>.
    /// </summary>
    public const string ModerationRemoveModerator = "action.twitch.moderation.remove_moderator";

    /// <summary>
    /// Permission key for <c>twitch.api.polls.create</c>.
    /// </summary>
    public const string PollsCreate = "action.twitch.polls.create";

    /// <summary>
    /// Permission key for <c>twitch.api.polls.end</c>.
    /// </summary>
    public const string PollsEnd = "action.twitch.polls.end";

    /// <summary>
    /// Permission key for <c>twitch.api.predictions.create</c>.
    /// </summary>
    public const string PredictionsCreate = "action.twitch.predictions.create";

    /// <summary>
    /// Permission key for <c>twitch.api.predictions.end</c>.
    /// </summary>
    public const string PredictionsEnd = "action.twitch.predictions.end";

    /// <summary>
    /// Permission key for <c>twitch.api.ads.start_commercial</c>.
    /// </summary>
    public const string AdsStartCommercial = "action.twitch.ads.start_commercial";

    /// <summary>
    /// Permission key for <c>twitch.api.ads.snooze_next</c>.
    /// </summary>
    public const string AdsSnoozeNext = "action.twitch.ads.snooze_next";

    /// <summary>
    /// Permission key for <c>twitch.api.raids.start</c>.
    /// </summary>
    public const string RaidsStart = "action.twitch.raids.start";

    /// <summary>
    /// Permission key for <c>twitch.api.raids.cancel</c>.
    /// </summary>
    public const string RaidsCancel = "action.twitch.raids.cancel";

    /// <summary>
    /// Permission key for <c>twitch.api.schedule.create_segment</c>.
    /// </summary>
    public const string ScheduleCreateSegment = "action.twitch.schedule.create_segment";

    /// <summary>
    /// Permission key for <c>twitch.api.schedule.update_segment</c>.
    /// </summary>
    public const string ScheduleUpdateSegment = "action.twitch.schedule.update_segment";

    /// <summary>
    /// Permission key for <c>twitch.api.schedule.delete_segment</c>.
    /// </summary>
    public const string ScheduleDeleteSegment = "action.twitch.schedule.delete_segment";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.update_settings</c>.
    /// </summary>
    public const string GuestStarUpdateSettings = "action.twitch.guest_star.update_settings";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.create_session</c>.
    /// </summary>
    public const string GuestStarCreateSession = "action.twitch.guest_star.create_session";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.end_session</c>.
    /// </summary>
    public const string GuestStarEndSession = "action.twitch.guest_star.end_session";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.send_invite</c>.
    /// </summary>
    public const string GuestStarSendInvite = "action.twitch.guest_star.send_invite";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.delete_invite</c>.
    /// </summary>
    public const string GuestStarDeleteInvite = "action.twitch.guest_star.delete_invite";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.assign_slot</c>.
    /// </summary>
    public const string GuestStarAssignSlot = "action.twitch.guest_star.assign_slot";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.update_slot</c>.
    /// </summary>
    public const string GuestStarUpdateSlot = "action.twitch.guest_star.update_slot";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.delete_slot</c>.
    /// </summary>
    public const string GuestStarDeleteSlot = "action.twitch.guest_star.delete_slot";

    /// <summary>
    /// Permission key for <c>twitch.api.guest_star.update_slot_settings</c>.
    /// </summary>
    public const string GuestStarUpdateSlotSettings = "action.twitch.guest_star.update_slot_settings";

    /// <summary>
    /// Permission key for <c>twitch.api.whispers.send</c>.
    /// </summary>
    public const string WhispersSend = "action.twitch.whispers.send";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all Twitch Action Block <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(ClipsCreate, "Twitch: Create Clip", "Allows executing the Twitch Create Clip Action Block.", _broadcasterAndModerator),
        CreateDescriptor(StreamsCreateMarker, "Twitch: Create Stream Marker", "Allows executing the Twitch Create Stream Marker Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelsModify, "Twitch: Modify Channel Information", "Allows executing the Twitch Modify Channel Information Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelsAddVip, "Twitch: Add Channel VIP", "Allows executing the Twitch Add Channel VIP Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(ChannelsRemoveVip, "Twitch: Remove Channel VIP", "Allows executing the Twitch Remove Channel VIP Action Block.", PlatformUserDesignations.Broadcaster),

        CreateDescriptor(ChannelPointsCreateReward, "Twitch: Create Custom Reward", "Allows executing the Twitch Create Custom Reward Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelPointsUpdateReward, "Twitch: Update Custom Reward", "Allows executing the Twitch Update Custom Reward Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelPointsDeleteReward, "Twitch: Delete Custom Reward", "Allows executing the Twitch Delete Custom Reward Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelPointsUpdateRedemption, "Twitch: Update Redemption Status", "Allows executing the Twitch Update Redemption Status Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelPointsSetEnabled, "Twitch: Set Custom Reward Enabled", "Allows executing the Twitch Set Custom Reward Enabled Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChannelPointsSetPaused, "Twitch: Set Custom Reward Paused", "Allows executing the Twitch Set Custom Reward Paused Action Block.", _broadcasterAndModerator),

        CreateDescriptor(ChatAnnounce, "Twitch: Send Chat Announcement", "Allows executing the Twitch Send Chat Announcement Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChatSendShoutout, "Twitch: Send Shoutout", "Allows executing the Twitch Send Shoutout Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChatUpdateSettings, "Twitch: Update Chat Settings", "Allows executing the Twitch Update Chat Settings Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChatPinMessage, "Twitch: Pin Chat Message", "Allows executing the Twitch Pin Chat Message Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChatUpdatePinnedMessage, "Twitch: Update Pinned Chat Message", "Allows executing the Twitch Update Pinned Chat Message Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ChatUnpinMessage, "Twitch: Unpin Chat Message", "Allows executing the Twitch Unpin Chat Message Action Block.", _broadcasterAndModerator),

        CreateDescriptor(ModerationBanUser, "Twitch: Ban or Timeout User", "Allows executing the Twitch Ban or Timeout User Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationUnbanUser, "Twitch: Unban User", "Allows executing the Twitch Unban User Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationWarnUser, "Twitch: Warn Chat User", "Allows executing the Twitch Warn Chat User Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationDeleteMessages, "Twitch: Delete Chat Messages", "Allows executing the Twitch Delete Chat Messages Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationUpdateShieldMode, "Twitch: Update Shield Mode Status", "Allows executing the Twitch Update Shield Mode Status Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationAddBlockedTerm, "Twitch: Add Blocked Term", "Allows executing the Twitch Add Blocked Term Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationRemoveBlockedTerm, "Twitch: Remove Blocked Term", "Allows executing the Twitch Remove Blocked Term Action Block.", _broadcasterAndModerator),
        CreateDescriptor(ModerationAddModerator, "Twitch: Add Channel Moderator", "Allows executing the Twitch Add Channel Moderator Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(ModerationRemoveModerator, "Twitch: Remove Channel Moderator", "Allows executing the Twitch Remove Channel Moderator Action Block.", PlatformUserDesignations.Broadcaster),

        CreateDescriptor(PollsCreate, "Twitch: Create Poll", "Allows executing the Twitch Create Poll Action Block.", _broadcasterAndModerator),
        CreateDescriptor(PollsEnd, "Twitch: End Poll", "Allows executing the Twitch End Poll Action Block.", _broadcasterAndModerator),
        CreateDescriptor(PredictionsCreate, "Twitch: Create Prediction", "Allows executing the Twitch Create Prediction Action Block.", _broadcasterAndModerator),
        CreateDescriptor(PredictionsEnd, "Twitch: End Prediction", "Allows executing the Twitch End Prediction Action Block.", _broadcasterAndModerator),

        CreateDescriptor(AdsStartCommercial, "Twitch: Start Commercial", "Allows executing the Twitch Start Commercial Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(AdsSnoozeNext, "Twitch: Snooze Next Ad", "Allows executing the Twitch Snooze Next Ad Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(RaidsStart, "Twitch: Start Raid", "Allows executing the Twitch Start Raid Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(RaidsCancel, "Twitch: Cancel Raid", "Allows executing the Twitch Cancel Raid Action Block.", PlatformUserDesignations.Broadcaster),

        CreateDescriptor(ScheduleCreateSegment, "Twitch: Create Schedule Segment", "Allows executing the Twitch Create Schedule Segment Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(ScheduleUpdateSegment, "Twitch: Update Schedule Segment", "Allows executing the Twitch Update Schedule Segment Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(ScheduleDeleteSegment, "Twitch: Delete Schedule Segment", "Allows executing the Twitch Delete Schedule Segment Action Block.", PlatformUserDesignations.Broadcaster),

        CreateDescriptor(GuestStarUpdateSettings, "Twitch: Update Guest Star Settings", "Allows executing the Twitch Update Guest Star Settings Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarCreateSession, "Twitch: Create Guest Star Session", "Allows executing the Twitch Create Guest Star Session Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarEndSession, "Twitch: End Guest Star Session", "Allows executing the Twitch End Guest Star Session Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarSendInvite, "Twitch: Send Guest Star Invite", "Allows executing the Twitch Send Guest Star Invite Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarDeleteInvite, "Twitch: Delete Guest Star Invite", "Allows executing the Twitch Delete Guest Star Invite Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarAssignSlot, "Twitch: Assign Guest Star Slot", "Allows executing the Twitch Assign Guest Star Slot Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarUpdateSlot, "Twitch: Update Guest Star Slot", "Allows executing the Twitch Update Guest Star Slot Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarDeleteSlot, "Twitch: Delete Guest Star Slot", "Allows executing the Twitch Delete Guest Star Slot Action Block.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(GuestStarUpdateSlotSettings, "Twitch: Update Guest Star Slot Settings", "Allows executing the Twitch Update Guest Star Slot Settings Action Block.", PlatformUserDesignations.Broadcaster),

        CreateDescriptor(WhispersSend, "Twitch: Send Whisper", "Allows executing the Twitch Send Whisper Action Block.", PlatformUserDesignations.Broadcaster),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all Twitch Action Block permission descriptors in <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The target <see cref="IPermissionRegistry"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public static void RegisterPermissions(IPermissionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        foreach (PermissionDescriptor descriptor in Descriptors)
        {
            registry.Register(descriptor);
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Creates an action-category <see cref="PermissionDescriptor"/> with the given metadata and default designation grants.
    /// </summary>
    /// <param name="key">The permission key.</param>
    /// <param name="displayName">The human-readable display name.</param>
    /// <param name="description">The permission description.</param>
    /// <param name="defaultAllowedDesignations">The default allowed platform designations.</param>
    /// <returns>The constructed <see cref="PermissionDescriptor"/>.</returns>
    private static PermissionDescriptor CreateDescriptor(
        string key,
        string displayName,
        string description,
        PlatformUserDesignations defaultAllowedDesignations) =>
        new(
            Key: key,
            Category: PermissionCategories.Actions,
            DisplayName: displayName,
            Description: description,
            IsGloballyGated: false,
            IsDangerousGlobalFeature: false,
            DefaultAllowedDesignations: defaultAllowedDesignations,
            DefaultState: PermissionState.Inherit);

    #endregion Private Methods
}
