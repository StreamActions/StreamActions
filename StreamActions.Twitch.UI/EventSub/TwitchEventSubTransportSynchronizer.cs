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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.Api.EventSub.Objects;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Describes a single desired EventSub subscription definition for a workspace synchronization pass.
/// </summary>
/// <param name="SubscriptionType">The Twitch EventSub subscription type string.</param>
/// <param name="Version">The Twitch EventSub subscription version string.</param>
/// <param name="Condition">The strongly-typed subscription condition.</param>
public sealed record TwitchDesiredEventSubSubscription(
    string SubscriptionType,
    string Version,
    EventSubCondition Condition);

/// <summary>
/// Describes the inputs for synchronizing a workspace's EventSub subscriptions onto a target transport mode.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="PlatformOrigin">The workspace event origin role.</param>
/// <param name="ClientId">The Twitch application client identifier.</param>
/// <param name="ChannelId">The Twitch broadcaster channel identifier.</param>
/// <param name="ChannelLogin">The Twitch broadcaster login name.</param>
/// <param name="TargetMode">The resolved concrete target transport mode.</param>
/// <param name="DesiredSubscriptions">The desired subscription definitions for the workspace.</param>
/// <param name="UserSession">Optional user access token session (required for Direct WebSocket creation or deletion).</param>
/// <param name="AppSession">Optional App Access Token session (required for Direct Webhook or Conduit creation or deletion).</param>
/// <param name="ConduitId">Optional Twitch Conduit identifier when <paramref name="TargetMode"/> uses Conduit transport.</param>
/// <param name="PublicWebhookBaseUrl">Optional public HTTPS webhook base URL when <paramref name="TargetMode"/> is Direct Webhook.</param>
/// <param name="WebhookSecret">Optional explicit per-workspace webhook secret; generated if omitted.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "PublicWebhookBaseUrl is validated by TwitchEventSubTransportResolver before constructing callback URIs.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "PublicWebhookBaseUrl is validated by TwitchEventSubTransportResolver before constructing callback URIs.")]
public sealed record WorkspaceEventSubSyncRequest(
    Guid WorkspaceId,
    PlatformEventOrigin PlatformOrigin,
    string ClientId,
    string ChannelId,
    string ChannelLogin,
    TwitchEventSubTransportMode TargetMode,
    IReadOnlyList<TwitchDesiredEventSubSubscription> DesiredSubscriptions,
    TwitchSession? UserSession = null,
    TwitchSession? AppSession = null,
    Guid? ConduitId = null,
    string? PublicWebhookBaseUrl = null,
    string? WebhookSecret = null);

/// <summary>
/// Tracks revocation health flags for a workspace's EventSub subscriptions.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="RequiresReauthorization">Whether Twitch revoked authorization or removed a user, requiring re-authentication.</param>
/// <param name="PendingResubscribe">Whether delivery failures triggered a pending resubscription retry.</param>
/// <param name="LastRevocationStatus">The most recent revocation status received from Twitch.</param>
/// <param name="LastRevokedSubscriptionType">The subscription type most recently revoked.</param>
/// <param name="LastRevocationAtUtc">The UTC timestamp of the most recent revocation.</param>
public sealed record TwitchEventSubRevocationState(
    Guid WorkspaceId,
    bool RequiresReauthorization,
    bool PendingResubscribe,
    EventSubSubscription.SubscriptionStatus? LastRevocationStatus,
    string? LastRevokedSubscriptionType,
    DateTimeOffset? LastRevocationAtUtc);

/// <summary>
/// Tracks active EventSub subscriptions per workspace across Direct WebSocket, Direct Webhook, and Conduit transports,
/// performing zero-drop create-before-delete mode switches and handling subscription revocations.
/// </summary>
public sealed partial class TwitchEventSubTransportSynchronizer
{
    #region Private Fields

    /// <summary>
    /// Notification dispatcher maintaining subscription and broadcaster routing maps.
    /// </summary>
    private readonly TwitchEventSubNotificationDispatcher _dispatcher;

    /// <summary>
    /// Pooled Direct WebSocket connection manager.
    /// </summary>
    private readonly EventSubConnectionPool _connectionPool;

    /// <summary>
    /// Helix EventSub subscription API abstraction.
    /// </summary>
    private readonly IEventSubSubscriptionApiClient _subscriptionApiClient;

    /// <summary>
    /// Transport resolver providing callback URL formatting and validation helpers.
    /// </summary>
    private readonly TwitchEventSubTransportResolver _resolver;

    /// <summary>
    /// Time provider used for revocation timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for synchronization, switching, and revocation diagnostics.
    /// </summary>
    private readonly ILogger<TwitchEventSubTransportSynchronizer> _logger;

    /// <summary>
    /// Optional explicit resubscribe callback invoked when <c>notification_failures_exceeded</c> is received.
    /// </summary>
    private readonly Func<Guid, EventSubSubscription, CancellationToken, ValueTask>? _resubscribeCallback;

    /// <summary>
    /// Per-workspace subscription registries keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceState> _workspaces = new();

    /// <summary>
    /// Generated or cached per-workspace webhook signing secrets when no DB-backed secret is already supplied.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, string> _workspaceWebhookSecrets = new();

    /// <summary>
    /// Per-workspace revocation states keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, TwitchEventSubRevocationState> _revocationStates = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventSubTransportSynchronizer"/> class for dependency injection.
    /// </summary>
    /// <param name="dispatcher">The notification dispatcher.</param>
    /// <param name="connectionPool">The EventSub WebSocket connection pool.</param>
    /// <param name="resolver">The transport mode resolver.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchEventSubTransportSynchronizer(
        TwitchEventSubNotificationDispatcher dispatcher,
        EventSubConnectionPool connectionPool,
        TwitchEventSubTransportResolver resolver,
        TimeProvider? timeProvider = null,
        ILogger<TwitchEventSubTransportSynchronizer>? logger = null)
        : this(
            dispatcher,
            connectionPool,
            new DefaultEventSubSubscriptionApiClient(),
            resolver,
            timeProvider,
            logger,
            resubscribeCallback: null)
    {
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventSubTransportSynchronizer"/> class with injectable Helix API and resubscribe seams for testing.
    /// </summary>
    /// <param name="dispatcher">The notification dispatcher.</param>
    /// <param name="connectionPool">The EventSub WebSocket connection pool.</param>
    /// <param name="subscriptionApiClient">The EventSub Helix subscription API seam.</param>
    /// <param name="resolver">The transport mode resolver.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="resubscribeCallback">Optional callback invoked when a revocation requires resubscription.</param>
    internal TwitchEventSubTransportSynchronizer(
        TwitchEventSubNotificationDispatcher dispatcher,
        EventSubConnectionPool connectionPool,
        IEventSubSubscriptionApiClient subscriptionApiClient,
        TwitchEventSubTransportResolver resolver,
        TimeProvider? timeProvider = null,
        ILogger<TwitchEventSubTransportSynchronizer>? logger = null,
        Func<Guid, EventSubSubscription, CancellationToken, ValueTask>? resubscribeCallback = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(connectionPool);
        ArgumentNullException.ThrowIfNull(subscriptionApiClient);
        ArgumentNullException.ThrowIfNull(resolver);

        this._dispatcher = dispatcher;
        this._connectionPool = connectionPool;
        this._subscriptionApiClient = subscriptionApiClient;
        this._resolver = resolver;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<TwitchEventSubTransportSynchronizer>.Instance;
        this._resubscribeCallback = resubscribeCallback;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Synchronizes all desired EventSub subscriptions for a workspace onto <see cref="WorkspaceEventSubSyncRequest.TargetMode"/>,
    /// creating new subscriptions and confirming acceptance before deleting old subscriptions with the matching token type.
    /// </summary>
    /// <param name="request">The synchronization request describing target transport, sessions, and desired subscriptions.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active subscription identifiers retained or created for the workspace.</returns>
    public async Task<IReadOnlyList<Guid>> SynchronizeWorkspaceAsync(
        WorkspaceEventSubSyncRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentNullException.ThrowIfNull(request.DesiredSubscriptions);

        if (request.TargetMode == TwitchEventSubTransportMode.Auto)
        {
            throw new ArgumentException("TargetMode must be a concrete transport mode rather than Auto.", nameof(request));
        }

        _ = this._resolver;
        WorkspaceState state = this._workspaces.GetOrAdd(request.WorkspaceId, static _ => new WorkspaceState());
        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? resolvedWebhookSecret = null;
            string? resolvedCallbackUrl = null;
            if (request.TargetMode == TwitchEventSubTransportMode.Webhook)
            {
                resolvedCallbackUrl = TwitchEventSubTransportResolver.BuildDirectWebhookCallbackUrl(
                    request.PublicWebhookBaseUrl,
                    request.WorkspaceId)
                    ?? throw new InvalidOperationException("Direct Webhook transport requires a valid public HTTPS base URL on port 443.");

                resolvedWebhookSecret = this.ResolveOrCreateWebhookSecret(request.WorkspaceId, request.WebhookSecret);
            }
            else if (request.TargetMode is TwitchEventSubTransportMode.ConduitWebSocket or TwitchEventSubTransportMode.ConduitWebhook)
            {
                if (!request.ConduitId.HasValue || request.ConduitId.Value == Guid.Empty)
                {
                    throw new InvalidOperationException("Conduit transport requires a valid ConduitId.");
                }
            }

            HashSet<string> desiredKeys = new(StringComparer.OrdinalIgnoreCase);
            List<Guid> activeIds = [];

            foreach (TwitchDesiredEventSubSubscription desired in request.DesiredSubscriptions)
            {
                string key = BuildSubscriptionKey(desired.SubscriptionType, desired.Version);
                _ = desiredKeys.Add(key);

                _ = state.Subscriptions.TryGetValue(key, out TrackedTransportSubscription? existing);
                bool alreadyMatches = existing is not null
                    && existing.Mode == request.TargetMode
                    && existing.ConduitId == (request.TargetMode is TwitchEventSubTransportMode.ConduitWebSocket or TwitchEventSubTransportMode.ConduitWebhook ? request.ConduitId : null)
                    && string.Equals(existing.ClientId, request.ClientId, StringComparison.Ordinal);

                if (alreadyMatches)
                {
                    activeIds.Add(existing!.SubscriptionId);
                    continue;
                }

                // Zero-drop switch: create and confirm on the NEW transport FIRST before deleting the OLD subscription.
                TrackedTransportSubscription created = await this.CreateOnTransportAsync(
                    request,
                    desired,
                    resolvedCallbackUrl,
                    resolvedWebhookSecret,
                    cancellationToken).ConfigureAwait(false);

                state.Subscriptions[key] = created;
                activeIds.Add(created.SubscriptionId);

                if (created.UsesAppToken)
                {
                    this._dispatcher.RegisterSubscriptionRoute(
                        created.SubscriptionId,
                        request.WorkspaceId,
                        request.PlatformOrigin,
                        request.ChannelId,
                        request.ChannelLogin,
                        request.ClientId);
                }

                if (existing is not null)
                {
                    await this.DeletePreviousSubscriptionBestEffortAsync(
                        request.WorkspaceId,
                        existing,
                        request.UserSession,
                        request.AppSession,
                        cancellationToken).ConfigureAwait(false);
                    LogTransportSwitched(
                        this._logger,
                        request.WorkspaceId,
                        desired.SubscriptionType,
                        existing.Mode,
                        created.Mode);
                }
            }

            List<string> keysToRemove = [.. state.Subscriptions.Keys.Where(k => !desiredKeys.Contains(k))];
            foreach (string staleKey in keysToRemove)
            {
                if (state.Subscriptions.TryRemove(staleKey, out TrackedTransportSubscription? stale))
                {
                    await this.DeletePreviousSubscriptionBestEffortAsync(
                        request.WorkspaceId,
                        stale,
                        request.UserSession,
                        request.AppSession,
                        cancellationToken).ConfigureAwait(false);
                }
            }

            state.ActiveMode = request.TargetMode;
            state.ClientId = request.ClientId;
            state.ChannelId = request.ChannelId;
            state.ConduitId = request.TargetMode is TwitchEventSubTransportMode.ConduitWebSocket or TwitchEventSubTransportMode.ConduitWebhook
                ? request.ConduitId
                : null;

            return activeIds;
        }
        finally
        {
            _ = state.Gate.Release();
        }
    }

    /// <summary>
    /// Removes tracked subscriptions and routes for <paramref name="workspaceId"/>, deleting remote Webhook or Conduit subscriptions
    /// when <paramref name="appSession"/> is supplied and disconnecting pooled WebSocket subscriptions.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="userSession">Optional user access token session for deleting Direct WebSocket subscriptions.</param>
    /// <param name="appSession">Optional App Access Token session for deleting Webhook or Conduit subscriptions.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous disconnect operation.</returns>
    public async Task DisconnectWorkspaceAsync(
        Guid workspaceId,
        TwitchSession? userSession = null,
        TwitchSession? appSession = null,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || !this._workspaces.TryRemove(workspaceId, out WorkspaceState? state))
        {
            return;
        }

        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<TrackedTransportSubscription> entries = [.. state.Subscriptions.Values];
            state.Subscriptions.Clear();

            foreach (TrackedTransportSubscription entry in entries)
            {
                await this.DeletePreviousSubscriptionBestEffortAsync(
                    workspaceId,
                    entry,
                    userSession,
                    appSession,
                    cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(state.ChannelId))
            {
                this._dispatcher.UnregisterBroadcasterRoute(state.ChannelId, workspaceId, state.ClientId);
            }
        }
        finally
        {
            _ = state.Gate.Release();
            state.Gate.Dispose();
        }

        await this._connectionPool.DisconnectWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a Twitch EventSub revocation by removing the revoked subscription, flagging re-authorization on revoked tokens or removed users,
    /// and flagging or triggering resubscription on <see cref="EventSubSubscription.SubscriptionStatus.NotificationFailuresExceeded"/>.
    /// </summary>
    /// <param name="workspaceId">Optional workspace identifier owning the revoked subscription.</param>
    /// <param name="subscription">The revoked subscription payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous revocation handling operation.</returns>
    public async ValueTask HandleRevocationAsync(
        Guid? workspaceId,
        EventSubSubscription? subscription,
        CancellationToken cancellationToken = default)
    {
        Guid? resolvedWorkspaceId = workspaceId;
        if (subscription?.Id is Guid revokedId && revokedId != Guid.Empty)
        {
            this._dispatcher.UnregisterSubscriptionRoute(revokedId);
            resolvedWorkspaceId ??= this.RemoveTrackedSubscriptionById(revokedId);
            if (resolvedWorkspaceId.HasValue)
            {
                _ = this.RemoveTrackedSubscriptionById(revokedId, resolvedWorkspaceId.Value);
            }
        }

        EventSubSubscription.SubscriptionStatus? status = subscription?.Status;
        string subscriptionType = subscription?.Type ?? "unknown";
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        bool requiresReauth = status is EventSubSubscription.SubscriptionStatus.AuthorizationRevoked
            or EventSubSubscription.SubscriptionStatus.UserRemoved;
        bool pendingResubscribe = status == EventSubSubscription.SubscriptionStatus.NotificationFailuresExceeded;

        if (resolvedWorkspaceId.HasValue && resolvedWorkspaceId.Value != Guid.Empty)
        {
            _ = this._revocationStates.AddOrUpdate(
                resolvedWorkspaceId.Value,
                _ => new TwitchEventSubRevocationState(
                    resolvedWorkspaceId.Value,
                    requiresReauth,
                    pendingResubscribe,
                    status,
                    subscriptionType,
                    nowUtc),
                (_, existing) => existing with
                {
                    RequiresReauthorization = existing.RequiresReauthorization || requiresReauth,
                    PendingResubscribe = existing.PendingResubscribe || pendingResubscribe,
                    LastRevocationStatus = status,
                    LastRevokedSubscriptionType = subscriptionType,
                    LastRevocationAtUtc = nowUtc,
                });
        }

        LogRevocationHandled(this._logger, resolvedWorkspaceId, subscriptionType, status?.ToString() ?? "unknown", requiresReauth, pendingResubscribe);

        if (pendingResubscribe
            && resolvedWorkspaceId.HasValue
            && resolvedWorkspaceId.Value != Guid.Empty
            && subscription is not null
            && this._resubscribeCallback is not null)
        {
            await this._resubscribeCallback(resolvedWorkspaceId.Value, subscription, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the currently tracked concrete transport mode for <paramref name="workspaceId"/>, if synchronized.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The tracked <see cref="TwitchEventSubTransportMode"/>, or <see langword="null"/> if not tracked.</returns>
    public TwitchEventSubTransportMode? GetWorkspaceMode(Guid workspaceId) =>
        this._workspaces.TryGetValue(workspaceId, out WorkspaceState? state) ? state.ActiveMode : null;

    /// <summary>
    /// Gets the cached or generated per-workspace EventSub webhook signing secret, if one exists.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The signing secret string, or <see langword="null"/> if none is cached.</returns>
    public string? GetWorkspaceWebhookSecret(Guid workspaceId) =>
        this._workspaceWebhookSecrets.TryGetValue(workspaceId, out string? secret) ? secret : null;

    /// <summary>
    /// Gets the revocation health state recorded for <paramref name="workspaceId"/>, if any.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The <see cref="TwitchEventSubRevocationState"/>, or <see langword="null"/> if no revocations occurred.</returns>
    public TwitchEventSubRevocationState? GetWorkspaceRevocationState(Guid workspaceId) =>
        this._revocationStates.TryGetValue(workspaceId, out TwitchEventSubRevocationState? state) ? state : null;

    /// <summary>
    /// Gets the number of tracked active subscriptions for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The active subscription count.</returns>
    public int GetTrackedSubscriptionCount(Guid workspaceId) =>
        this._workspaces.TryGetValue(workspaceId, out WorkspaceState? state) ? state.Subscriptions.Count : 0;

    /// <summary>
    /// Clears any recorded reauthorization or resubscribe flags for <paramref name="workspaceId"/> after recovery.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    public void ClearRevocationState(Guid workspaceId) =>
        _ = this._revocationStates.TryRemove(workspaceId, out _);

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Builds a deterministic key for a Twitch EventSub subscription type and version.
    /// </summary>
    /// <param name="subscriptionType">The subscription type.</param>
    /// <param name="version">The subscription version.</param>
    /// <returns>The composite key string.</returns>
    private static string BuildSubscriptionKey(string subscriptionType, string version) =>
        $"{subscriptionType.Trim()}:{version.Trim()}";

    /// <summary>
    /// Resolves an existing per-workspace webhook secret or generates a cryptographically random 64-character lowercase hex secret.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="explicitSecret">Optional explicit secret provided by workspace settings.</param>
    /// <returns>The resolved webhook signing secret.</returns>
    private string ResolveOrCreateWebhookSecret(Guid workspaceId, string? explicitSecret)
    {
        if (!string.IsNullOrWhiteSpace(explicitSecret))
        {
            string trimmed = explicitSecret.Trim();
            this._workspaceWebhookSecrets[workspaceId] = trimmed;
            return trimmed;
        }

        return this._workspaceWebhookSecrets.GetOrAdd(
            workspaceId,
            static _ => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));
    }

    /// <summary>
    /// Creates a subscription on the requested target transport and returns the tracked metadata upon confirmed acceptance.
    /// </summary>
    /// <param name="request">The synchronization request.</param>
    /// <param name="desired">The desired subscription definition.</param>
    /// <param name="webhookCallbackUrl">Resolved callback URL for Direct Webhook mode.</param>
    /// <param name="webhookSecret">Resolved secret for Direct Webhook mode.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The newly tracked <see cref="TrackedTransportSubscription"/>.</returns>
    private async Task<TrackedTransportSubscription> CreateOnTransportAsync(
        WorkspaceEventSubSyncRequest request,
        TwitchDesiredEventSubSubscription desired,
        string? webhookCallbackUrl,
        string? webhookSecret,
        CancellationToken cancellationToken)
    {
        if (request.TargetMode == TwitchEventSubTransportMode.WebSocket)
        {
            if (request.UserSession is null)
            {
                throw new InvalidOperationException("Direct WebSocket transport requires a user access token session.");
            }

            EventSubSubscription created = await this._connectionPool
                .SubscribeAsync(
                    new EventSubSubscriptionRequest(
                        request.WorkspaceId,
                        request.PlatformOrigin,
                        request.ChannelId,
                        request.ChannelLogin,
                        request.UserSession,
                        desired.SubscriptionType,
                        desired.Version,
                        desired.Condition),
                    cancellationToken)
                .ConfigureAwait(false);

            Guid wsSubId = created.Id ?? throw new InvalidOperationException(
                $"Twitch did not return a subscription ID for WebSocket subscription '{desired.SubscriptionType}'.");

            return new TrackedTransportSubscription(
                wsSubId,
                desired.SubscriptionType,
                desired.Version,
                request.ClientId,
                TwitchEventSubTransportMode.WebSocket,
                ConduitId: null,
                UsesAppToken: false);
        }

        if (request.AppSession is null)
        {
            throw new InvalidOperationException($"{request.TargetMode} transport requires an App Access Token session.");
        }

        EventSubTransport transport = request.TargetMode == TwitchEventSubTransportMode.Webhook
            ? new EventSubTransport
            {
                Method = EventSubTransport.TransportMethod.Webhook,
                Callback = webhookCallbackUrl,
                Secret = webhookSecret,
            }
            : new EventSubTransport
            {
                Method = EventSubTransport.TransportMethod.Conduit,
                ConduitId = request.ConduitId,
            };

        ResponseData<EventSubSubscription>? response = await this._subscriptionApiClient
            .CreateSubscriptionAsync(
                request.AppSession,
                new EventSubSubscriptionCreationParameters
                {
                    Type = desired.SubscriptionType,
                    Version = desired.Version,
                    Condition = desired.Condition,
                    Transport = transport,
                },
                cancellationToken)
            .ConfigureAwait(false);

        return response is null || !response.IsSuccessStatusCode || response.Data is not { Count: > 0 } || response.Data[0].Id is not Guid createdId || createdId == Guid.Empty
            ? throw new InvalidOperationException(
                $"Failed to create Twitch EventSub subscription '{desired.SubscriptionType}' on {request.TargetMode} (status: {response?.Status}).")
            : new TrackedTransportSubscription(
            createdId,
            desired.SubscriptionType,
            desired.Version,
            request.ClientId,
            request.TargetMode,
            request.TargetMode is TwitchEventSubTransportMode.ConduitWebSocket or TwitchEventSubTransportMode.ConduitWebhook ? request.ConduitId : null,
            UsesAppToken: true);
    }

    /// <summary>
    /// Deletes a superseded or stale subscription using the token type that created it, logging warnings rather than throwing on cleanup failure.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="previous">The previous subscription metadata.</param>
    /// <param name="userSession">Optional user access token session for old Direct WebSocket subscriptions.</param>
    /// <param name="appSession">Optional App Access Token session for old Webhook or Conduit subscriptions.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the best-effort delete operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Deleting a superseded subscription must not roll back or fail an already confirmed replacement subscription.")]
    private async Task DeletePreviousSubscriptionBestEffortAsync(
        Guid workspaceId,
        TrackedTransportSubscription previous,
        TwitchSession? userSession,
        TwitchSession? appSession,
        CancellationToken cancellationToken)
    {
        this._dispatcher.UnregisterSubscriptionRoute(previous.SubscriptionId);

        try
        {
            if (!previous.UsesAppToken)
            {
                if (userSession is null)
                {
                    LogMissingDeleteSession(this._logger, workspaceId, previous.SubscriptionId, previous.Mode, "user");
                    return;
                }

                bool deleted = await this._connectionPool
                    .UnsubscribeAsync(workspaceId, previous.SubscriptionId, userSession, cancellationToken)
                    .ConfigureAwait(false);
                if (!deleted)
                {
                    _ = await this._subscriptionApiClient
                        .DeleteSubscriptionAsync(userSession, previous.SubscriptionId, cancellationToken)
                        .ConfigureAwait(false);
                }

                return;
            }

            if (appSession is null)
            {
                LogMissingDeleteSession(this._logger, workspaceId, previous.SubscriptionId, previous.Mode, "app");
                return;
            }

            JsonApiResponse? deleteResponse = await this._subscriptionApiClient
                .DeleteSubscriptionAsync(appSession, previous.SubscriptionId, cancellationToken)
                .ConfigureAwait(false);
            if (deleteResponse is null || !deleteResponse.IsSuccessStatusCode)
            {
                LogOldSubscriptionDeleteFailed(
                    this._logger,
                    workspaceId,
                    previous.SubscriptionId,
                    previous.Mode,
                    deleteResponse is not null ? deleteResponse.Status.ToString() : "null");
            }
        }
        catch (Exception ex)
        {
            LogOldSubscriptionDeleteException(this._logger, workspaceId, previous.SubscriptionId, previous.Mode, ex);
        }
    }

    /// <summary>
    /// Removes a tracked subscription entry by ID across all workspaces or a specific workspace.
    /// </summary>
    /// <param name="subscriptionId">The revoked subscription ID.</param>
    /// <param name="specificWorkspaceId">Optional workspace ID constraint.</param>
    /// <returns>The owning workspace ID when found; otherwise, <see langword="null"/>.</returns>
    private Guid? RemoveTrackedSubscriptionById(Guid subscriptionId, Guid? specificWorkspaceId = null)
    {
        if (specificWorkspaceId.HasValue)
        {
            if (this._workspaces.TryGetValue(specificWorkspaceId.Value, out WorkspaceState? targetState))
            {
                foreach (KeyValuePair<string, TrackedTransportSubscription> entry in targetState.Subscriptions)
                {
                    if (entry.Value.SubscriptionId == subscriptionId)
                    {
                        _ = targetState.Subscriptions.TryRemove(entry.Key, out _);
                        return specificWorkspaceId.Value;
                    }
                }
            }

            return null;
        }

        foreach (KeyValuePair<Guid, WorkspaceState> wsEntry in this._workspaces)
        {
            foreach (KeyValuePair<string, TrackedTransportSubscription> subEntry in wsEntry.Value.Subscriptions)
            {
                if (subEntry.Value.SubscriptionId == subscriptionId)
                {
                    _ = wsEntry.Value.Subscriptions.TryRemove(subEntry.Key, out _);
                    return wsEntry.Key;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Logs a zero-drop transport switch after the replacement subscription is active.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="subscriptionType">The EventSub subscription type.</param>
    /// <param name="fromMode">The previous transport mode.</param>
    /// <param name="toMode">The new active transport mode.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Switched Twitch EventSub subscription '{SubscriptionType}' for workspace {WorkspaceId} from {FromMode} to {ToMode}.")]
    private static partial void LogTransportSwitched(
        ILogger logger,
        Guid workspaceId,
        string subscriptionType,
        TwitchEventSubTransportMode fromMode,
        TwitchEventSubTransportMode toMode);

    /// <summary>
    /// Logs when cleanup of a superseded subscription lacks the required token session.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="previousMode">The previous transport mode.</param>
    /// <param name="tokenKind">Required token kind (<c>user</c> or <c>app</c>).</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot delete superseded Twitch EventSub subscription {SubscriptionId} ({PreviousMode}) for workspace {WorkspaceId}: missing {TokenKind} token session.")]
    private static partial void LogMissingDeleteSession(
        ILogger logger,
        Guid workspaceId,
        Guid subscriptionId,
        TwitchEventSubTransportMode previousMode,
        string tokenKind);

    /// <summary>
    /// Logs when deleting a superseded subscription returns a non-success HTTP status.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="previousMode">The previous transport mode.</param>
    /// <param name="status">The reported HTTP status.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed deleting superseded Twitch EventSub subscription {SubscriptionId} ({PreviousMode}) for workspace {WorkspaceId} (status: {Status}).")]
    private static partial void LogOldSubscriptionDeleteFailed(
        ILogger logger,
        Guid workspaceId,
        Guid subscriptionId,
        TwitchEventSubTransportMode previousMode,
        string status);

    /// <summary>
    /// Logs when deleting a superseded subscription throws an exception.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="previousMode">The previous transport mode.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Exception deleting superseded Twitch EventSub subscription {SubscriptionId} ({PreviousMode}) for workspace {WorkspaceId}.")]
    private static partial void LogOldSubscriptionDeleteException(
        ILogger logger,
        Guid workspaceId,
        Guid subscriptionId,
        TwitchEventSubTransportMode previousMode,
        Exception exception);

    /// <summary>
    /// Logs a processed Twitch EventSub revocation and resulting health flags.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The resolved workspace identifier, if known.</param>
    /// <param name="subscriptionType">The revoked subscription type.</param>
    /// <param name="status">The Twitch revocation reason status.</param>
    /// <param name="requiresReauth">Whether re-authorization was flagged.</param>
    /// <param name="pendingResubscribe">Whether resubscription was flagged.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Handled Twitch EventSub revocation for '{SubscriptionType}' (workspace={WorkspaceId}, status={Status}, requiresReauth={RequiresReauth}, pendingResubscribe={PendingResubscribe}).")]
    private static partial void LogRevocationHandled(
        ILogger logger,
        Guid? workspaceId,
        string subscriptionType,
        string status,
        bool requiresReauth,
        bool pendingResubscribe);

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Holds per-workspace tracked subscriptions and synchronization lock.
    /// </summary>
    private sealed class WorkspaceState
    {
        /// <summary>
        /// Gets the semaphore serializing synchronization passes for this workspace.
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// Gets the active tracked subscriptions keyed by <c>{type}:{version}</c>.
        /// </summary>
        public ConcurrentDictionary<string, TrackedTransportSubscription> Subscriptions { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gets or sets the last active concrete transport mode for this workspace.
        /// </summary>
        public TwitchEventSubTransportMode? ActiveMode { get; set; }

        /// <summary>
        /// Gets or sets the last Twitch application client identifier used for this workspace.
        /// </summary>
        public string? ClientId { get; set; }

        /// <summary>
        /// Gets or sets the last broadcaster channel identifier registered for this workspace.
        /// </summary>
        public string? ChannelId { get; set; }

        /// <summary>
        /// Gets or sets the last Conduit identifier bound to this workspace, if any.
        /// </summary>
        public Guid? ConduitId { get; set; }
    }

    /// <summary>
    /// Immutable metadata for a single active subscription tracked by <see cref="TwitchEventSubTransportSynchronizer"/>.
    /// </summary>
    /// <param name="SubscriptionId">The Twitch EventSub subscription identifier.</param>
    /// <param name="SubscriptionType">The subscription type string.</param>
    /// <param name="Version">The subscription version string.</param>
    /// <param name="ClientId">The Twitch application client identifier.</param>
    /// <param name="Mode">The active concrete transport mode for this subscription.</param>
    /// <param name="ConduitId">Optional Conduit identifier when using Conduit transport.</param>
    /// <param name="UsesAppToken">Whether the subscription requires an App Access Token to delete.</param>
    private sealed record TrackedTransportSubscription(
        Guid SubscriptionId,
        string SubscriptionType,
        string Version,
        string ClientId,
        TwitchEventSubTransportMode Mode,
        Guid? ConduitId,
        bool UsesAppToken);

    #endregion Private Nested Types
}
