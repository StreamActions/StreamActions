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
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.EventSub.Common;
using System.Collections.Concurrent;
using System.Globalization;
using TwitchChannelChatBadge = StreamActions.Twitch.EventSub.Channel.Chat.Objects.Badge;
using TwitchChannelChatMessage = StreamActions.Twitch.EventSub.Channel.Chat.Message;
using TwitchChannelUpdate = StreamActions.Twitch.EventSub.Channel.Update;
using TwitchCharityAmount = StreamActions.Twitch.EventSub.Channel.CharityCampaign.Objects.Amount;
using TwitchCharityCampaignProgress = StreamActions.Twitch.EventSub.Channel.CharityCampaign.CampaignProgress;
using TwitchCharityCampaignStart = StreamActions.Twitch.EventSub.Channel.CharityCampaign.CampaignStart;
using TwitchCharityCampaignStop = StreamActions.Twitch.EventSub.Channel.CharityCampaign.CampaignStop;
using TwitchCharityDonate = StreamActions.Twitch.EventSub.Channel.CharityCampaign.Donate;
using TwitchCheer = StreamActions.Twitch.EventSub.Channel.Cheer;
using TwitchConduitShardDisabled = StreamActions.Twitch.EventSub.Conduit.Shard.Disabled;
using TwitchFollow = StreamActions.Twitch.EventSub.Channel.Follow;
using TwitchModerate = StreamActions.Twitch.EventSub.Channel.Moderate.Moderate;
using TwitchRaid = StreamActions.Twitch.EventSub.Channel.Raid;
using TwitchRedemptionAdd = StreamActions.Twitch.EventSub.Channel.ChannelPointsCustomRewardRedemption.Add;
using TwitchStreamOffline = StreamActions.Twitch.EventSub.Stream.Offline;
using TwitchStreamOnline = StreamActions.Twitch.EventSub.Stream.Online;
using TwitchSubscribe = StreamActions.Twitch.EventSub.Channel.Subscribe;
using TwitchSubscriptionGift = StreamActions.Twitch.EventSub.Channel.Subscription.Gift;
using TwitchSubscriptionMessage = StreamActions.Twitch.EventSub.Channel.Subscription.Message;
using TwitchSuspiciousUserMessage = StreamActions.Twitch.EventSub.Channel.SuspiciousUser.MessageEvent;
using TwitchUnban = StreamActions.Twitch.EventSub.Channel.Unban;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Represents a resolved workspace routing destination for an EventSub notification.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="PlatformOrigin">The workspace event origin role.</param>
/// <param name="ChannelId">The Twitch broadcaster channel identifier.</param>
/// <param name="ChannelLogin">The Twitch broadcaster login name.</param>
public sealed record TwitchEventSubRouteTarget(
    Guid WorkspaceId,
    PlatformEventOrigin PlatformOrigin,
    string ChannelId,
    string ChannelLogin);

/// <summary>
/// Normalizes verified Twitch EventSub notifications into <see cref="NormalizedPlatformEvent"/> instances for
/// <see cref="IPlatformEventCoordinator"/>, routes inbound chat messages into <see cref="IInboundChatMessageIngress"/>,
/// and publishes unban forgiveness and suspicious-user events onto <see cref="IEventBus"/>.
/// </summary>
public sealed partial class TwitchEventSubNotificationDispatcher
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IInboundChatMessageIngress"/> lazily,
    /// breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional explicit inbound chat message ingress used primarily in unit tests.
    /// </summary>
    private readonly IInboundChatMessageIngress? _chatIngress;

    /// <summary>
    /// Optional explicit callback invoked when a <c>conduit.shard.disabled</c> notification arrives.
    /// </summary>
    private readonly Func<Guid, string, ConduitShard.ShardStatus?, CancellationToken, ValueTask>? _shardDisabledCallback;

    /// <summary>
    /// Optional explicit callback invoked when a subscription revocation notification arrives.
    /// </summary>
    private readonly Func<Guid?, EventSubSubscription?, CancellationToken, ValueTask>? _revocationCallback;

    /// <summary>
    /// Optional explicit workspace platform registry used primarily in unit tests.
    /// </summary>
    private readonly IWorkspacePlatformRegistry? _workspacePlatformRegistry;

    /// <summary>
    /// Cached subscription-ID-to-workspace routes populated for Webhook and Conduit subscriptions.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, TwitchEventSubRouteTarget> _subscriptionRoutes = new();

    /// <summary>
    /// Cached broadcaster-to-workspace routes keyed by normalized <c>(ClientId, BroadcasterUserId)</c> pairs.
    /// </summary>
    private readonly ConcurrentDictionary<BroadcasterRouteKey, ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>> _broadcasterRoutes = new();

    /// <summary>
    /// Optional platform event coordinator receiving normalized Twitch alerts and lifecycle events.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Optional domain event bus receiving <see cref="PlatformUserUnbannedEvent"/> and
    /// <see cref="PlatformSuspiciousUserMessageEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Time provider used when an EventSub payload omits an explicit timestamp.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for notification normalization diagnostics.
    /// </summary>
    private readonly ILogger<TwitchEventSubNotificationDispatcher> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventSubNotificationDispatcher"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of <see cref="IInboundChatMessageIngress"/> and <see cref="IPlatformEventCoordinator"/>.</param>
    /// <param name="eventBus">Optional in-process event bus.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchEventSubNotificationDispatcher(
        IServiceProvider serviceProvider,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<TwitchEventSubNotificationDispatcher>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        this._serviceProvider = serviceProvider;
        this._eventBus = eventBus;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<TwitchEventSubNotificationDispatcher>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventSubNotificationDispatcher"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="eventCoordinator">Optional platform event coordinator.</param>
    /// <param name="eventBus">Optional in-process event bus.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="chatIngress">Optional explicit inbound chat message ingress.</param>
    /// <param name="shardDisabledCallback">Optional callback invoked on <c>conduit.shard.disabled</c> notifications.</param>
    /// <param name="revocationCallback">Optional callback invoked on EventSub revocation messages.</param>
    /// <param name="workspacePlatformRegistry">Optional workspace platform registry for uncached broadcaster lookups.</param>
    internal TwitchEventSubNotificationDispatcher(
        IPlatformEventCoordinator? eventCoordinator = null,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<TwitchEventSubNotificationDispatcher>? logger = null,
        IInboundChatMessageIngress? chatIngress = null,
        Func<Guid, string, ConduitShard.ShardStatus?, CancellationToken, ValueTask>? shardDisabledCallback = null,
        Func<Guid?, EventSubSubscription?, CancellationToken, ValueTask>? revocationCallback = null,
        IWorkspacePlatformRegistry? workspacePlatformRegistry = null)
    {
        this._eventCoordinator = eventCoordinator;
        this._eventBus = eventBus;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<TwitchEventSubNotificationDispatcher>.Instance;
        this._chatIngress = chatIngress;
        this._shardDisabledCallback = shardDisabledCallback;
        this._revocationCallback = revocationCallback;
        this._workspacePlatformRegistry = workspacePlatformRegistry;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Registers a subscription-ID-to-workspace routing entry for Conduit or Webhook notification delivery.
    /// </summary>
    /// <param name="subscriptionId">The Twitch EventSub subscription identifier.</param>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role for normalized events.</param>
    /// <param name="channelId">The Twitch broadcaster channel identifier.</param>
    /// <param name="channelLogin">The Twitch broadcaster login name.</param>
    /// <param name="clientId">Optional Twitch application client identifier scoping this route.</param>
    public void RegisterSubscriptionRoute(
        Guid subscriptionId,
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelId,
        string channelLogin,
        string? clientId = null)
    {
        if (subscriptionId == Guid.Empty || workspaceId == Guid.Empty)
        {
            return;
        }

        string normalizedChannelId = channelId?.Trim() ?? string.Empty;
        TwitchEventSubRouteTarget target = new(workspaceId, platformOrigin, normalizedChannelId, channelLogin?.Trim() ?? string.Empty);
        this._subscriptionRoutes[subscriptionId] = target;

        if (!string.IsNullOrWhiteSpace(normalizedChannelId))
        {
            this.RegisterBroadcasterRoute(normalizedChannelId, workspaceId, platformOrigin, target.ChannelLogin, clientId);
        }
    }

    /// <summary>
    /// Removes a previously registered subscription-ID routing entry.
    /// </summary>
    /// <param name="subscriptionId">The Twitch EventSub subscription identifier.</param>
    public void UnregisterSubscriptionRoute(Guid subscriptionId)
    {
        if (subscriptionId != Guid.Empty)
        {
            _ = this._subscriptionRoutes.TryRemove(subscriptionId, out _);
        }
    }

    /// <summary>
    /// Registers a broadcaster-to-workspace routing entry used to fan out Conduit notifications to matching workspaces.
    /// </summary>
    /// <param name="broadcasterUserId">The Twitch broadcaster user identifier.</param>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role for normalized events.</param>
    /// <param name="channelLogin">The Twitch broadcaster login name.</param>
    /// <param name="clientId">Optional Twitch application client identifier scoping this route.</param>
    public void RegisterBroadcasterRoute(
        string broadcasterUserId,
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string channelLogin,
        string? clientId = null)
    {
        if (string.IsNullOrWhiteSpace(broadcasterUserId) || workspaceId == Guid.Empty)
        {
            return;
        }

        string normalizedBroadcaster = broadcasterUserId.Trim();
        string normalizedClient = clientId?.Trim() ?? string.Empty;
        TwitchEventSubRouteTarget target = new(workspaceId, platformOrigin, normalizedBroadcaster, channelLogin?.Trim() ?? string.Empty);

        ConcurrentDictionary<Guid, TwitchEventSubRouteTarget> scopedMap = this._broadcasterRoutes.GetOrAdd(
            new BroadcasterRouteKey(normalizedClient, normalizedBroadcaster),
            static _ => new ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>());
        scopedMap[workspaceId] = target;

        if (!string.IsNullOrEmpty(normalizedClient))
        {
            ConcurrentDictionary<Guid, TwitchEventSubRouteTarget> fallbackMap = this._broadcasterRoutes.GetOrAdd(
                new BroadcasterRouteKey(string.Empty, normalizedBroadcaster),
                static _ => new ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>());
            fallbackMap[workspaceId] = target;
        }
    }

    /// <summary>
    /// Removes a previously registered broadcaster-to-workspace routing entry.
    /// </summary>
    /// <param name="broadcasterUserId">The Twitch broadcaster user identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="clientId">Optional Twitch application client identifier scoping the route.</param>
    public void UnregisterBroadcasterRoute(string broadcasterUserId, Guid workspaceId, string? clientId = null)
    {
        if (string.IsNullOrWhiteSpace(broadcasterUserId) || workspaceId == Guid.Empty)
        {
            return;
        }

        string normalizedBroadcaster = broadcasterUserId.Trim();
        string normalizedClient = clientId?.Trim() ?? string.Empty;

        if (this._broadcasterRoutes.TryGetValue(new BroadcasterRouteKey(normalizedClient, normalizedBroadcaster), out ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>? scopedMap))
        {
            _ = scopedMap.TryRemove(workspaceId, out _);
            if (scopedMap.IsEmpty)
            {
                _ = this._broadcasterRoutes.TryRemove(new BroadcasterRouteKey(normalizedClient, normalizedBroadcaster), out _);
            }
        }

        if (!string.IsNullOrEmpty(normalizedClient)
            && this._broadcasterRoutes.TryGetValue(new BroadcasterRouteKey(string.Empty, normalizedBroadcaster), out ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>? fallbackMap))
        {
            _ = fallbackMap.TryRemove(workspaceId, out _);
            if (fallbackMap.IsEmpty)
            {
                _ = this._broadcasterRoutes.TryRemove(new BroadcasterRouteKey(string.Empty, normalizedBroadcaster), out _);
            }
        }
    }

    /// <summary>
    /// Forwards a Twitch EventSub revocation notification to <see cref="TwitchEventSubTransportSynchronizer"/> or the configured test callback.
    /// </summary>
    /// <param name="workspaceId">Optional resolved workspace identifier owning the revoked subscription.</param>
    /// <param name="subscription">The revoked subscription payload, if available.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous revocation handling operation.</returns>
    public async ValueTask DispatchRevocationAsync(
        Guid? workspaceId,
        EventSubSubscription? subscription,
        CancellationToken cancellationToken = default)
    {
        if (subscription?.Id is Guid subId && subId != Guid.Empty)
        {
            _ = this._subscriptionRoutes.TryRemove(subId, out _);
        }

        if (this._revocationCallback is not null)
        {
            await this._revocationCallback(workspaceId, subscription, cancellationToken).ConfigureAwait(false);
            return;
        }

        TwitchEventSubTransportSynchronizer? synchronizer = this._serviceProvider?.GetService<TwitchEventSubTransportSynchronizer>();
        if (synchronizer is not null)
        {
            await synchronizer.HandleRevocationAsync(workspaceId, subscription, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Dispatches a verified notification or revocation arriving over a shared Twitch EventSub Conduit,
    /// routing <c>conduit.shard.disabled</c> directly to <see cref="TwitchConduitCoordinator"/> and resolving matching workspaces by subscription ID or broadcaster user ID.
    /// </summary>
    /// <param name="conduitId">The Twitch Conduit identifier receiving the event.</param>
    /// <param name="eventData">The deserialized EventSub message.</param>
    /// <param name="clientId">Optional Twitch application client identifier owning the Conduit.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous Conduit dispatch operation.</returns>
    public async ValueTask DispatchConduitEventAsync(
        string? conduitId,
        IEventSubEvent eventData,
        string? clientId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);

        if (eventData is EventSubEvent<TwitchConduitShardDisabled> { Payload.Event: { } shardDisabled })
        {
            Guid resolvedConduitId = shardDisabled.ConduitId
                ?? (Guid.TryParse(conduitId, out Guid parsedConduit) ? parsedConduit : Guid.Empty);
            await this.HandleShardDisabledAsync(
                resolvedConduitId,
                shardDisabled.ShardId ?? string.Empty,
                shardDisabled.Status,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (eventData.Metadata?.MessageType is EventMetadata.MessageTypes.SessionWelcome
            or EventMetadata.MessageTypes.SessionKeepAlive
            or EventMetadata.MessageTypes.SessionReconnect)
        {
            return;
        }

        IReadOnlyList<TwitchEventSubRouteTarget> targets = await this.ResolveConduitRouteTargetsAsync(
            eventData,
            clientId,
            cancellationToken).ConfigureAwait(false);

        if (eventData.Metadata?.MessageType == EventMetadata.MessageTypes.Revocation)
        {
            EventSubSubscription? subscription = (eventData as EventSubEvent)?.Payload?.Subscription;
            if (targets.Count == 0)
            {
                await this.DispatchRevocationAsync(workspaceId: null, subscription, cancellationToken).ConfigureAwait(false);
                return;
            }

            foreach (TwitchEventSubRouteTarget target in targets)
            {
                await this.DispatchRevocationAsync(target.WorkspaceId, subscription, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (targets.Count == 0)
        {
            LogMissingConduitWorkspaceRoute(
                this._logger,
                conduitId ?? "unknown",
                eventData.Metadata?.SubscriptionType ?? eventData.GetType().Name);
            return;
        }

        foreach (TwitchEventSubRouteTarget target in targets)
        {
            await this.DispatchAsync(
                target.WorkspaceId,
                target.PlatformOrigin,
                eventData,
                target.ChannelId,
                target.ChannelLogin,
                cancellationToken).ConfigureAwait(false);
        }
    }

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

        if (eventData is EventSubEvent<TwitchConduitShardDisabled> { Payload.Event: { } shardDisabled })
        {
            await this.HandleShardDisabledAsync(
                shardDisabled.ConduitId ?? Guid.Empty,
                shardDisabled.ShardId ?? string.Empty,
                shardDisabled.Status,
                cancellationToken).ConfigureAwait(false);
            return;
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
            case EventSubEvent<TwitchChannelChatMessage> chatMessageEvent when chatMessageEvent.Payload?.Event is { } chatMessage:
                await this.DispatchChatMessageAsync(
                    workspaceId,
                    chatMessage,
                    messageId,
                    defaultOccurredAt,
                    channelId ?? string.Empty,
                    channelLogin ?? string.Empty,
                    cancellationToken).ConfigureAwait(false);
                return;

            case EventSubEvent<TwitchSuspiciousUserMessage> suspiciousUserEvent when suspiciousUserEvent.Payload?.Event is { } suspiciousMessage:
                await this.PublishSuspiciousUserMessageAsync(
                    workspaceId,
                    suspiciousMessage,
                    messageId,
                    defaultOccurredAt,
                    channelId ?? string.Empty,
                    cancellationToken).ConfigureAwait(false);
                return;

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

        IPlatformEventCoordinator? eventCoordinator = this._eventCoordinator ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();
        if (eventCoordinator is null)
        {
            LogMissingCoordinator(this._logger, workspaceId, normalized.EventType);
            return;
        }

        _ = await eventCoordinator.ProcessEventAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Resolves the active <see cref="IInboundChatMessageIngress"/> from the explicit instance or lazy service provider.
    /// </summary>
    /// <returns>The resolved <see cref="IInboundChatMessageIngress"/>, or <see langword="null"/> if unavailable.</returns>
    private IInboundChatMessageIngress? ResolveChatIngress() =>
        this._chatIngress ?? this._serviceProvider?.GetService<IInboundChatMessageIngress>();

    /// <summary>
    /// Forwards a <c>conduit.shard.disabled</c> notification to <see cref="TwitchConduitCoordinator"/> or the configured test callback.
    /// </summary>
    /// <param name="conduitId">The disabled Conduit identifier.</param>
    /// <param name="shardId">The disabled shard identifier string.</param>
    /// <param name="status">The reported shard status, if present.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous self-healing trigger.</returns>
    private async ValueTask HandleShardDisabledAsync(
        Guid conduitId,
        string shardId,
        ConduitShard.ShardStatus? status,
        CancellationToken cancellationToken)
    {
        if (this._shardDisabledCallback is not null)
        {
            await this._shardDisabledCallback(conduitId, shardId, status, cancellationToken).ConfigureAwait(false);
            return;
        }

        TwitchConduitCoordinator? coordinator = this._serviceProvider?.GetService<TwitchConduitCoordinator>();
        if (coordinator is not null)
        {
            await coordinator.HandleShardDisabledAsync(conduitId, shardId, status, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves all workspace route targets matching an inbound Conduit EventSub message.
    /// </summary>
    /// <param name="eventData">The deserialized EventSub event.</param>
    /// <param name="clientId">Optional application client identifier scoping the lookup.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A list of matching <see cref="TwitchEventSubRouteTarget"/> instances.</returns>
    private async ValueTask<IReadOnlyList<TwitchEventSubRouteTarget>> ResolveConduitRouteTargetsAsync(
        IEventSubEvent eventData,
        string? clientId,
        CancellationToken cancellationToken)
    {
        Guid? subscriptionId = (eventData as EventSubEvent)?.Payload?.Subscription?.Id;
        if (subscriptionId.HasValue
            && subscriptionId.Value != Guid.Empty
            && this._subscriptionRoutes.TryGetValue(subscriptionId.Value, out TwitchEventSubRouteTarget? directTarget))
        {
            return [directTarget];
        }

        string? broadcasterUserId = ExtractBroadcasterUserId(eventData);
        if (string.IsNullOrWhiteSpace(broadcasterUserId))
        {
            return [];
        }

        string normalizedBroadcaster = broadcasterUserId.Trim();
        string normalizedClient = clientId?.Trim() ?? string.Empty;

        if (!string.IsNullOrEmpty(normalizedClient)
            && this._broadcasterRoutes.TryGetValue(new BroadcasterRouteKey(normalizedClient, normalizedBroadcaster), out ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>? scopedMap)
            && !scopedMap.IsEmpty)
        {
            return [.. scopedMap.Values];
        }

        if (this._broadcasterRoutes.TryGetValue(new BroadcasterRouteKey(string.Empty, normalizedBroadcaster), out ConcurrentDictionary<Guid, TwitchEventSubRouteTarget>? fallbackMap)
            && !fallbackMap.IsEmpty)
        {
            return [.. fallbackMap.Values];
        }

        IWorkspacePlatformRegistry? registry = this._workspacePlatformRegistry ?? this._serviceProvider?.GetService<IWorkspacePlatformRegistry>();
        if (registry is not null)
        {
            WorkspacePlatformAttachment? attachment = await registry
                .FindWorkspaceByChannelAsync(_twitchPlatformId, normalizedBroadcaster, cancellationToken)
                .ConfigureAwait(false);
            if (attachment is not null && attachment.WorkspaceId != Guid.Empty)
            {
                PlatformEventOrigin origin = attachment.Role switch
                {
                    PlatformRole.Primary => PlatformEventOrigin.Primary,
                    PlatformRole.SimulcastPeer => PlatformEventOrigin.SimulcastPeer,
                    PlatformRole.Addon => PlatformEventOrigin.Addon,
                    _ => PlatformEventOrigin.Addon,
                };
                return [new TwitchEventSubRouteTarget(attachment.WorkspaceId, origin, normalizedBroadcaster, string.Empty)];
            }
        }

        return [];
    }

    /// <summary>
    /// Extracts the owning Twitch broadcaster user identifier from an EventSub notification payload or subscription condition.
    /// </summary>
    /// <param name="eventData">The deserialized EventSub message.</param>
    /// <returns>The extracted broadcaster user identifier, or <see langword="null"/> if unavailable.</returns>
    private static string? ExtractBroadcasterUserId(IEventSubEvent eventData)
    {
        string? fromEvent = eventData switch
        {
            EventSubEvent<TwitchChannelChatMessage> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchSuspiciousUserMessage> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchUnban> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchModerate> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchFollow> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchSubscribe> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchSubscriptionGift> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchSubscriptionMessage> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchCheer> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchRaid> { Payload.Event.ToBroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchStreamOnline> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchStreamOffline> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchChannelUpdate> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchRedemptionAdd> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchCharityDonate> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchCharityCampaignStart> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchCharityCampaignProgress> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            EventSubEvent<TwitchCharityCampaignStop> { Payload.Event.BroadcasterUserId: { Length: > 0 } id } => id,
            _ => null,
        };

        return !string.IsNullOrWhiteSpace(fromEvent)
            ? fromEvent
            : (eventData as EventSubEvent)?.Payload?.Subscription?.Condition switch
            {
                BroadcasterUserIdCondition { BroadcasterUserId: { Length: > 0 } id } => id,
                BroadcasterIdCondition { BroadcasterId: { Length: > 0 } id } => id,
                BroadcasterAndUserIdCondition { BroadcasterUserId: { Length: > 0 } id } => id,
                BroadcasterAndModeratorUserIdCondition { BroadcasterUserId: { Length: > 0 } id } => id,
                BroadcasterAndRewardIdCondition { BroadcasterUserId: { Length: > 0 } id } => id,
                FromToBroadcasterUserIdCondition { ToBroadcasterUserId: { Length: > 0 } id } => id,
                _ => null,
            };
    }

    /// <summary>
    /// Normalizes a Twitch <c>channel.chat.message</c> notification and forwards it to <see cref="IInboundChatMessageIngress"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="chatEvent">The Twitch chat message payload.</param>
    /// <param name="fallbackMessageId">The EventSub metadata message identifier fallback.</param>
    /// <param name="occurredAtUtc">The UTC timestamp of the notification.</param>
    /// <param name="fallbackChannelId">Fallback broadcaster channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback broadcaster channel login.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    private async ValueTask DispatchChatMessageAsync(
        Guid workspaceId,
        TwitchChannelChatMessage chatEvent,
        string fallbackMessageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin,
        CancellationToken cancellationToken)
    {
        string? rawText = chatEvent.ChatMessage?.Text;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return;
        }

        const string actionPrefix = "\u0001ACTION ";
        const string actionSuffix = "\u0001";
        bool isAction = false;
        if (rawText.StartsWith(actionPrefix, StringComparison.Ordinal)
            && rawText.EndsWith(actionSuffix, StringComparison.Ordinal)
            && rawText.Length >= actionPrefix.Length + actionSuffix.Length)
        {
            rawText = rawText[actionPrefix.Length..^actionSuffix.Length];
            isAction = true;
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return;
            }
        }

        IInboundChatMessageIngress? chatIngress = this.ResolveChatIngress();
        if (chatIngress is null)
        {
            LogMissingChatIngress(this._logger, workspaceId);
            return;
        }

        string effectiveChannelId = ResolveChannelValue(chatEvent.BroadcasterUserId, fallbackChannelId);
        string effectiveChannelName = FirstNonWhiteSpace(
            chatEvent.BroadcasterUserLogin,
            chatEvent.BroadcasterUserName,
            fallbackChannelLogin,
            effectiveChannelId);

        string chatterUserId = !string.IsNullOrWhiteSpace(chatEvent.ChatterUserId)
            ? chatEvent.ChatterUserId.Trim()
            : "unknown";
        string chatterLogin = FirstNonWhiteSpace(
            chatEvent.ChatterUserLogin,
            chatEvent.ChatterUserName,
            chatterUserId);
        string chatterDisplayName = FirstNonWhiteSpace(
            chatEvent.ChatterUserName,
            chatterLogin);

        PlatformUserDesignations designations = MapChatDesignations(
            chatEvent.Badges,
            chatEvent.ChatterUserId,
            effectiveChannelId);

        Dictionary<string, string> metadata = new(StringComparer.Ordinal);
        AddNonEmptyMetadata(metadata, "color", chatEvent.Color);
        AddNonEmptyMetadata(metadata, "messageType", FormatChatMessageType(chatEvent.TypeOfMessage));
        AddMetadata(metadata, "cheerBits", chatEvent.Cheer?.Bits);
        AddNonEmptyMetadata(metadata, "customRewardId", chatEvent.ChannelPointsCustomRewardId?.ToString("D", CultureInfo.InvariantCulture));
        AddNonEmptyMetadata(metadata, "animationId", chatEvent.ChannelPointsAnimationId);
        AddNonEmptyMetadata(metadata, "replyParentUserId", chatEvent.Reply?.ParentUserId);
        AddNonEmptyMetadata(metadata, "replyParentUserLogin", chatEvent.Reply?.ParentUserLogin);
        AddNonEmptyMetadata(metadata, "replyThreadMessageId", chatEvent.Reply?.ThreadMessageId);
        AddNonEmptyMetadata(metadata, "sourceBroadcasterUserId", chatEvent.SourceBroadcasterUserId);
        AddNonEmptyMetadata(metadata, "sourceBroadcasterUserLogin", chatEvent.SourceBroadcasterUserLogin);
        AddNonEmptyMetadata(metadata, "sourceMessageId", chatEvent.SourceMessageId?.ToString("D", CultureInfo.InvariantCulture));
        AddNonEmptyMetadata(metadata, "isSourceOnly", FormatBool(chatEvent.IsSourceOnly));

        string effectiveMessageId = chatEvent.MessageId?.ToString("D", CultureInfo.InvariantCulture)
            ?? fallbackMessageId;
        string? replyToMessageId = !string.IsNullOrWhiteSpace(chatEvent.Reply?.ParentMessageId)
            ? chatEvent.Reply.ParentMessageId.Trim()
            : null;

        ChatUser sender = new(_twitchPlatformId, chatterUserId, chatterLogin, chatterDisplayName, designations);
        ChatChannel channel = new(workspaceId, _twitchPlatformId, effectiveChannelId, effectiveChannelName);
        ChatMessage chatMessage = new(
            workspaceId,
            _twitchPlatformId,
            effectiveMessageId,
            sender,
            channel,
            rawText,
            occurredAtUtc,
            ReplyToMessageId: replyToMessageId,
            IsAction: isAction,
            Metadata: metadata.Count > 0 ? metadata : null);

        await chatIngress
            .ProcessInboundMessageAsync(chatMessage, currentGame: null, currentTitle: null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a <see cref="PlatformSuspiciousUserMessageEvent"/> on <see cref="IEventBus"/> for a Twitch
    /// <c>channel.suspicious_user.message</c> notification.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="suspiciousEvent">The Twitch suspicious user message payload.</param>
    /// <param name="fallbackMessageId">The EventSub metadata message identifier fallback.</param>
    /// <param name="occurredAtUtc">The UTC timestamp of the notification.</param>
    /// <param name="fallbackChannelId">Fallback broadcaster channel ID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    private async ValueTask PublishSuspiciousUserMessageAsync(
        Guid workspaceId,
        TwitchSuspiciousUserMessage suspiciousEvent,
        string fallbackMessageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(suspiciousEvent.Message?.Text) || this._eventBus is null)
        {
            return;
        }

        string effectiveChannelId = ResolveChannelValue(suspiciousEvent.BroadcasterUserId, fallbackChannelId);
        string userId = !string.IsNullOrWhiteSpace(suspiciousEvent.UserId)
            ? suspiciousEvent.UserId.Trim()
            : "unknown";
        string username = FirstNonWhiteSpace(suspiciousEvent.UserLogin, suspiciousEvent.UserName, userId);
        string displayName = FirstNonWhiteSpace(suspiciousEvent.UserName, username);

        string messageId = suspiciousEvent.Message.MessageId?.ToString("D", CultureInfo.InvariantCulture)
            ?? fallbackMessageId;
        string? lowTrustStatus = suspiciousEvent.LowTrustStatus switch
        {
            TwitchSuspiciousUserMessage.LowTrustStatuses.ActiveMonitoring => "active_monitoring",
            TwitchSuspiciousUserMessage.LowTrustStatuses.Restricted => "restricted",
            _ => null,
        };
        string? banEvasionEvaluation = suspiciousEvent.BanEvasionEvaluation switch
        {
            TwitchSuspiciousUserMessage.BanEvasionEvaluations.Unknown => "unknown",
            TwitchSuspiciousUserMessage.BanEvasionEvaluations.Possible => "possible",
            TwitchSuspiciousUserMessage.BanEvasionEvaluations.Likely => "likely",
            _ => null,
        };

        ChatUser sender = new(_twitchPlatformId, userId, username, displayName, PlatformUserDesignations.None);
        await this._eventBus.PublishAsync(
            new PlatformSuspiciousUserMessageEvent(
                workspaceId,
                _twitchPlatformId,
                effectiveChannelId,
                messageId,
                sender,
                suspiciousEvent.Message.Text,
                lowTrustStatus,
                banEvasionEvaluation,
                occurredAtUtc),
            cancellationToken).ConfigureAwait(false);
    }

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

            EventSubEvent<TwitchCharityDonate> { Payload.Event: { } charityDonate } => BuildCharityDonateEvent(
                workspaceId,
                platformOrigin,
                charityDonate,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchCharityCampaignStart> { Payload.Event: { } charityStart } => BuildCharityCampaignEvent(
                workspaceId,
                platformOrigin,
                TwitchCharityCampaignStart.Type,
                charityStart.BroadcasterUserId,
                charityStart.BroadcasterUserLogin,
                charityStart.Id,
                charityStart.CharityName,
                charityStart.CurrentAmount,
                charityStart.TargetAmount,
                messageId,
                ToUtcDateTimeOffset(charityStart.StartedAt, defaultOccurredAt),
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchCharityCampaignProgress> { Payload.Event: { } charityProgress } => BuildCharityCampaignEvent(
                workspaceId,
                platformOrigin,
                "core.stream.charity_milestone",
                charityProgress.BroadcasterUserId,
                charityProgress.BroadcasterUserLogin,
                charityProgress.Id,
                charityProgress.CharityName,
                charityProgress.CurrentAmount,
                charityProgress.TargetAmount,
                messageId,
                defaultOccurredAt,
                fallbackChannelId,
                fallbackChannelLogin),

            EventSubEvent<TwitchCharityCampaignStop> { Payload.Event: { } charityStop } => BuildCharityCampaignEvent(
                workspaceId,
                platformOrigin,
                TwitchCharityCampaignStop.Type,
                charityStop.BroadcasterUserId,
                charityStop.BroadcasterUserLogin,
                charityStop.Id,
                charityStop.CharityName,
                charityStop.CurrentAmount,
                charityStop.TargetAmount,
                messageId,
                ToUtcDateTimeOffset(charityStop.StoppedAt, defaultOccurredAt),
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
    /// Builds a normalized <c>core.stream.charity_donation</c> event from a Twitch <c>channel.charity_campaign.donate</c> payload.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="donate">The Twitch charity donation payload.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildCharityDonateEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        TwitchCharityDonate donate,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "provider", _twitchPlatformId);
        AddMetadata(metadata, "campaignId", donate.CampaignId);
        AddMetadata(metadata, "charityName", donate.CharityName);
        AddMetadata(metadata, "donorName", donate.UserName ?? donate.UserLogin);

        if (TryConvertMinorUnitAmount(donate.Amount, out decimal amountValue, out int decimalPlaces, out string? currency))
        {
            string formattedValue = FormatMinorUnitAmount(amountValue, decimalPlaces);
            AddMetadata(metadata, "amount", formattedValue);
            AddMetadata(metadata, "currency", currency);
            AddMetadata(metadata, "formattedAmount", currency is not null ? $"{formattedValue} {currency}" : formattedValue);
        }

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(donate.BroadcasterUserId, fallbackChannelId),
            ResolveChannelValue(donate.BroadcasterUserLogin, fallbackChannelLogin),
            messageId,
            "core.stream.charity_donation",
            ActorUserId: donate.UserId,
            ActorLogin: donate.UserLogin,
            ActorDisplayName: donate.UserName,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Builds a normalized charity campaign lifecycle or progress event from Twitch charity start, progress, or stop payloads.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformOrigin">The workspace origin role.</param>
    /// <param name="eventType">The normalized event type string.</param>
    /// <param name="broadcasterUserId">The broadcaster user ID.</param>
    /// <param name="broadcasterUserLogin">The broadcaster login name.</param>
    /// <param name="campaignId">The charity campaign identifier.</param>
    /// <param name="charityName">The charity display name.</param>
    /// <param name="currentAmount">The current raised campaign amount.</param>
    /// <param name="targetAmount">The target campaign fundraising goal amount.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="fallbackChannelId">Fallback channel ID.</param>
    /// <param name="fallbackChannelLogin">Fallback channel login.</param>
    /// <returns>The normalized <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildCharityCampaignEvent(
        Guid workspaceId,
        PlatformEventOrigin platformOrigin,
        string eventType,
        string? broadcasterUserId,
        string? broadcasterUserLogin,
        string? campaignId,
        string? charityName,
        TwitchCharityAmount? currentAmount,
        TwitchCharityAmount? targetAmount,
        string messageId,
        DateTimeOffset occurredAtUtc,
        string fallbackChannelId,
        string fallbackChannelLogin)
    {
        Dictionary<string, string> metadata = [];
        AddMetadata(metadata, "provider", _twitchPlatformId);
        AddMetadata(metadata, "campaignId", campaignId);
        AddMetadata(metadata, "charityName", charityName);

        string? currency = null;
        if (TryConvertMinorUnitAmount(currentAmount, out decimal currentValue, out int currentPlaces, out string? currentCurrency))
        {
            string formattedCurrent = FormatMinorUnitAmount(currentValue, currentPlaces);
            currency = currentCurrency;
            AddMetadata(metadata, "currentAmount", formattedCurrent);
            AddMetadata(metadata, "formattedAmount", currentCurrency is not null ? $"{formattedCurrent} {currentCurrency}" : formattedCurrent);
        }

        if (TryConvertMinorUnitAmount(targetAmount, out decimal targetValue, out int targetPlaces, out string? targetCurrency))
        {
            AddMetadata(metadata, "targetAmount", FormatMinorUnitAmount(targetValue, targetPlaces));
            currency ??= targetCurrency;
        }

        AddMetadata(metadata, "currency", currency);

        return new NormalizedPlatformEvent(
            workspaceId,
            _twitchPlatformId,
            platformOrigin,
            ResolveChannelValue(broadcasterUserId, fallbackChannelId),
            ResolveChannelValue(broadcasterUserLogin, fallbackChannelLogin),
            messageId,
            eventType,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);
    }

    /// <summary>
    /// Converts a Twitch minor-unit <see cref="TwitchCharityAmount"/> to a major-unit <see cref="decimal"/>.
    /// </summary>
    /// <param name="amount">The Twitch charity monetary amount.</param>
    /// <param name="convertedAmount">The converted major-unit decimal amount.</param>
    /// <param name="decimalPlaces">The clamped decimal places used for formatting.</param>
    /// <param name="currency">The normalized uppercase ISO-4217 currency code, if supplied.</param>
    /// <returns><see langword="true"/> when <paramref name="amount"/> contained a numeric value; otherwise, <see langword="false"/>.</returns>
    private static bool TryConvertMinorUnitAmount(
        TwitchCharityAmount? amount,
        out decimal convertedAmount,
        out int decimalPlaces,
        out string? currency)
    {
        if (amount?.Value is not int rawValue)
        {
            convertedAmount = 0m;
            decimalPlaces = 0;
            currency = null;
            return false;
        }

        decimalPlaces = Math.Clamp(amount.DecimalPlaces ?? 0, 0, 28);
        decimal divisor = 1m;
        for (int i = 0; i < decimalPlaces; i++)
        {
            divisor *= 10m;
        }

        convertedAmount = rawValue / divisor;
        currency = string.IsNullOrWhiteSpace(amount.Currency)
            ? null
            : amount.Currency.Trim().ToUpperInvariant();
        return true;
    }

    /// <summary>
    /// Formats a converted monetary decimal value using invariant culture and the currency's exact decimal precision.
    /// </summary>
    /// <param name="amount">The major-unit decimal value.</param>
    /// <param name="decimalPlaces">The number of fractional digits to emit.</param>
    /// <returns>The invariant formatted amount string.</returns>
    private static string FormatMinorUnitAmount(decimal amount, int decimalPlaces) =>
        amount.ToString(string.Create(CultureInfo.InvariantCulture, $"F{decimalPlaces}"), CultureInfo.InvariantCulture);

    /// <summary>
    /// Maps Twitch chat badge sets and broadcaster ID match into <see cref="PlatformUserDesignations"/>.
    /// </summary>
    /// <param name="badges">The chat badges attached to the message.</param>
    /// <param name="chatterUserId">The chatter's Twitch user ID.</param>
    /// <param name="effectiveChannelId">The effective broadcaster channel ID.</param>
    /// <returns>The combined <see cref="PlatformUserDesignations"/> flags.</returns>
    private static PlatformUserDesignations MapChatDesignations(
        IReadOnlyList<TwitchChannelChatBadge>? badges,
        string? chatterUserId,
        string effectiveChannelId)
    {
        PlatformUserDesignations designations = PlatformUserDesignations.None;

        if (!string.IsNullOrWhiteSpace(chatterUserId)
            && !string.IsNullOrWhiteSpace(effectiveChannelId)
            && string.Equals(chatterUserId, effectiveChannelId, StringComparison.Ordinal))
        {
            designations |= PlatformUserDesignations.Broadcaster;
        }

        if (badges is null)
        {
            return designations;
        }

        foreach (TwitchChannelChatBadge badge in badges)
        {
            string? setId = badge.SetId;
            if (string.IsNullOrWhiteSpace(setId))
            {
                continue;
            }

            if (string.Equals(setId, "broadcaster", StringComparison.OrdinalIgnoreCase))
            {
                designations |= PlatformUserDesignations.Broadcaster;
            }
            else if (string.Equals(setId, "moderator", StringComparison.OrdinalIgnoreCase)
                || string.Equals(setId, "lead_moderator", StringComparison.OrdinalIgnoreCase))
            {
                designations |= PlatformUserDesignations.Moderator;
            }
            else if (string.Equals(setId, "vip", StringComparison.OrdinalIgnoreCase))
            {
                designations |= PlatformUserDesignations.Vip;
            }
            else if (string.Equals(setId, "subscriber", StringComparison.OrdinalIgnoreCase)
                || string.Equals(setId, "founder", StringComparison.OrdinalIgnoreCase))
            {
                designations |= PlatformUserDesignations.Subscriber;
            }
        }

        return designations;
    }

    /// <summary>
    /// Formats a Twitch <see cref="TwitchChannelChatMessage.MessageType"/> into its wire string.
    /// </summary>
    /// <param name="messageType">The Twitch chat message type.</param>
    /// <returns>The lowercase wire string, or <see langword="null"/>.</returns>
    private static string? FormatChatMessageType(TwitchChannelChatMessage.MessageType? messageType) => messageType switch
    {
        TwitchChannelChatMessage.MessageType.Text => "text",
        TwitchChannelChatMessage.MessageType.ChannelPointsHighlighted => "channel_points_highlighted",
        TwitchChannelChatMessage.MessageType.ChannelPointsSubOnly => "channel_points_sub_only",
        TwitchChannelChatMessage.MessageType.PowerUpsMessageEffect => "power_ups_message_effect",
        TwitchChannelChatMessage.MessageType.PowerUpsGigantifiedEmote => "power_ups_gigantified_emote",
        _ => null,
    };

    /// <summary>
    /// Returns the first non-whitespace string among <paramref name="candidates"/>, trimmed, or <see cref="string.Empty"/>.
    /// </summary>
    /// <param name="candidates">Candidate strings in priority order.</param>
    /// <returns>The first non-whitespace trimmed candidate, or <see cref="string.Empty"/>.</returns>
    private static string FirstNonWhiteSpace(params ReadOnlySpan<string?> candidates)
    {
        foreach (string? candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Adds a trimmed string metadata entry when <paramref name="value"/> is not null or whitespace.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The metadata key.</param>
    /// <param name="value">The optional metadata value.</param>
    private static void AddNonEmptyMetadata(Dictionary<string, string> metadata, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            metadata[key] = value.Trim();
        }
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

    /// <summary>
    /// Logs a warning when <see cref="IInboundChatMessageIngress"/> is unavailable to process an inbound Twitch chat message.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "No IInboundChatMessageIngress is registered to process Twitch chat messages for workspace {WorkspaceId}.")]
    private static partial void LogMissingChatIngress(ILogger logger, Guid workspaceId);

    /// <summary>
    /// Logs a warning when a Conduit notification cannot be mapped to any registered workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="conduitId">The Twitch Conduit identifier.</param>
    /// <param name="subscriptionType">The EventSub subscription type.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "No workspace route matched Twitch Conduit '{ConduitId}' notification '{SubscriptionType}'.")]
    private static partial void LogMissingConduitWorkspaceRoute(ILogger logger, string conduitId, string subscriptionType);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Composite lookup key scoping broadcaster route registrations by Twitch application client ID.
    /// </summary>
    /// <param name="ClientId">The normalized client identifier (empty for client-agnostic fallback).</param>
    /// <param name="BroadcasterUserId">The normalized Twitch broadcaster user identifier.</param>
    private readonly record struct BroadcasterRouteKey(string ClientId, string BroadcasterUserId);

    #endregion Nested Types
}
