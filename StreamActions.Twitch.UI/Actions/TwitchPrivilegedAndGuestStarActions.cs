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
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.GuestStar;
using StreamActions.Twitch.Api.Moderation.Objects;
using StreamActions.Twitch.Api.Schedule;
using StreamActions.Twitch.Api.Schedule.Objects;
using StreamActions.Twitch.Api.Whisper;
using System.Globalization;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Provides broadcaster-gated Twitch VIP, Moderator, Schedule, Guest Star, and Whisper <see cref="IPlatformActionHandler"/> implementations.
/// </summary>
internal static class TwitchPrivilegedAndGuestStarActions
{
    #region Private Constants

    /// <summary>
    /// Hierarchical category path for Channels Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _channelsCategoryPath = ["Twitch", "Api", "Channels"];

    /// <summary>
    /// Hierarchical category path for Moderation Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _moderationCategoryPath = ["Twitch", "Api", "Moderation"];

    /// <summary>
    /// Hierarchical category path for Schedule Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _scheduleCategoryPath = ["Twitch", "Api", "Schedule"];

    /// <summary>
    /// Hierarchical category path for Guest Star Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _guestStarCategoryPath = ["Twitch", "Api", "Guest Star"];

    /// <summary>
    /// Hierarchical category path for Whispers Action Blocks.
    /// </summary>
    private static readonly IReadOnlyList<string> _whispersCategoryPath = ["Twitch", "Api", "Whispers"];

    #endregion Private Constants

    #region Internal Methods

    /// <summary>
    /// Creates all broadcaster-gated VIP, Moderator, Schedule, Guest Star, and Whisper Action Block handlers.
    /// </summary>
    /// <returns>The privileged Twitch action handlers.</returns>
    internal static IReadOnlyList<IPlatformActionHandler> CreateHandlers() =>
    [
        new AddChannelVipActionHandler(),
        new RemoveChannelVipActionHandler(),
        new AddChannelModeratorActionHandler(),
        new RemoveChannelModeratorActionHandler(),
        new CreateScheduleSegmentActionHandler(),
        new UpdateScheduleSegmentActionHandler(),
        new DeleteScheduleSegmentActionHandler(),
        new UpdateGuestStarSettingsActionHandler(),
        new CreateGuestStarSessionActionHandler(),
        new EndGuestStarSessionActionHandler(),
        new SendGuestStarInviteActionHandler(),
        new DeleteGuestStarInviteActionHandler(),
        new AssignGuestStarSlotActionHandler(),
        new UpdateGuestStarSlotActionHandler(),
        new DeleteGuestStarSlotActionHandler(),
        new UpdateGuestStarSlotSettingsActionHandler(),
        new SendWhisperActionHandler(),
    ];

    #endregion Internal Methods

    #region Nested VIP & Moderator Handlers

    /// <summary>
    /// Twitch action granting VIP status to a user (<c>twitch.api.channels.add_vip</c>).
    /// </summary>
    private sealed class AddChannelVipActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channels.add_vip";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _channelsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Add Channel VIP";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelsAddVip;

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

                JsonApiResponse? rawResponse = await VIP
                    .AddChannelVIP(lease.TwitchSession, lease.BroadcasterId, userId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action revoking VIP status from a user (<c>twitch.api.channels.remove_vip</c>).
    /// </summary>
    private sealed class RemoveChannelVipActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channels.remove_vip";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _channelsCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Remove Channel VIP";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelsRemoveVip;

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

                JsonApiResponse? rawResponse = await VIP
                    .RemoveChannelVIP(lease.TwitchSession, lease.BroadcasterId, userId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action granting moderator status to a user (<c>twitch.api.moderation.add_moderator</c>).
    /// </summary>
    private sealed class AddChannelModeratorActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.add_moderator";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Add Channel Moderator";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationAddModerator;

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

                JsonApiResponse? rawResponse = await Moderator
                    .AddChannelModerator(lease.TwitchSession, lease.BroadcasterId, userId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action revoking moderator status from a user (<c>twitch.api.moderation.remove_moderator</c>).
    /// </summary>
    private sealed class RemoveChannelModeratorActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.moderation.remove_moderator";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _moderationCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Remove Channel Moderator";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ModerationRemoveModerator;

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

                JsonApiResponse? rawResponse = await Moderator
                    .RemoveChannelModerator(lease.TwitchSession, lease.BroadcasterId, userId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return userId;
            }, cancellationToken);
    }

    #endregion Nested VIP & Moderator Handlers

    #region Nested Schedule Handlers

    /// <summary>
    /// Twitch action creating a channel stream schedule segment (<c>twitch.api.schedule.create_segment</c>).
    /// </summary>
    private sealed class CreateScheduleSegmentActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.schedule.create_segment";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _scheduleCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Create Schedule Segment";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ScheduleCreateSegment;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "segmentId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("startTime", "Start Time (UTC ISO-8601)", ActionInputKind.DateTime, IsRequired: true),
            new("timezone", "IANA Timezone (for example, America/New_York)", ActionInputKind.TemplateString, IsRequired: true),
            new("duration", "Duration Minutes (30-1380)", ActionInputKind.Integer, IsRequired: true),
            new("isRecurring", "Recurring Weekly", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "false"),
            new("categoryId", "Category / Game ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("title", "Segment Title (optional, max 140 chars)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                DateTime startTime = TwitchActionHelpers.GetRequiredUtcDateTime(resolvedParameters, "startTime");
                string timezone = TwitchActionHelpers.GetRequiredString(resolvedParameters, "timezone");
                int duration = TwitchActionHelpers.GetRequiredInt(resolvedParameters, "duration", min: 30, max: 1380);
                bool? isRecurring = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isRecurring");
                string? categoryId = TwitchActionHelpers.GetOptionalString(resolvedParameters, "categoryId");
                string? title = TwitchActionHelpers.GetOptionalString(resolvedParameters, "title");
                if (title is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(title, 140, "title");
                }

                ResponseDataObject<ChannelSchedule>? rawResponse = await ChannelSchedule.CreateChannelStreamScheduleSegment(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    new CreateChannelStreamScheduleSegmentParameters
                    {
                        StartTime = startTime,
                        Timezone = timezone,
                        Duration = duration.ToString(CultureInfo.InvariantCulture),
                        IsRecurring = isRecurring,
                        CategoryId = categoryId,
                        Title = title,
                    }).ConfigureAwait(false);

                ResponseDataObject<ChannelSchedule> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data?.Segments is { Count: > 0 } segments ? segments[0].Id : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action updating a channel stream schedule segment (<c>twitch.api.schedule.update_segment</c>).
    /// </summary>
    private sealed class UpdateScheduleSegmentActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.schedule.update_segment";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _scheduleCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Schedule Segment";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ScheduleUpdateSegment;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "segmentId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("segmentId", "Schedule Segment ID", ActionInputKind.TemplateString, IsRequired: true),
            new("startTime", "Start Time (UTC ISO-8601, optional)", ActionInputKind.DateTime, IsRequired: false),
            new("duration", "Duration Minutes (30-1380, optional)", ActionInputKind.Integer, IsRequired: false),
            new("categoryId", "Category / Game ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("title", "Segment Title (optional, max 140 chars)", ActionInputKind.TemplateString, IsRequired: false),
            new("isCanceled", "Cancel Segment (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("timezone", "IANA Timezone (optional)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string segmentId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "segmentId");
                DateTime? startTime = TwitchActionHelpers.GetOptionalUtcDateTime(resolvedParameters, "startTime");
                int? duration = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "duration", min: 30, max: 1380);
                string? categoryId = TwitchActionHelpers.GetOptionalString(resolvedParameters, "categoryId");
                string? title = TwitchActionHelpers.GetOptionalString(resolvedParameters, "title");
                if (title is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(title, 140, "title");
                }

                bool? isCanceled = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isCanceled");
                string? timezone = TwitchActionHelpers.GetOptionalString(resolvedParameters, "timezone");

                if (!startTime.HasValue
                    && !duration.HasValue
                    && categoryId is null
                    && title is null
                    && !isCanceled.HasValue
                    && timezone is null)
                {
                    throw new ArgumentException("At least one schedule segment field must be provided.", nameof(resolvedParameters));
                }

                ResponseDataObject<ChannelSchedule>? rawResponse = await ChannelSchedule.UpdateChannelStreamScheduleSegment(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    segmentId,
                    new UpdateChannelStreamScheduleSegmentParameters
                    {
                        StartTime = startTime,
                        Duration = duration?.ToString(CultureInfo.InvariantCulture),
                        CategoryId = categoryId,
                        Title = title,
                        IsCanceled = isCanceled,
                        Timezone = timezone,
                    }).ConfigureAwait(false);

                ResponseDataObject<ChannelSchedule> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data?.Segments is { Count: > 0 } segments ? segments[0].Id ?? segmentId : segmentId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action deleting a channel stream schedule segment (<c>twitch.api.schedule.delete_segment</c>).
    /// </summary>
    private sealed class DeleteScheduleSegmentActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.schedule.delete_segment";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _scheduleCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Delete Schedule Segment";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ScheduleDeleteSegment;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("segmentId", "Schedule Segment ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string segmentId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "segmentId");

                JsonApiResponse? rawResponse = await ChannelSchedule
                    .DeleteChannelStreamScheduleSegment(lease.TwitchSession, lease.BroadcasterId, segmentId)
                    .ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return segmentId;
            }, cancellationToken);
    }

    #endregion Nested Schedule Handlers

    #region Nested Guest Star Handlers

    /// <summary>
    /// Twitch action updating channel Guest Star settings (<c>twitch.api.guest_star.update_settings</c>).
    /// </summary>
    private sealed class UpdateGuestStarSettingsActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.update_settings";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Guest Star Settings";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarUpdateSettings;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("isModeratorSendLiveEnabled", "Allow Moderators to Send Guests Live", ActionInputKind.Boolean, IsRequired: false),
            new("slotCount", "Slot Count (1-6)", ActionInputKind.Integer, IsRequired: false),
            new("isBrowserSourceAudioEnabled", "Enable Browser Source Audio", ActionInputKind.Boolean, IsRequired: false),
            new("groupLayout", "Group Layout", ActionInputKind.SelectList, IsRequired: false, AllowedValues: ["Tiled", "Screenshare"]),
            new("regenerateBrowserSources", "Regenerate Browser Source Token", ActionInputKind.Boolean, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                bool? modSendLive = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isModeratorSendLiveEnabled");
                int? slotCount = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "slotCount", min: 1, max: 6);
                bool? browserAudio = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isBrowserSourceAudioEnabled");
                string? rawLayout = TwitchActionHelpers.GetOptionalString(resolvedParameters, "groupLayout");
                ChannelGuestStarSettings.GuestStarGroupLayout? layout = null;

                if (rawLayout is not null)
                {
                    if (char.IsAsciiDigit(rawLayout[0])
                        || !Enum.TryParse(rawLayout, ignoreCase: true, out ChannelGuestStarSettings.GuestStarGroupLayout parsedLayout)
                        || !Enum.IsDefined(parsedLayout))
                    {
                        throw new ArgumentException($"Invalid Guest Star group layout '{rawLayout}'.", nameof(resolvedParameters));
                    }

                    layout = parsedLayout;
                }

                bool? regenerate = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "regenerateBrowserSources");

                if (!modSendLive.HasValue
                    && !slotCount.HasValue
                    && !browserAudio.HasValue
                    && !layout.HasValue
                    && !regenerate.HasValue)
                {
                    throw new ArgumentException("At least one Guest Star setting must be provided.", nameof(resolvedParameters));
                }

                JsonApiResponse? rawResponse = await ChannelGuestStarSettings.UpdateChannelGuestStarSettings(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    new ChannelGuestStarSettingsUpdateParameters
                    {
                        IsModeratorSendLiveEnabled = modSendLive,
                        SlotCount = slotCount,
                        IsBrowserSourceAudioEnabled = browserAudio,
                        GroupLayout = layout,
                        RegenerateBrowserSources = regenerate,
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return "updated";
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action creating a Guest Star session (<c>twitch.api.guest_star.create_session</c>).
    /// </summary>
    private sealed class CreateGuestStarSessionActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.create_session";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Create Guest Star Session";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarCreateSession;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "sessionId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters => [];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                ResponseData<GuestStarSession>? rawResponse = await GuestStarSession
                    .CreateGuestStarSession(lease.TwitchSession, lease.BroadcasterId)
                    .ConfigureAwait(false);

                ResponseData<GuestStarSession> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action ending a Guest Star session (<c>twitch.api.guest_star.end_session</c>).
    /// </summary>
    private sealed class EndGuestStarSessionActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.end_session";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "End Guest Star Session";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarEndSession;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");

                ResponseData<GuestStarSession>? rawResponse = await GuestStarSession
                    .EndGuestStarSession(lease.TwitchSession, lease.BroadcasterId, sessionId)
                    .ConfigureAwait(false);

                ResponseData<GuestStarSession> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id ?? sessionId : sessionId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action sending a Guest Star invite (<c>twitch.api.guest_star.send_invite</c>).
    /// </summary>
    private sealed class SendGuestStarInviteActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.send_invite";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Send Guest Star Invite";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarSendInvite;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
            new("guest", "Guest User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");
                string rawGuest = TwitchActionHelpers.GetRequiredString(resolvedParameters, "guest", fallbackKey: "guestId");
                string guestId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawGuest, "guest", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await GuestStarInvite.SendGuestStarInvite(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    sessionId,
                    guestId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return guestId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action revoking a Guest Star invite (<c>twitch.api.guest_star.delete_invite</c>).
    /// </summary>
    private sealed class DeleteGuestStarInviteActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.delete_invite";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Delete Guest Star Invite";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarDeleteInvite;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
            new("guest", "Guest User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");
                string rawGuest = TwitchActionHelpers.GetRequiredString(resolvedParameters, "guest", fallbackKey: "guestId");
                string guestId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawGuest, "guest", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await GuestStarInvite.DeleteGuestStarInvite(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    sessionId,
                    guestId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return guestId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action assigning a guest to a Guest Star slot (<c>twitch.api.guest_star.assign_slot</c>).
    /// </summary>
    private sealed class AssignGuestStarSlotActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.assign_slot";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Assign Guest Star Slot";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarAssignSlot;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
            new("guest", "Guest User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
            new("slotId", "Slot ID", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");
                string rawGuest = TwitchActionHelpers.GetRequiredString(resolvedParameters, "guest", fallbackKey: "guestId");
                string slotId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "slotId");
                string guestId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawGuest, "guest", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await GuestStarSlot.AssignGuestStarSlot(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    sessionId,
                    guestId,
                    slotId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return slotId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action moving or swapping a Guest Star slot assignment (<c>twitch.api.guest_star.update_slot</c>).
    /// </summary>
    private sealed class UpdateGuestStarSlotActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.update_slot";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Guest Star Slot";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarUpdateSlot;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
            new("sourceSlotId", "Source Slot ID", ActionInputKind.TemplateString, IsRequired: true),
            new("destinationSlotId", "Destination Slot ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");
                string sourceSlotId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sourceSlotId");
                string? destinationSlotId = TwitchActionHelpers.GetOptionalString(resolvedParameters, "destinationSlotId");

                JsonApiResponse? rawResponse = await GuestStarSlot.UpdateGuestStarSlot(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    sessionId,
                    sourceSlotId,
                    destinationSlotId).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return destinationSlotId ?? sourceSlotId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action removing a guest from a Guest Star slot (<c>twitch.api.guest_star.delete_slot</c>).
    /// </summary>
    private sealed class DeleteGuestStarSlotActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.delete_slot";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Delete Guest Star Slot";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarDeleteSlot;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
            new("guest", "Guest User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
            new("slotId", "Slot ID", ActionInputKind.TemplateString, IsRequired: true),
            new("shouldReinviteGuest", "Reinvite Guest to Queue (optional)", ActionInputKind.Boolean, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");
                string rawGuest = TwitchActionHelpers.GetRequiredString(resolvedParameters, "guest", fallbackKey: "guestId");
                string slotId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "slotId");
                bool? shouldReinvite = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "shouldReinviteGuest");
                string guestId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawGuest, "guest", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await GuestStarSlot.DeleteGuestStarSlot(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    sessionId,
                    guestId,
                    slotId,
                    shouldReinvite).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return slotId;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action updating media settings for a Guest Star slot (<c>twitch.api.guest_star.update_slot_settings</c>).
    /// </summary>
    private sealed class UpdateGuestStarSlotSettingsActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.guest_star.update_slot_settings";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _guestStarCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Update Guest Star Slot Settings";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.GuestStarUpdateSlotSettings;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("sessionId", "Guest Star Session ID", ActionInputKind.TemplateString, IsRequired: true),
            new("slotId", "Slot ID", ActionInputKind.TemplateString, IsRequired: true),
            new("isAudioEnabled", "Audio Enabled (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("isVideoEnabled", "Video Enabled (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("isLive", "Is Live (optional)", ActionInputKind.Boolean, IsRequired: false),
            new("volume", "Audio Volume (0-100, optional)", ActionInputKind.Integer, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string sessionId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "sessionId");
                string slotId = TwitchActionHelpers.GetRequiredString(resolvedParameters, "slotId");
                bool? isAudioEnabled = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isAudioEnabled");
                bool? isVideoEnabled = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isVideoEnabled");
                bool? isLive = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isLive");
                int? volume = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "volume", min: 0, max: 100);

                if (!isAudioEnabled.HasValue && !isVideoEnabled.HasValue && !isLive.HasValue && !volume.HasValue)
                {
                    throw new ArgumentException("At least one Guest Star slot setting must be provided.", nameof(resolvedParameters));
                }

                JsonApiResponse? rawResponse = await GuestStarSlot.UpdateGuestStarSlotSettings(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    lease.BroadcasterId,
                    sessionId,
                    slotId,
                    isAudioEnabled,
                    isVideoEnabled,
                    isLive,
                    volume).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return slotId;
            }, cancellationToken);
    }

    #endregion Nested Guest Star Handlers

    #region Nested Whispers Handler

    /// <summary>
    /// Twitch action sending a whisper message to another user (<c>twitch.api.whispers.send</c>).
    /// </summary>
    private sealed class SendWhisperActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.whispers.send";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => _whispersCategoryPath;

        /// <inheritdoc/>
        public string DisplayName => "Send Whisper";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.WhispersSend;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("toUser", "Recipient User ID or Login", ActionInputKind.TemplateString, IsRequired: true),
            new("message", "Whisper Message", ActionInputKind.TemplateString, IsRequired: true),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string rawRecipient = TwitchActionHelpers.GetRequiredString(resolvedParameters, "toUser");
                string message = TwitchActionHelpers.GetRequiredString(resolvedParameters, "message");
                string toUserId = await TwitchActionHelpers
                    .ResolveUserIdAsync(lease, rawRecipient, "toUser", cancellationToken)
                    .ConfigureAwait(false);

                JsonApiResponse? rawResponse = await Whisper.SendWhisper(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    toUserId,
                    new Whisper
                    {
                        Message = message,
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return toUserId;
            }, cancellationToken);
    }

    #endregion Nested Whispers Handler
}
