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

using StreamActions.Abstractions.Actions;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Chat;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Moderation;
using StreamActions.Twitch.Api.Moderation.Objects;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Provides Twitch Chat and Moderation <see cref="IPlatformActionHandler"/> implementations.
/// </summary>
internal static class TwitchChatAndModerationActions
{
    #region Private Constants

    /// <summary>
    /// Hierarchical category path for Chat Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _chatCategoryPath = ["Twitch", "Api", "Chat"];

    /// <summary>
    /// Hierarchical category path for Moderation Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _moderationCategoryPath = ["Twitch", "Api", "Moderation"];

    #endregion Private Constants

    #region Internal Methods

    /// <summary>
    /// Creates all Chat and Moderation Action Block handlers.
    /// </summary>
    /// <returns>The Chat and Moderation action handlers.</returns>
    internal static IReadOnlyList<IPlatformActionHandler> CreateHandlers() =>
    [
        new SendChatAnnouncementActionHandler(),
        new SendShoutoutActionHandler(),
        new UpdateChatSettingsActionHandler(),
        new PinChatMessageActionHandler(),
        new UpdatePinnedChatMessageActionHandler(),
        new UnpinChatMessageActionHandler(),
        new BanUserActionHandler(),
        new UnbanUserActionHandler(),
        new WarnChatUserActionHandler(),
        new DeleteChatMessagesActionHandler(),
        new UpdateShieldModeStatusActionHandler(),
        new AddBlockedTermActionHandler(),
        new RemoveBlockedTermActionHandler(),
    ];

    #endregion Internal Methods

    #region Nested Chat Handlers

    /// <summary>
    /// Twitch action sending a highlighted chat announcement (<c>twitch.api.chat.announce</c>).
    /// </summary>
    private sealed class SendChatAnnouncementActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.chat.announce";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Send Chat Announcement";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChatAnnounce;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("message", "Announcement Message", ActionInputKind.TemplateString, IsRequired: true),
            new("color", "Highlight Color", ActionInputKind.SelectList, IsRequired: false, DefaultValue: "Primary", AllowedValues: ["Primary", "Blue", "Green", "Orange", "Purple"]),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string message = TwitchActionHelpers.GetRequiredString(resolvedParameters, "message");
                string? rawColor = TwitchActionHelpers.GetOptionalString(resolvedParameters, "color");
                Announcement.AnnouncementColor color = Announcement.AnnouncementColor.Primary;

                if (rawColor is not null
                    && (char.IsAsciiDigit(rawColor[0])
                        || !Enum.TryParse(rawColor, ignoreCase: true, out color)
                        || !Enum.IsDefined(color)))
                {
                    throw new ArgumentException($"Invalid announcement color '{rawColor}'.", nameof(resolvedParameters));
                }

                JsonApiResponse? rawResponse = await Announcement.SendChatAnnouncement(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    new Announcement
                    {
                        Message = message,
                        Color = color,
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return message;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action sending a shoutout to another broadcaster (<c>twitch.api.chat.send_shoutout</c>).
    /// </summary>
    private sealed class SendShoutoutActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.chat.send_shoutout";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Send Shoutout";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChatSendShoutout;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("toBroadcaster", "Target Broadcaster ID or Login", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string rawTarget = TwitchActionHelpers.GetRequiredString(resolvedParameters, "toBroadcaster");
                string toBroadcasterId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawTarget, "toBroadcaster", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await Shoutout.SendShoutout(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    toBroadcasterId,
                    lease.BroadcasterId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return toBroadcasterId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action updating chat room moderation settings (<c>twitch.api.chat.update_settings</c>).
    /// </summary>
    private sealed class UpdateChatSettingsActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.chat.update_settings";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Chat Settings";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChatUpdateSettings;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("emoteMode", "Emote-Only Mode", ActionInputKind.Boolean, IsRequired: false),
            new("followerMode", "Follower-Only Mode", ActionInputKind.Boolean, IsRequired: false),
            new("followerModeDuration", "Follower Duration Minutes", ActionInputKind.Integer, IsRequired: false),
            new("subscriberMode", "Subscriber-Only Mode", ActionInputKind.Boolean, IsRequired: false),
            new("slowMode", "Slow Mode", ActionInputKind.Boolean, IsRequired: false),
            new("slowModeWaitTime", "Slow Mode Wait Seconds", ActionInputKind.Integer, IsRequired: false),
            new("uniqueChatMode", "Unique Chat Mode", ActionInputKind.Boolean, IsRequired: false),
            new("nonModeratorChatDelay", "Non-Moderator Chat Delay", ActionInputKind.Boolean, IsRequired: false),
            new("nonModeratorChatDelayDuration", "Non-Moderator Chat Delay Seconds", ActionInputKind.Integer, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                bool? emoteMode = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "emoteMode");
                bool? followerMode = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "followerMode");
                int? followerModeDuration = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "followerModeDuration", min: 0, max: 129600);
                bool? subscriberMode = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "subscriberMode");
                bool? slowMode = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "slowMode");
                int? slowModeWaitTime = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "slowModeWaitTime", min: 3, max: 120);
                bool? uniqueChatMode = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "uniqueChatMode");
                bool? nonModeratorChatDelay = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "nonModeratorChatDelay");
                int? nonModeratorChatDelayDuration = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "nonModeratorChatDelayDuration", min: 2, max: 6);

                if (!emoteMode.HasValue
                    && !followerMode.HasValue
                    && !followerModeDuration.HasValue
                    && !subscriberMode.HasValue
                    && !slowMode.HasValue
                    && !slowModeWaitTime.HasValue
                    && !uniqueChatMode.HasValue
                    && !nonModeratorChatDelay.HasValue
                    && !nonModeratorChatDelayDuration.HasValue)
                {
                    throw new ArgumentException("At least one chat setting must be provided.", nameof(resolvedParameters));
                }

                ResponseData<ChatSettings>? rawResponse = await ChatSettings.UpdateChatSettings(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    new ChatSettings
                    {
                        EmoteMode = emoteMode,
                        FollowerMode = followerMode,
                        FollowerModeDuration = followerModeDuration,
                        SubscriberMode = subscriberMode,
                        SlowMode = slowMode,
                        SlowModeWaitTime = slowModeWaitTime,
                        UniqueChatMode = uniqueChatMode,
                        NonModeratorChatDelay = nonModeratorChatDelay,
                        NonModeratorChatDelayDuration = nonModeratorChatDelayDuration,
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return "updated";
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action pinning a chat message (<c>twitch.api.chat.pin_message</c>).
    /// </summary>
    private sealed class PinChatMessageActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.chat.pin_message";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Pin Chat Message";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChatPinMessage;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "pinnedMessageId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("messageId", "Message ID", ActionInputKind.TemplateString, IsRequired: true),
            new("durationSeconds", "Duration Seconds (30-1800)", ActionInputKind.Integer, IsRequired: false, DefaultValue: "30"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string messageId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "messageId");
                int durationSeconds = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "durationSeconds", min: 30, max: 1800) ?? 30;

                JsonApiResponse? rawResponse = await PinnedChatMessage.PinChatMessage(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    messageId,
                    durationSeconds).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return messageId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action updating the duration of a pinned chat message (<c>twitch.api.chat.update_pinned_message</c>).
    /// </summary>
    private sealed class UpdatePinnedChatMessageActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.chat.update_pinned_message";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Pinned Chat Message";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChatUpdatePinnedMessage;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "pinnedMessageId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("messageId", "Message ID", ActionInputKind.TemplateString, IsRequired: true),
            new("durationSeconds", "Duration Seconds (30-1800)", ActionInputKind.Integer, IsRequired: false, DefaultValue: "30"),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string messageId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "messageId");
                int durationSeconds = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "durationSeconds", min: 30, max: 1800) ?? 30;

                JsonApiResponse? rawResponse = await PinnedChatMessage.UpdatePinnedChatMessage(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    messageId,
                    durationSeconds).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return messageId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action unpinning a chat message (<c>twitch.api.chat.unpin_message</c>).
    /// </summary>
    private sealed class UnpinChatMessageActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.chat.unpin_message";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _chatCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Unpin Chat Message";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChatUnpinMessage;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("messageId", "Message ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string messageId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "messageId");

                JsonApiResponse? rawResponse = await PinnedChatMessage.UnpinChatMessage(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    messageId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return messageId;
            }, cancellationToken);
    }

    #endregion Nested Chat Handlers

    #region Nested Moderation Handlers

    /// <summary>
    /// Twitch action banning or timing out a user (<c>twitch.api.moderation.ban_user</c>).
    /// </summary>
    private sealed class BanUserActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.ban_user";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Ban or Timeout User";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationBanUser;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("user", "Target User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
            new("durationSeconds", "Duration Seconds (1-1209600, omit for permanent)", ActionInputKind.Integer, IsRequired: false),
            new("reason", "Reason (optional, max 500 chars)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string rawUser = TwitchActionHelpers.GetRequiredString(resolvedParameters, "user");
                int? durationSeconds = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "durationSeconds", min: 1, max: 1209600);
                string? reason = TwitchActionHelpers.GetOptionalString(resolvedParameters, "reason");
                if (reason is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(reason, 500, "reason");
                }

                string userId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawUser, "user", cancellationToken)
                    .ConfigureAwait(false);

                ResponseData<Ban>? rawResponse = await Ban.BanUser(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    new BanUserParameters
                    {
                        Data = new BanUserData
                        {
                            UserId = userId,
                            DurationSeconds = durationSeconds,
                            Reason = reason,
                        },
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action unbanning a user (<c>twitch.api.moderation.unban_user</c>).
    /// </summary>
    private sealed class UnbanUserActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.unban_user";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Unban User";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationUnbanUser;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("user", "Target User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string rawUser = TwitchActionHelpers.GetRequiredString(resolvedParameters, "user");
                string userId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawUser, "user", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await Ban.UnbanUser(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    userId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action issuing a chat warning to a user (<c>twitch.api.moderation.warn_user</c>).
    /// </summary>
    private sealed class WarnChatUserActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.warn_user";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Warn Chat User";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationWarnUser;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("user", "Target User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
            new("reason", "Warning Reason (max 500 chars)", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string rawUser = TwitchActionHelpers.GetRequiredString(resolvedParameters, "user");
                string reason = TwitchActionHelpers.GetRequiredString(resolvedParameters, "reason");
                TwitchActionHelpers.ValidateMaxLength(reason, 500, "reason");

                string userId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawUser, "user", cancellationToken)
                    .ConfigureAwait(false);

                ResponseData<Warning>? rawResponse = await Warning.WarnChatUser(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    new WarnChatUserParameters
                    {
                        Data = new WarnChatUserData
                        {
                            UserId = userId,
                            Reason = reason,
                        },
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action deleting a single message or all chat messages (<c>twitch.api.moderation.delete_messages</c>).
    /// </summary>
    private sealed class DeleteChatMessagesActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.delete_messages";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Delete Chat Messages";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationDeleteMessages;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("messageId", "Message ID (optional, omit to clear chat)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string? messageId = TwitchActionHelpers.GetOptionalString(resolvedParameters, "messageId");

                JsonApiResponse? rawResponse = await ChatMessage.DeleteChatMessages(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    messageId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return messageId ?? "all";
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action activating or deactivating Shield Mode (<c>twitch.api.moderation.update_shield_mode</c>).
    /// </summary>
    private sealed class UpdateShieldModeStatusActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.update_shield_mode";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Shield Mode Status";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationUpdateShieldMode;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("isActive", "Shield Mode Active", ActionInputKind.Boolean, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                bool isActive = TwitchActionHelpers.GetRequiredBool(resolvedParameters, "isActive");

                ResponseData<ShieldMode>? rawResponse = await ShieldMode.UpdateShieldModeStatus(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    new ShieldModeUpdateParameters
                    {
                        IsActive = isActive,
                    }).ConfigureAwait(false);

                ResponseData<ShieldMode> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                bool activeState = response.Data is { Count: > 0 } data && data[0].IsActive.HasValue
                    ? data[0].IsActive!.Value
                    : isActive;
                return activeState ? "true" : "false";
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action adding a blocked term to AutoMod (<c>twitch.api.moderation.add_blocked_term</c>).
    /// </summary>
    private sealed class AddBlockedTermActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.add_blocked_term";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Add Blocked Term";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationAddBlockedTerm;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "blockedTermId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("text", "Blocked Term (2-500 chars)", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string text = TwitchActionHelpers.GetRequiredString(resolvedParameters, "text");
                if (text.Length is < 2 or > 500)
                {
                    throw new ArgumentOutOfRangeException(nameof(resolvedParameters), text.Length, "Parameter 'text' must be between 2 and 500 characters.");
                }

                ResponseData<BlockedTerm>? rawResponse = await BlockedTerm.AddBlockedTerm(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    new AddBlockedTermParameters
                    {
                        Text = text,
                    }).ConfigureAwait(false);

                ResponseData<BlockedTerm> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action removing a blocked term from AutoMod (<c>twitch.api.moderation.remove_blocked_term</c>).
    /// </summary>
    private sealed class RemoveBlockedTermActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.remove_blocked_term";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Remove Blocked Term";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationRemoveBlockedTerm;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("termId", "Blocked Term ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string termId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "termId");

                JsonApiResponse? rawResponse = await BlockedTerm.RemoveBlockedTerm(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    termId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return termId;
            }, cancellationToken);
    }

    #endregion Nested Moderation Handlers
}
