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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Twitch.EventSub.Common;
using System.Globalization;
using TwitchChannelUpdate = StreamActions.Twitch.EventSub.Channel.Update;
using TwitchCheer = StreamActions.Twitch.EventSub.Channel.Cheer;
using TwitchFollow = StreamActions.Twitch.EventSub.Channel.Follow;
using TwitchModerate = StreamActions.Twitch.EventSub.Channel.Moderate.Moderate;
using TwitchRaid = StreamActions.Twitch.EventSub.Channel.Raid;
using TwitchRedemptionAdd = StreamActions.Twitch.EventSub.Channel.ChannelPointsCustomRewardRedemption.Add;
using TwitchStreamOffline = StreamActions.Twitch.EventSub.Stream.Offline;
using TwitchStreamOnline = StreamActions.Twitch.EventSub.Stream.Online;
using TwitchSubscribe = StreamActions.Twitch.EventSub.Channel.Subscribe;
using TwitchSubscriptionGift = StreamActions.Twitch.EventSub.Channel.Subscription.Gift;
using TwitchSubscriptionMessage = StreamActions.Twitch.EventSub.Channel.Subscription.Message;
using TwitchUnban = StreamActions.Twitch.EventSub.Channel.Unban;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Normalizes verified Twitch EventSub notifications into <see cref="NormalizedPlatformEvent"/> instances for
/// <see cref="IPlatformEventCoordinator"/> and publishes manual unban/untimeout strike forgiveness events onto <see cref="IEventBus"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="TwitchEventSubNotificationDispatcher"/> class.
/// </para>
/// </remarks>
/// <param name="eventCoordinator">Optional platform event coordinator.</param>
/// <param name="eventBus">Optional in-process event bus.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger instance.</param>
[method: ActivatorUtilitiesConstructor]
public sealed partial class TwitchEventSubNotificationDispatcher(
    IPlatformEventCoordinator? eventCoordinator = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null,
    ILogger<TwitchEventSubNotificationDispatcher>? logger = null)
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional platform event coordinator receiving normalized Twitch alerts and lifecycle events.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator = eventCoordinator;

    /// <summary>
    /// Optional domain event bus receiving <see cref="PlatformUserUnbannedEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider used when an EventSub payload omits an explicit timestamp.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger instance for notification normalization diagnostics.
    /// </summary>
    private readonly ILogger<TwitchEventSubNotificationDispatcher> _logger = logger ?? NullLogger<TwitchEventSubNotificationDispatcher>.Instance;

    #endregion Private Fields

    #region Public Methods

    /// <summary>
    /// Dispatches a verified Twitch EventSub notification to <see cref="IPlatformEventCoordinator"/> or <see cref="IEventBus"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier owning the subscription.</param>
    /// <param name="platformOrigin">The workspace origin role for normalized events.</param>
    /// <param name="eventData">The deserialized Twitch EventSub notification.</param>
    /// <param name="channelId">Optional fallback broadcaster channel ID.</param>
    /// <param name="channelLogin">Optional fallback broadcaster channel login.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    public async ValueTask DispatchAsync(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        IEventSubEvent eventData,
        string? channelId = null,
        string? channelLogin = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (eventData.Metadata?.MessageType is EventMetadata.MessageTypes.Revocation
            or EventMetadata.MessageTypes.SessionWelcome
            or EventMetadata.MessageTypes.SessionKeepAlive
            or EventMetadata.MessageTypes.SessionReconnect)
        {
            return;
        }

        DateTimeOffset defaultOccurredAt = ToUtcDateTimeOffset(eventData.Metadata?.MessageTimestamp, this._timeProvider.GetUtcNow());
        string messageId = eventData.Metadata?.MessageId?.ToString("D", CultureInfo.InvariantCulture)
            ?? Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);

        switch (eventData)
        {
            case EventSubEvent<TwitchUnban> unbanEvent when unbanEvent.Payload?.Event is { } unban:
                await this.PublishUnbanAsync(
                    workspaceId,
                    unban.UserId,
                    unban.ModeratorUserId,
                    defaultOccurredAt,
                    cancellationToken).ConfigureAwait(false);
                return;

            case EventSubEvent<TwitchModerate> moderateEvent when moderateEvent.Payload?.Event is { } moderate:
                string? unbannedUserId = null;
                if (moderate.Action == TwitchModerate.ModerationActions.Unban)
                {
                    unbannedUserId = moderate.Unban?.UserId;
                }
                else if (moderate.Action == TwitchModerate.ModerationActions.Untimeout)
                {
                    unbannedUserId = moderate.Untimeout?.UserId;
                }

                if (!string.IsNullOrWhiteSpace(unbannedUserId))
                {
                    await this.PublishUnbanAsync(
                        workspaceId,
                        unbannedUserId,
                        moderate.ModeratorUserId,
                        defaultOccurredAt,
                        cancellationToken).ConfigureAwait(false);
                }
                return;

            default:
                break;
        }

        NormalizedPlatformEvent? normalized = NormalizeEvent(
            workspaceId,
            platformOrigin,
            eventData,
            messageId,
            defaultOccurredAt,
            channelId ?? string.Empty,
            channelLogin ?? string.Empty);

        if (normalized is null)
        {
            LogUnsupportedNotificationType(this._logger, eventData.Metadata?.SubscriptionType ?? eventData.GetType().Name);
            return;
        }

        if (this._eventCoordinator is null)
        {
            LogMissingCoordinator(this._logger, workspaceId, normalized.EventType);
            return;
        }

        _ = await this._eventCoordinator.ProcessEventAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Publishes a manual unban or untimeout <see cref="PlatformUserUnbannedEvent"/> on <see cref="IEventBus"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformUserId">The unbanned Twitch user identifier.</param>
    /// <param name="moderatorUserId">The moderator user identifier, if available.</param>
    /// <param name="occurredAtUtc">The UTC timestamp of the event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    private async ValueTask PublishUnbanAsync(
        Guid workspaceId,
        string? platformUserId,
        string? moderatorUserId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(platformUserId) || this._eventBus is null)
        {
            return;
        }

        await this._eventBus.PublishAsync(
            new PlatformUserUnbannedEvent(
                workspaceId,
                _twitchPlatformId,
                platformUserId,
                moderatorUserId,
                IsManualUnbanOrUntimeout: true,
                occurredAtUtc),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Maps a supported Twitch EventSub notification into a <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="eventData">The deserialized Twitch EventSub notification.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="defaultOccurredAt">Fallback UTC timestamp from message metadata.</param>
    /// <param name="fallbackChannelId">Fallback broadcaster channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback broadcaster channel login.</param>
    /// <returns>A <see cref="NormalizedPlatformEvent"/>, or <see langword="null"/> if the event type is not normalized here.</returns>
    private static NormalizedPlatformEvent? NormalizeEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        IEventSubEvent eventData,
        string messageId,
        DateTimeOffset defaultOccurredAt,
        string fallbackChannelId,
        string fallbackChannelLogin) =>
        eventData switch
        {
            EventSubEvent<TwitchFollow> { Payload.Event: { } follow } => new NormalizedPlatformEvent(
                workspaceId,
                _twitchPlatformId,
                platformOrigin,
                ResolveChannelValue(follow.BroadcasterUserId, fallbackChannelId),
                ResolveChannelValue(follow.BroadcasterUserLogin, fallbackChannelLogin),
                messageId,
                "follow",
                ActorUserId: follow.UserId,
                ActorLogin: follow.UserLogin,
                ActorDisplayName: follow.UserName,
                OccurredAtUtc: ToUtcDateTimeOffset(follow.FollowedAt, defaultOccurredAt)),

            EventSubEvent<TwitchSubscribe> { Payload.Event: { } subscribe } => BuildSubscribeEvent(
                workspaceId,
                platformOrigin,
                subscribe,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchSubscriptionGift> { Payload.Event: { } gift } => BuildGiftEvent(
                workspaceId,
                platformOrigin,
                gift,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchSubscriptionMessage> { Payload.Event: { } resub } => BuildResubEvent(
                workspaceId,
                platformOrigin,
                resub,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchCheer> { Payload.Event: { } cheer } => BuildCheerEvent(
                workspaceId,
                platformOrigin,
                cheer,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchRaid> { Payload.Event: { } raid } => BuildRaidEvent(
                workspaceId,
                platformOrigin,
                raid,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchStreamOnline> { Payload.Event: { } online } => BuildStreamOnlineEvent(
                workspaceId,
                platformOrigin,
                online,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchStreamOffline> { Payload.Event: { } offline } => BuildStreamOfflineEvent(
                workspaceId,
                platformOrigin,
                offline,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchChannelUpdate> { Payload.Event: { } update } => BuildChannelUpdateEvent(
                workspaceId,
                platformOrigin,
                update,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchRedemptionAdd> { Payload.Event: { } redemption } => BuildRedemptionEvent(
                workspaceId,
                platformOrigin,
                redemption,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            _ => null,
        };

    /// <summary>
    /// Builds a normalized <c>subscribe</c> or <c>gift_sub</c> event from a Twitch <c>channel.subscribe</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="subscribe">The Twitch subscribe payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildSubscribeEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchSubscribe subscribe,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        bool isGift = subscribe.IsGift == true;
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "tier", FormatTier(subscribe.Tier));
        AddMetadata(metadata, "isGift", FormatBool(isGift));
        if (isGift)
        {
            AddMetadata(metadata, "recipientUserId", subscribe.UserId);
            AddMetadata(metadata, "recipientLogin", subscribe.UserLogin);
            AddMetadata(metadata, "recipientDisplayName", subscribe.UserName);
        }

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(subscribe.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(subscribe.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            isGift ? "gift_sub" : "subscribe",
            ActorUserId: isGift ? null : subscribe.UserId,
            ActorLogin: isGift ? null : subscribe.UserLogin,
            ActorDisplayName: isGift ? null : subscribe.UserName,
            TargetUserId: isGift ? subscribe.UserId : null,
            TargetLogin: isGift ? subscribe.UserLogin : null,
            TargetDisplayName: isGift ? subscribe.UserName : null,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>gift_sub</c> event from a Twitch <c>channel.subscription.gift</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="gift">The Twitch subscription gift payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildGiftEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchSubscriptionGift gift,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "total", gift.Total);
        AddMetadata(metadata, "tier", FormatTier(gift.Tier));
        AddMetadata(metadata, "cumulativeTotal", gift.CumulativeTotal);
        AddMetadata(metadata, "isAnonymous", FormatBool(gift.IsAnonymous));

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(gift.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(gift.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "gift_sub",
            ActorUserId: gift.UserId,
            ActorLogin: gift.UserLogin,
            ActorDisplayName: gift.UserName,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>resub</c> event from a Twitch <c>channel.subscription.message</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="resub">The Twitch resubscription message payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildResubEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchSubscriptionMessage resub,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "tier", FormatTier(resub.Tier));
        AddMetadata(metadata, "cumulativeMonths", resub.CumulativeMonths);
        AddMetadata(metadata, "streakMonths", resub.StreakMonths);
        AddMetadata(metadata, "durationMonths", resub.DurationMonths);

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(resub.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(resub.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "resub",
            ActorUserId: resub.UserId,
            ActorLogin: resub.UserLogin,
            ActorDisplayName: resub.UserName,
            ViewerMessageText: resub.MessageObject?.Text,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>cheer</c> event from a Twitch <c>channel.cheer</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="cheer">The Twitch cheer payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildCheerEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchCheer cheer,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "bits", cheer.Bits);
        AddMetadata(metadata, "isAnonymous", FormatBool(cheer.IsAnonymous));

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(cheer.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(cheer.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "cheer",
            ActorUserId: cheer.UserId,
            ActorLogin: cheer.UserLogin,
            ActorDisplayName: cheer.UserName,
            ViewerMessageText: cheer.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>raid</c> event from a Twitch <c>channel.raid</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="raid">The Twitch raid payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildRaidEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchRaid raid,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "viewers", raid.Viewers);

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(raid.ToBroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(raid.ToBroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "raid",
            ActorUserId: raid.FromBroadcasterUserId,
            ActorLogin: raid.FromBroadcasterUserLogin,
            ActorDisplayName: raid.FromBroadcasterUserName,
            TargetUserId: raid.ToBroadcasterUserId,
            TargetLogin: raid.ToBroadcasterUserLogin,
            TargetDisplayName: raid.ToBroadcasterUserName,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>stream.online</c> event from a Twitch <c>stream.online</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="online">The Twitch stream online payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="defaultOccurredAt">Fallback UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildStreamOnlineEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchStreamOnline online,
        string messageId,
        DateTimeOffset defaultOccurredAt,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "streamId", online.Id);
        AddMetadata(metadata, "streamType", FormatStreamType(online.TypeOfStream));

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(online.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(online.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "stream.online",
            OccurredAtUtc: ToUtcDateTimeOffset(online.StartedAt, defaultOccurredAt),
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>stream.offline</c> event from a Twitch <c>stream.offline</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="offline">The Twitch stream offline payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildStreamOfflineEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchStreamOffline offline,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "streamId", offline.Id);

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(offline.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(offline.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "stream.offline",
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>channel.update</c> event from a Twitch <c>channel.update</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="update">The Twitch channel update payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildChannelUpdateEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchChannelUpdate update,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "title", update.Title);
        AddMetadata(metadata, "categoryId", update.CategoryId);
        AddMetadata(metadata, "categoryName", update.CategoryName);
        AddMetadata(metadata, "language", update.Language);

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(update.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(update.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "channel.update",
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized <c>redemption</c> event from a Twitch <c>channel.channel_points_custom_reward_redemption.add</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="redemption">The Twitch custom reward redemption payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="defaultOccurredAt">Fallback UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildRedemptionEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchRedemptionAdd redemption,
        string messageId,
        DateTimeOffset defaultOccurredAt,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "redemptionId", redemption.Id?.ToString("D", CultureInfo.InvariantCulture));
        AddMetadata(metadata, "rewardId", redemption.Reward?.Id?.ToString("D", CultureInfo.InvariantCulture));
        AddMetadata(metadata, "rewardTitle", redemption.Reward?.Title);
        AddMetadata(metadata, "rewardCost", redemption.Reward?.Cost);
        AddMetadata(metadata, "rewardPrompt", redemption.Reward?.Prompt);

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(redemption.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(redemption.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "redemption",
            ActorUserId: redemption.UserId,
            ActorLogin: redemption.UserLogin,
            ActorDisplayName: redemption.UserName,
            ViewerMessageText: redemption.UserInput,
            OccurredAtUtc: ToUtcDateTimeOffset(redemption.RedeemedAt, defaultOccurredAt),
            Metadata: metadata);
    }

    /// <summary>
    /// Resolves a non-empty channel identifier or login, falling back to <paramref name="fallback"/>.
    /// </summary>
    /// <param name="primary">The value extracted from the Twitch payload.</param>
    /// <param name="fallback">The fallback value from the subscription context.</param>
    /// <returns>The resolved non-null string.</returns>
    private static string ResolveChannelValue(string? primary, string fallback) =>
        !string.IsNullOrWhiteSpace(primary) ? primary : fallback;

    /// <summary>
    /// Converts a nullable <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/> without depending on the local timezone.
    /// </summary>
    /// <param name="value">The nullable timestamp.</param>
    /// <param name="fallback">The fallback timestamp when <paramref name="value"/> is <see langword="null"/>.</param>
    /// <returns>A UTC <see cref="DateTimeOffset"/>.</returns>
    private static DateTimeOffset ToUtcDateTimeOffset(DateTime? value, DateTimeOffset fallback)
    {
        if (!value.HasValue)
        {
            return fallback;
        }

        DateTime dt = value.Value;
        return dt.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : dt.Kind == DateTimeKind.Local
                ? new DateTimeOffset(dt.ToUniversalTime(), TimeSpan.Zero)
                : new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);
    }

    /// <summary>
    /// Formats a Twitch subscription tier enum into its canonical string code.
    /// </summary>
    /// <param name="tier">The Twitch subscription tier.</param>
    /// <returns><c>1000</c>, <c>2000</c>, <c>3000</c>, or <see langword="null"/>.</returns>
    private static string? FormatTier(TwitchSubscribe.SubscriptionTiers? tier) => tier switch
    {
        TwitchSubscribe.SubscriptionTiers.Tier1 => "1000",
        TwitchSubscribe.SubscriptionTiers.Tier2 => "2000",
        TwitchSubscribe.SubscriptionTiers.Tier3 => "3000",
        _ => null,
    };

    /// <summary>
    /// Formats a Twitch <see cref="TwitchStreamOnline.StreamType"/> into its wire string.
    /// </summary>
    /// <param name="streamType">The stream type enum.</param>
    /// <returns>The lowercase wire string, or <see langword="null"/>.</returns>
    private static string? FormatStreamType(TwitchStreamOnline.StreamType? streamType) => streamType switch
    {
        TwitchStreamOnline.StreamType.Live => "live",
        TwitchStreamOnline.StreamType.Playlist => "playlist",
        TwitchStreamOnline.StreamType.WatchParty => "watch_party",
        TwitchStreamOnline.StreamType.Premiere => "premiere",
        TwitchStreamOnline.StreamType.Rerun => "rerun",
        _ => null,
    };

    /// <summary>
    /// Formats a nullable boolean as lowercase <c>true</c> or <c>false</c>.
    /// </summary>
    /// <param name="value">The nullable boolean value.</param>
    /// <returns><c>true</c>, <c>false</c>, or <see langword="null"/>.</returns>
    private static string? FormatBool(bool? value) =>
        value.HasValue ? (value.Value ? "true" : "false") : null;

    /// <summary>
    /// Adds a string metadata entry when <paramref name="value"/> is non-null.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The metadata key.</param>
    /// <param name="value">The optional metadata value.</param>
    private static void AddMetadata(Dictionary<string, string> metadata, string key, string? value)
    {
        if (value is not null)
        {
            metadata[key] = value;
        }
    }

    /// <summary>
    /// Adds an integer metadata entry using invariant formatting when <paramref name="value"/> has a value.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The metadata key.</param>
    /// <param name="value">The optional integer value.</param>
    private static void AddMetadata(Dictionary<string, string> metadata, string key, int? value)
    {
        if (value.HasValue)
        {
            metadata[key] = value.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Logs a debug message when an EventSub notification type has no normalization mapping.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="subscriptionType">The Twitch subscription type string.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignoring unmapped Twitch EventSub notification type '{SubscriptionType}'.")]
    private static partial void LogUnsupportedNotificationType(ILogger logger, string subscriptionType);

    /// <summary>
    /// Logs a warning when <see cref="IPlatformEventCoordinator"/> is unavailable to process a normalized Twitch event.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "No IPlatformEventCoordinator is registered to process Twitch event '{EventType}' for workspace {WorkspaceId}.")]
    private static partial void LogMissingCoordinator(ILogger logger, Guid workspaceId, string eventType);

    #endregion Private Methods
}
