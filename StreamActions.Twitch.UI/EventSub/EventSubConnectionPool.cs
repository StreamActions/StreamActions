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
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Plugins;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Objects;
using StreamActions.Twitch.EventSub.Common;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using TwitchEventSubClient = StreamActions.Twitch.EventSub.EventSub;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Manages sharded Twitch EventSub WebSocket connections per <c>(ClientId, UserAccessToken)</c> credential scope,
/// enforcing Twitch's 100-subscription and 3-connection limits while proactively splitting at 90 subscriptions and handling seamless <c>session_reconnect</c> handoffs.
/// </summary>
public sealed partial class EventSubConnectionPool : IAsyncDisposable
{
    #region Private Fields

    /// <summary>
    /// Dispatcher forwarding verified EventSub notifications into Core normalization and strike forgiveness pipelines.
    /// </summary>
    private readonly TwitchEventSubNotificationDispatcher _dispatcher;

    /// <summary>
    /// WebSocket transport abstraction used to connect and receive EventSub messages.
    /// </summary>
    private readonly IEventSubWebSocketTransport _transport;

    /// <summary>
    /// Helix EventSub subscription API abstraction.
    /// </summary>
    private readonly IEventSubSubscriptionApiClient _subscriptionApiClient;

    /// <summary>
    /// Time provider governing welcome timeouts and keepalive watchdog timers.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Pool configuration options.
    /// </summary>
    private readonly EventSubConnectionPoolOptions _options;

    /// <summary>
    /// Logger instance for shard lifecycle, reconnect, and revocation diagnostics.
    /// </summary>
    private readonly ILogger<EventSubConnectionPool> _logger;

    /// <summary>
    /// Optional node topology governing whether platform source connections are enabled on this node.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router governing per-workspace ownership on source shards.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Optional partition lease coordinator emitting <c>source</c> ownership rebalance transitions.
    /// </summary>
    private readonly IPartitionLeaseCoordinator? _partitionLeaseCoordinator;

    /// <summary>
    /// Optional callback invoked when a previously tracked workspace transitions onto this node during rebalance.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, Func<CancellationToken, ValueTask>> _workspaceAcquireCallbacks = new();

    /// <summary>
    /// Tracks workspaces currently connected to this pool so released workspaces can be disconnected on rebalance.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _trackedWorkspaces = new();

    /// <summary>
    /// Active credential scope pools keyed by <c>(ClientId, UserAccessToken)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<EventSubPoolScopeKey, CredentialScopeState> _scopes = new();

    /// <summary>
    /// Cancellation source signaled when the entire pool is disposed.
    /// </summary>
    private readonly CancellationTokenSource _disposeCts = new();

    /// <summary>
    /// Indicates whether the pool has been disposed (<c>1</c>) or is active (<c>0</c>).
    /// </summary>
    private int _disposed;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubConnectionPool"/> class.
    /// </summary>
    /// <param name="dispatcher">The EventSub notification dispatcher.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="options">Optional pool configuration options.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="nodeTopology">Optional node topology for source/shard gating.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    /// <param name="partitionLeaseCoordinator">Optional partition lease coordinator for dynamic rebalance notifications.</param>
    [ActivatorUtilitiesConstructor]
    public EventSubConnectionPool(
        TwitchEventSubNotificationDispatcher dispatcher,
        TimeProvider? timeProvider = null,
        IOptions<EventSubConnectionPoolOptions>? options = null,
        ILogger<EventSubConnectionPool>? logger = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
        : this(
            dispatcher,
            new DefaultEventSubWebSocketTransport(timeProvider ?? TimeProvider.System),
            new DefaultEventSubSubscriptionApiClient(),
            timeProvider,
            options?.Value,
            logger,
            nodeTopology,
            shardRouter,
            partitionLeaseCoordinator)
    {
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubConnectionPool"/> class with injectable transport and Helix API seams for offline testing.
    /// </summary>
    /// <param name="dispatcher">The EventSub notification dispatcher.</param>
    /// <param name="transport">The WebSocket transport seam.</param>
    /// <param name="subscriptionApiClient">The EventSub Helix subscription API seam.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="options">Optional pool configuration options.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="nodeTopology">Optional node topology for source/shard gating.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    /// <param name="partitionLeaseCoordinator">Optional partition lease coordinator for dynamic rebalance notifications.</param>
    internal EventSubConnectionPool(
        TwitchEventSubNotificationDispatcher dispatcher,
        IEventSubWebSocketTransport transport,
        IEventSubSubscriptionApiClient subscriptionApiClient,
        TimeProvider? timeProvider = null,
        EventSubConnectionPoolOptions? options = null,
        ILogger<EventSubConnectionPool>? logger = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(subscriptionApiClient);

        this._dispatcher = dispatcher;
        this._transport = transport;
        this._subscriptionApiClient = subscriptionApiClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._options = options ?? new EventSubConnectionPoolOptions();
        this._logger = logger ?? NullLogger<EventSubConnectionPool>.Instance;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;

        this._partitionLeaseCoordinator?.OwnershipChanged += this.OnPartitionOwnershipChanged;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Determines whether the current node should establish EventSub source connections for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns><see langword="true"/> if this node runs platform sources and owns <paramref name="workspaceId"/>; otherwise, <see langword="false"/>.</returns>
    public bool ShouldConnectWorkspace(Guid workspaceId) =>
        workspaceId != Guid.Empty
        && (this._nodeTopology is null
            || (this._nodeTopology.RunsPlatformSources
                && (this._nodeTopology.Mode != NodeMode.Source
                    || this._shardRouter is null
                    || this._shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))));

    /// <summary>
    /// Subscribes to a Twitch EventSub topic on an active or newly opened WebSocket shard for the credential scope of <paramref name="request"/>.
    /// </summary>
    /// <param name="request">The subscription request and workspace context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="EventSubSubscription"/> returned by Twitch Helix.</returns>
    public async Task<EventSubSubscription> SubscribeAsync(
        EventSubSubscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(request));
        }

        ArgumentNullException.ThrowIfNull(request.Session);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SubscriptionType);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Version);
        ArgumentNullException.ThrowIfNull(request.Condition);

        if (!this.ShouldConnectWorkspace(request.WorkspaceId))
        {
            LogWorkspaceSkippedForTopology(
                this._logger,
                request.WorkspaceId,
                request.SubscriptionType,
                this._nodeTopology?.Mode ?? NodeMode.AllInOne);

            return new EventSubSubscription
            {
                Type = request.SubscriptionType,
                Version = request.Version,
                Condition = request.Condition,
            };
        }

        EventSubPoolScopeKey scopeKey = ResolveScopeKey(request.Session);
        CredentialScopeState scopeState = this._scopes.GetOrAdd(scopeKey, static key => new CredentialScopeState(key));

        int maxPerShard = Math.Clamp(this._options.MaxSubscriptionsPerShard, 1, EventSubConnectionPoolOptions.TwitchMaxSubscriptionsPerShard);
        int splitThreshold = Math.Clamp(this._options.ShardSplitThreshold, 1, maxPerShard);
        int maxConnections = Math.Clamp(this._options.MaxConnectionsPerCredentialPair, 1, EventSubConnectionPoolOptions.TwitchMaxConnectionsPerCredentialPair);

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this._disposeCts.Token);
        await scopeState.Gate.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        try
        {
            scopeState.PruneDisconnectedShards();

            ShardState? targetShard = scopeState.FindShardUnderCount(splitThreshold);
            targetShard ??= scopeState.Shards.Count < maxConnections
                    ? await this.OpenNewShardAsync(scopeState, linkedCts.Token).ConfigureAwait(false)
                    : scopeState.FindShardUnderCount(maxPerShard)
                        ?? throw new InvalidOperationException(
                            $"Maximum EventSub WebSocket subscription capacity reached ({maxConnections} connections x {maxPerShard} subscriptions) for this credential scope.");

            EventSubSubscriptionCreationParameters parameters = new()
            {
                Type = request.SubscriptionType,
                Version = request.Version,
                Condition = request.Condition,
                Transport = new EventSubTransport
                {
                    Method = EventSubTransport.TransportMethod.Websocket,
                    SessionId = targetShard.SessionId,
                },
            };

            ResponseData<EventSubSubscription>? response = await this._subscriptionApiClient
                .CreateSubscriptionAsync(request.Session, parameters, linkedCts.Token)
                .ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode || response.Data is not { Count: > 0 })
            {
                throw new InvalidOperationException(
                    $"Failed to create EventSub subscription '{request.SubscriptionType}' on shard '{targetShard.SessionId}' (status: {response?.Status}).");
            }

            EventSubSubscription created = response.Data[0];
            Guid subscriptionId = created.Id ?? Guid.NewGuid();
            int cost = created.Cost ?? 0;

            targetShard.AddSubscription(
                new TrackedSubscription(
                    subscriptionId,
                    request.WorkspaceId,
                    request.PlatformOrigin,
                    request.ChannelId,
                    request.ChannelLogin,
                    cost));
            this._trackedWorkspaces[request.WorkspaceId] = 0;

            return created;
        }
        finally
        {
            _ = scopeState.Gate.Release();
        }
    }

    /// <summary>
    /// Unsubscribes and deletes an EventSub subscription via Twitch Helix, decrementing the owning shard's count and cost.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier owning the subscription.</param>
    /// <param name="subscriptionId">The EventSub subscription identifier.</param>
    /// <param name="session">The authorized <see cref="TwitchSession"/> owning the subscription.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the subscription was deleted or removed; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> UnsubscribeAsync(
        Guid workspaceId,
        Guid subscriptionId,
        TwitchSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        if (workspaceId == Guid.Empty || subscriptionId == Guid.Empty)
        {
            return false;
        }

        JsonApiResponse? response = await this._subscriptionApiClient
            .DeleteSubscriptionAsync(session, subscriptionId, cancellationToken)
            .ConfigureAwait(false);

        if (response is null || !response.IsSuccessStatusCode)
        {
            return false;
        }

        EventSubPoolScopeKey scopeKey = ResolveScopeKey(session);
        if (this._scopes.TryGetValue(scopeKey, out CredentialScopeState? scopeState))
        {
            await scopeState.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                foreach (ShardState shard in scopeState.Shards)
                {
                    if (shard.RemoveSubscription(subscriptionId))
                    {
                        break;
                    }
                }
            }
            finally
            {
                _ = scopeState.Gate.Release();
            }
        }

        return true;
    }

    /// <summary>
    /// Disconnects and cleans up any WebSocket shards exclusively serving <paramref name="workspaceId"/>, or removes its tracked subscriptions from shared shards.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to disconnect.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous cleanup operation.</returns>
    public async Task DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        List<ShardState> shardsToClose = [];
        foreach (KeyValuePair<EventSubPoolScopeKey, CredentialScopeState> entry in this._scopes)
        {
            CredentialScopeState scopeState = entry.Value;
            await scopeState.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                for (int i = scopeState.Shards.Count - 1; i >= 0; i--)
                {
                    ShardState shard = scopeState.Shards[i];
                    shard.RemoveWorkspaceSubscriptions(workspaceId);
                    if (shard.SubscriptionCount == 0)
                    {
                        scopeState.Shards.RemoveAt(i);
                        shardsToClose.Add(shard);
                    }
                }
            }
            finally
            {
                _ = scopeState.Gate.Release();
            }
        }

        foreach (ShardState shard in shardsToClose)
        {
            await shard.ShutdownAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns diagnostic snapshots for all active shards matching <paramref name="session"/>'s credential scope.
    /// </summary>
    /// <param name="session">The <see cref="TwitchSession"/> identifying the <c>(ClientId, UserAccessToken)</c> scope.</param>
    /// <returns>A read-only list of <see cref="EventSubShardSnapshot"/> instances.</returns>
    public IReadOnlyList<EventSubShardSnapshot> GetShardSnapshots(TwitchSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        EventSubPoolScopeKey scopeKey = ResolveScopeKey(session);
        if (!this._scopes.TryGetValue(scopeKey, out CredentialScopeState? scopeState))
        {
            return [];
        }

        scopeState.Gate.Wait();
        try
        {
            scopeState.PruneDisconnectedShards();
            return [.. scopeState.Shards.Select(static s => s.ToSnapshot())];
        }
        finally
        {
            _ = scopeState.Gate.Release();
        }
    }

    /// <summary>
    /// Returns diagnostic snapshots for all active shards currently serving subscriptions owned by <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>A read-only list of <see cref="EventSubShardSnapshot"/> instances serving <paramref name="workspaceId"/>.</returns>
    public IReadOnlyList<EventSubShardSnapshot> GetWorkspaceShardSnapshots(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty || Volatile.Read(ref this._disposed) != 0)
        {
            return [];
        }

        List<EventSubShardSnapshot> snapshots = [];
        foreach (KeyValuePair<EventSubPoolScopeKey, CredentialScopeState> entry in this._scopes)
        {
            CredentialScopeState scopeState = entry.Value;
            try
            {
                scopeState.Gate.Wait();
            }
            catch (ObjectDisposedException)
            {
                continue;
            }

            try
            {
                scopeState.PruneDisconnectedShards();
                foreach (ShardState shard in scopeState.Shards)
                {
                    if (shard.HasWorkspaceSubscription(workspaceId))
                    {
                        snapshots.Add(shard.ToSnapshot());
                    }
                }
            }
            finally
            {
                _ = scopeState.Gate.Release();
            }
        }

        return snapshots;
    }

    /// <summary>
    /// Returns diagnostic snapshots for all active shards across all credential scopes in the pool.
    /// </summary>
    /// <returns>A read-only list of <see cref="EventSubShardSnapshot"/> instances.</returns>
    public IReadOnlyList<EventSubShardSnapshot> GetAllShardSnapshots()
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return [];
        }

        List<EventSubShardSnapshot> snapshots = [];
        foreach (KeyValuePair<EventSubPoolScopeKey, CredentialScopeState> entry in this._scopes)
        {
            CredentialScopeState scopeState = entry.Value;
            try
            {
                scopeState.Gate.Wait();
            }
            catch (ObjectDisposedException)
            {
                continue;
            }

            try
            {
                scopeState.PruneDisconnectedShards();
                foreach (ShardState shard in scopeState.Shards)
                {
                    snapshots.Add(shard.ToSnapshot());
                }
            }
            finally
            {
                _ = scopeState.Gate.Release();
            }
        }

        return snapshots;
    }

    /// <summary>
    /// Registers an optional callback invoked when <paramref name="workspaceId"/> is acquired during a dynamic <c>source</c> partition rebalance.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="acquireCallback">The asynchronous connect callback.</param>
    public void RegisterWorkspaceAcquireCallback(Guid workspaceId, Func<CancellationToken, ValueTask> acquireCallback)
    {
        ArgumentNullException.ThrowIfNull(acquireCallback);
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        this._workspaceAcquireCallbacks[workspaceId] = acquireCallback;
    }

    /// <summary>
    /// Disconnects released workspaces and reconnects acquired workspaces for a <c>source</c> partition ownership change.
    /// </summary>
    /// <param name="args">The partition ownership change event arguments.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous rebalance handling.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Rebalance callbacks must isolate per-workspace errors so remaining workspaces still transition.")]
    internal async Task ReconcileOwnershipChangeAsync(PartitionOwnershipChangedEventArgs args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (!string.Equals(args.Role, "source", StringComparison.OrdinalIgnoreCase)
            || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        foreach (Guid workspaceId in this._trackedWorkspaces.Keys.ToList())
        {
            bool released = !this.ShouldConnectWorkspace(workspaceId)
                || (this._shardRouter is not null
                    && args.ReleasedBuckets.Contains(this._shardRouter.GetShardForWorkspace(workspaceId)));
            if (released)
            {
                _ = this._trackedWorkspaces.TryRemove(workspaceId, out _);
                try
                {
                    await this.DisconnectWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Continue disconnecting other released workspaces.
                }
            }
        }

        foreach (KeyValuePair<Guid, Func<CancellationToken, ValueTask>> entry in this._workspaceAcquireCallbacks)
        {
            bool acquired = this.ShouldConnectWorkspace(entry.Key)
                && (this._shardRouter is null
                    || args.AcquiredBuckets.Contains(this._shardRouter.GetShardForWorkspace(entry.Key)));
            if (acquired)
            {
                try
                {
                    await entry.Value(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Continue connecting other acquired workspaces.
                }
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._partitionLeaseCoordinator?.OwnershipChanged -= this.OnPartitionOwnershipChanged;

        await this._disposeCts.CancelAsync().ConfigureAwait(false);

        List<ShardState> allShards = [];
        List<SemaphoreSlim> scopeGates = [];
        foreach (KeyValuePair<EventSubPoolScopeKey, CredentialScopeState> entry in this._scopes)
        {
            CredentialScopeState scopeState = entry.Value;
            await scopeState.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                allShards.AddRange(scopeState.Shards);
                scopeState.Shards.Clear();
                scopeGates.Add(scopeState.Gate);
            }
            finally
            {
                _ = scopeState.Gate.Release();
            }
        }

        this._scopes.Clear();

        foreach (ShardState shard in allShards)
        {
            await shard.ShutdownAsync(CancellationToken.None).ConfigureAwait(false);
        }

        foreach (SemaphoreSlim gate in scopeGates)
        {
            gate.Dispose();
        }

        this._disposeCts.Dispose();
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Cancels a <see cref="CancellationTokenSource"/> timer state without throwing if it has already been disposed.
    /// </summary>
    /// <param name="state">The <see cref="CancellationTokenSource"/> instance.</param>
    private static void CancelTokenSafe(object? state)
    {
        if (state is CancellationTokenSource cts)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Timer fired concurrently with disposal after receive completed.
            }
        }
    }

    /// <summary>
    /// Resolves the <see cref="EventSubPoolScopeKey"/> from <paramref name="session"/>.
    /// </summary>
    /// <param name="session">The authorized user <see cref="TwitchSession"/>.</param>
    /// <returns>The credential scope key.</returns>
    private static EventSubPoolScopeKey ResolveScopeKey(TwitchSession session)
    {
        string? clientId = !string.IsNullOrWhiteSpace(session.CustomClientId)
            ? session.CustomClientId
            : TwitchApi.ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException("Twitch ClientId must be configured on the session or TwitchApi.");
        }

        string? token = session.Token?.OAuth;
        return string.IsNullOrWhiteSpace(token)
            ? throw new InvalidOperationException("A non-empty Twitch user access token is required for EventSub WebSocket pooling.")
            : new EventSubPoolScopeKey(clientId, token);
    }

    /// <summary>
    /// Opens a new WebSocket connection, waits for <c>session_welcome</c>, registers the shard, and starts its receive loop.
    /// </summary>
    /// <param name="scopeState">The owning credential scope state.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The initialized <see cref="ShardState"/>.</returns>
    private async Task<ShardState> OpenNewShardAsync(
        CredentialScopeState scopeState,
        CancellationToken cancellationToken)
    {
        IEventSubWebSocketConnection connection = await this._transport
            .ConnectAsync(this._options.KeepaliveTimeoutSeconds, uri: null, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            EventSubSession welcomeSession = await this.AwaitWelcomeAsync(connection, cancellationToken).ConfigureAwait(false);
            int keepaliveSeconds = welcomeSession.KeepaliveTimeoutSeconds ?? 10;
            string sessionId = welcomeSession.Id ?? throw new InvalidOperationException("EventSub session_welcome omitted session id.");

            ShardState shard = new(connection, sessionId, keepaliveSeconds, this._disposeCts.Token);
            scopeState.Shards.Add(shard);

            Task loopTask = Task.Run(
                () => this.RunShardReceiveLoopAsync(scopeState, shard, connection, shard.Token),
                CancellationToken.None);
            shard.SetLoopTask(loopTask);

            LogShardConnected(this._logger, sessionId, keepaliveSeconds);
            return shard;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Waits for the initial <c>session_welcome</c> message on a freshly opened WebSocket connection using <see cref="_timeProvider"/>.
    /// </summary>
    /// <param name="connection">The connected EventSub WebSocket.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The welcome <see cref="EventSubSession"/> metadata.</returns>
    private async Task<EventSubSession> AwaitWelcomeAsync(
        IEventSubWebSocketConnection connection,
        CancellationToken cancellationToken)
    {
        TimeSpan welcomeTimeout = this._options.WelcomeTimeout > TimeSpan.Zero
            ? this._options.WelcomeTimeout
            : TimeSpan.FromSeconds(30);

        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using ITimer timer = this._timeProvider.CreateTimer(
            CancelTokenSafe,
            timeoutCts,
            welcomeTimeout,
            Timeout.InfiniteTimeSpan);

        EventSubWebsocketResult result = await connection.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
        if (result.Exception is not null)
        {
            if (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                throw new TimeoutException($"Timed out after {welcomeTimeout} waiting for EventSub session_welcome.", result.Exception);
            }

            throw new InvalidOperationException("Failed while awaiting EventSub session_welcome.", result.Exception);
        }

        return result.CloseCode.HasValue
            ? throw new InvalidOperationException($"EventSub WebSocket closed before session_welcome with code {result.CloseCode.Value}.")
            : result.Event is not EventSubEvent welcomeEvent
            || welcomeEvent.Metadata?.MessageType != EventMetadata.MessageTypes.SessionWelcome
            || welcomeEvent.Payload?.Session is not { Id.Length: > 0 } session
            ? throw new InvalidOperationException("Expected EventSub session_welcome message upon WebSocket connect.")
            : session;
    }

    /// <summary>
    /// Continuously reads messages for an active shard connection, handling keepalives, reconnect handoffs, revocations, and notifications.
    /// </summary>
    /// <param name="scopeState">The owning credential scope state.</param>
    /// <param name="shard">The owning shard state.</param>
    /// <param name="connection">The specific connection instance read by this loop.</param>
    /// <param name="shardToken">Cancellation token tied to the shard's lifetime.</param>
    /// <returns>A <see cref="Task"/> completing when the connection ends or is swapped out by reconnect.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background WebSocket receive loops must isolate unexpected errors, clean up the connection, and avoid crashing the host.")]
    private async Task RunShardReceiveLoopAsync(
        CredentialScopeState scopeState,
        ShardState shard,
        IEventSubWebSocketConnection connection,
        CancellationToken shardToken)
    {
        bool handedOffToReplacement = false;

        try
        {
            while (!shardToken.IsCancellationRequested)
            {
                int keepaliveSeconds = Math.Clamp(shard.KeepaliveTimeoutSeconds, 10, 600);
                TimeSpan watchdogTimeout = TimeSpan.FromSeconds(keepaliveSeconds) + this._options.KeepaliveGracePeriod;
                if (watchdogTimeout <= TimeSpan.Zero)
                {
                    watchdogTimeout = TimeSpan.FromSeconds(10);
                }

                EventSubWebsocketResult result;
                using (CancellationTokenSource receiveTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(shardToken))
                {
                    using ITimer keepaliveTimer = this._timeProvider.CreateTimer(
                        CancelTokenSafe,
                        receiveTimeoutCts,
                        watchdogTimeout,
                        Timeout.InfiniteTimeSpan);

                    try
                    {
                        result = await connection.ReceiveAsync(receiveTimeoutCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!shardToken.IsCancellationRequested && receiveTimeoutCts.IsCancellationRequested)
                    {
                        LogShardKeepaliveExpired(this._logger, shard.SessionId, watchdogTimeout);
                        break;
                    }
                    catch (OperationCanceledException) when (shardToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (!shardToken.IsCancellationRequested
                        && receiveTimeoutCts.IsCancellationRequested
                        && result.Exception is OperationCanceledException)
                    {
                        LogShardKeepaliveExpired(this._logger, shard.SessionId, watchdogTimeout);
                        break;
                    }
                }

                if (result.CloseCode.HasValue)
                {
                    LogShardClosed(this._logger, shard.SessionId, result.CloseCode.Value);
                    break;
                }

                if (result.Exception is not null)
                {
                    if (!shardToken.IsCancellationRequested)
                    {
                        LogShardReceiveFailure(this._logger, shard.SessionId, result.Exception);
                    }

                    break;
                }

                if (result.IsDuplicate == true || result.Event is null)
                {
                    continue;
                }

                EventMetadata.MessageTypes? messageType = result.Event.Metadata?.MessageType;
                if (messageType is EventMetadata.MessageTypes.SessionKeepAlive
                    or EventMetadata.MessageTypes.SessionWelcome)
                {
                    continue;
                }

                if (messageType == EventMetadata.MessageTypes.SessionReconnect)
                {
                    Uri? reconnectUrl = (result.Event as EventSubEvent)?.Payload?.Session?.ReconnectUrl;
                    if (reconnectUrl is not null)
                    {
                        handedOffToReplacement = await this.TryPerformReconnectAsync(
                            scopeState,
                            shard,
                            connection,
                            reconnectUrl,
                            shardToken).ConfigureAwait(false);

                        if (handedOffToReplacement)
                        {
                            return;
                        }
                    }

                    continue;
                }

                if (messageType == EventMetadata.MessageTypes.Revocation)
                {
                    this.HandleRevocation(shard, result.Event);
                    continue;
                }

                if (messageType == EventMetadata.MessageTypes.Notification)
                {
                    await this.DispatchNotificationSafeAsync(shard, result.Event, shardToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown or cancellation.
        }
        catch (Exception ex)
        {
            LogShardReceiveFailure(this._logger, shard.SessionId, ex);
        }
        finally
        {
            if (!handedOffToReplacement && ReferenceEquals(shard.Connection, connection))
            {
                shard.MarkDisconnected();
                await connection.CloseAsync(WebSocketCloseStatus.NormalClosure, "Shard closed", CancellationToken.None).ConfigureAwait(false);
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Opens a replacement socket to <paramref name="reconnectUrl"/>, awaits <c>session_welcome</c>, swaps the active shard seamlessly, and closes the old socket.
    /// </summary>
    /// <param name="scopeState">The owning credential scope state.</param>
    /// <param name="shard">The shard being reconnected.</param>
    /// <param name="oldConnection">The previous WebSocket connection.</param>
    /// <param name="reconnectUrl">The Twitch-provided reconnect URL.</param>
    /// <param name="shardToken">Cancellation token tied to the shard's lifetime.</param>
    /// <returns><see langword="true"/> if the seamless swap succeeded; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Reconnect failures must be logged and allow the caller to continue or tear down cleanly without crashing the background loop.")]
    private async Task<bool> TryPerformReconnectAsync(
        CredentialScopeState scopeState,
        ShardState shard,
        IEventSubWebSocketConnection oldConnection,
        Uri reconnectUrl,
        CancellationToken shardToken)
    {
        IEventSubWebSocketConnection? replacement = null;
        try
        {
            replacement = await this._transport
                .ConnectAsync(keepaliveTimeoutSeconds: null, reconnectUrl, shardToken)
                .ConfigureAwait(false);

            EventSubSession welcomeSession = await this.AwaitWelcomeAsync(replacement, shardToken).ConfigureAwait(false);
            string newSessionId = welcomeSession.Id ?? throw new InvalidOperationException("Reconnect session_welcome omitted session id.");
            int newKeepalive = welcomeSession.KeepaliveTimeoutSeconds ?? shard.KeepaliveTimeoutSeconds;

            await scopeState.Gate.WaitAsync(shardToken).ConfigureAwait(false);
            try
            {
                shard.SwapConnection(replacement, newSessionId, newKeepalive);
            }
            finally
            {
                _ = scopeState.Gate.Release();
            }

            Task replacementLoop = Task.Run(
                () => this.RunShardReceiveLoopAsync(scopeState, shard, replacement, shardToken),
                CancellationToken.None);
            shard.SetLoopTask(replacementLoop);

            await oldConnection.CloseAsync(WebSocketCloseStatus.NormalClosure, "Reconnected", CancellationToken.None).ConfigureAwait(false);
            await oldConnection.DisposeAsync().ConfigureAwait(false);

            LogShardReconnected(this._logger, newSessionId);
            return true;
        }
        catch (Exception ex)
        {
            LogShardReconnectFailed(this._logger, shard.SessionId, ex);
            if (replacement is not null)
            {
                await replacement.DisposeAsync().ConfigureAwait(false);
            }

            return false;
        }
    }

    /// <summary>
    /// Handles dynamic partition lease ownership changes for the <c>source</c> role on a background task.
    /// </summary>
    /// <param name="sender">The partition lease coordinator.</param>
    /// <param name="args">The ownership change details.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event handler background tasks must swallow disposal and transient errors.")]
    private void OnPartitionOwnershipChanged(object? sender, PartitionOwnershipChangedEventArgs args)
    {
        if (!string.Equals(args.Role, "source", StringComparison.OrdinalIgnoreCase)
            || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await this.ReconcileOwnershipChangeAsync(args, this._disposeCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Ignored during shutdown or transient rebalance failures.
            }
        });
    }

    /// <summary>
    /// Handles a Twitch EventSub revocation message by removing the revoked subscription from the shard's tracked counts and cost
    /// and notifying <see cref="TwitchEventSubNotificationDispatcher"/>.
    /// </summary>
    /// <param name="shard">The owning shard.</param>
    /// <param name="eventData">The revocation event.</param>
    private void HandleRevocation(ShardState shard, IEventSubEvent eventData)
    {
        EventSubSubscription? subscription = (eventData as EventSubEvent)?.Payload?.Subscription;
        Guid? revokedWorkspaceId = null;
        if (subscription?.Id is Guid subscriptionId)
        {
            if (shard.TryResolveWorkspaceContext(subscriptionId, out TrackedSubscription? context) && context is not null)
            {
                revokedWorkspaceId = context.WorkspaceId;
            }

            _ = shard.RemoveSubscription(subscriptionId);
        }

        LogSubscriptionRevoked(
            this._logger,
            shard.SessionId,
            subscription?.Type ?? eventData.Metadata?.SubscriptionType ?? "unknown",
            subscription?.Status?.ToString() ?? "unknown");

        _ = Task.Run(() => this.DispatchRevocationSafeAsync(revokedWorkspaceId, subscription));
    }

    /// <summary>
    /// Forwards a revocation notification on a background task while isolating errors from the WebSocket receive loop.
    /// </summary>
    /// <param name="workspaceId">Optional resolved workspace identifier.</param>
    /// <param name="subscription">The revoked subscription payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous forwarding operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Revocation callback failures must not disrupt the WebSocket receive loop.")]
    private async Task DispatchRevocationSafeAsync(Guid? workspaceId, EventSubSubscription? subscription)
    {
        try
        {
            await this._dispatcher
                .DispatchRevocationAsync(workspaceId, subscription, this._disposeCts.Token)
                .ConfigureAwait(false);
        }
        catch
        {
            // Revocation callback failures must not disrupt the WebSocket receive loop.
        }
    }

    /// <summary>
    /// Dispatches a received EventSub notification using the owning subscription's workspace context without letting handler errors crash the receive loop.
    /// </summary>
    /// <param name="shard">The owning shard.</param>
    /// <param name="eventData">The deserialized notification event.</param>
    /// <param name="cancellationToken">Cancellation token for the dispatch operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous dispatch.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Dispatcher failures must not terminate the EventSub WebSocket receive loop.")]
    private async Task DispatchNotificationSafeAsync(
        ShardState shard,
        IEventSubEvent eventData,
        CancellationToken cancellationToken)
    {
        Guid? subscriptionId = (eventData as EventSubEvent)?.Payload?.Subscription?.Id;
        if (!shard.TryResolveWorkspaceContext(subscriptionId, out TrackedSubscription? context) || context is null)
        {
            LogNotificationMissingWorkspaceContext(this._logger, shard.SessionId, eventData.Metadata?.SubscriptionType ?? "unknown");
            return;
        }

        try
        {
            await this._dispatcher.DispatchAsync(
                context.WorkspaceId,
                context.PlatformOrigin,
                eventData,
                context.ChannelId,
                context.ChannelLogin,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Clean shutdown.
        }
        catch (Exception ex)
        {
            LogNotificationDispatchFailed(this._logger, context.WorkspaceId, eventData.Metadata?.SubscriptionType ?? "unknown", ex);
        }
    }

    /// <summary>
    /// Logs when a new EventSub WebSocket shard completes its <c>session_welcome</c> handshake.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The Twitch EventSub session ID.</param>
    /// <param name="keepaliveTimeoutSeconds">The negotiated keepalive timeout in seconds.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Twitch EventSub shard '{SessionId}' connected (keepalive: {KeepaliveTimeoutSeconds}s).")]
    private static partial void LogShardConnected(ILogger logger, string sessionId, int keepaliveTimeoutSeconds);

    /// <summary>
    /// Logs when an EventSub shard completes a seamless <c>session_reconnect</c> swap.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="newSessionId">The new Twitch EventSub session ID.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Twitch EventSub shard swapped seamlessly to new session '{NewSessionId}'.")]
    private static partial void LogShardReconnected(ILogger logger, string newSessionId);

    /// <summary>
    /// Logs when a <c>session_reconnect</c> attempt fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The current session ID.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch EventSub reconnect failed for shard '{SessionId}'.")]
    private static partial void LogShardReconnectFailed(ILogger logger, string sessionId, Exception exception);

    /// <summary>
    /// Logs when a shard keepalive watchdog expires without receiving traffic.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The shard session ID.</param>
    /// <param name="timeout">The elapsed watchdog timeout.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch EventSub shard '{SessionId}' keepalive expired after {Timeout}; closing shard.")]
    private static partial void LogShardKeepaliveExpired(ILogger logger, string sessionId, TimeSpan timeout);

    /// <summary>
    /// Logs when a shard WebSocket closes cleanly or with a Twitch close code.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The shard session ID.</param>
    /// <param name="closeCode">The reported Twitch close code.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Twitch EventSub shard '{SessionId}' closed with code {CloseCode}.")]
    private static partial void LogShardClosed(ILogger logger, string sessionId, TwitchEventSubClient.CloseCodes closeCode);

    /// <summary>
    /// Logs when reading from a shard WebSocket fails with an exception.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The shard session ID.</param>
    /// <param name="exception">The receive exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch EventSub shard '{SessionId}' receive loop failed.")]
    private static partial void LogShardReceiveFailure(ILogger logger, string sessionId, Exception exception);

    /// <summary>
    /// Logs when Twitch revokes an EventSub subscription on a shard.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The shard session ID.</param>
    /// <param name="subscriptionType">The revoked subscription type.</param>
    /// <param name="status">The Twitch revocation status.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch EventSub subscription '{SubscriptionType}' on shard '{SessionId}' was revoked with status '{Status}'.")]
    private static partial void LogSubscriptionRevoked(ILogger logger, string sessionId, string subscriptionType, string status);

    /// <summary>
    /// Logs when a notification arrives without a matching tracked workspace subscription context.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="sessionId">The shard session ID.</param>
    /// <param name="subscriptionType">The notification subscription type.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "No workspace context found for EventSub notification '{SubscriptionType}' on shard '{SessionId}'.")]
    private static partial void LogNotificationMissingWorkspaceContext(ILogger logger, string sessionId, string subscriptionType);

    /// <summary>
    /// Logs when dispatching a normalized EventSub notification throws an unexpected exception.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="subscriptionType">The notification subscription type.</param>
    /// <param name="exception">The exception thrown by the dispatcher.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch EventSub notification '{SubscriptionType}' for workspace {WorkspaceId}.")]
    private static partial void LogNotificationDispatchFailed(ILogger logger, Guid workspaceId, string subscriptionType, Exception exception);

    /// <summary>
    /// Logs when a workspace EventSub subscription is skipped because this node does not own platform sources for the workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="subscriptionType">The EventSub subscription type.</param>
    /// <param name="mode">The active node mode.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped Twitch EventSub subscription '{SubscriptionType}' for workspace {WorkspaceId} under node mode {Mode}.")]
    private static partial void LogWorkspaceSkippedForTopology(ILogger logger, Guid workspaceId, string subscriptionType, NodeMode mode);

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Credential scope key grouping WebSocket shards by <c>(ClientId, UserAccessToken)</c>.
    /// </summary>
    /// <param name="ClientId">The Twitch application client identifier.</param>
    /// <param name="UserAccessToken">The user OAuth access token.</param>
    private readonly record struct EventSubPoolScopeKey(string ClientId, string UserAccessToken)
    {
        /// <inheritdoc/>
        public override string ToString() => $"ClientId={this.ClientId}, Token=[REDACTED]";
    }

    /// <summary>
    /// Holds the lock and active shard list for a single <see cref="EventSubPoolScopeKey"/>.
    /// </summary>
    /// <param name="scopeKey">The owning credential scope key.</param>
    private sealed class CredentialScopeState(EventSubPoolScopeKey scopeKey)
    {
        /// <summary>
        /// Gets the credential scope key.
        /// </summary>
        public EventSubPoolScopeKey ScopeKey { get; } = scopeKey;

        /// <summary>
        /// Gets the semaphore serializing shard selection, creation, and reconnect swaps within this credential scope.
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// Gets the active shards belonging to this credential scope.
        /// </summary>
        public List<ShardState> Shards { get; } = [];

        /// <summary>
        /// Removes disconnected shards from <see cref="Shards"/>.
        /// </summary>
        public void PruneDisconnectedShards()
        {
            for (int i = this.Shards.Count - 1; i >= 0; i--)
            {
                if (!this.Shards[i].IsConnected)
                {
                    this.Shards.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Finds the connected shard with the lowest subscription count strictly below <paramref name="limit"/>.
        /// </summary>
        /// <param name="limit">The exclusive subscription count upper bound.</param>
        /// <returns>The matching <see cref="ShardState"/>, or <see langword="null"/> if none qualify.</returns>
        public ShardState? FindShardUnderCount(int limit)
        {
            ShardState? best = null;
            foreach (ShardState shard in this.Shards)
            {
                if (!shard.IsConnected)
                {
                    continue;
                }

                int count = shard.SubscriptionCount;
                if (count < limit && (best is null || count < best.SubscriptionCount))
                {
                    best = shard;
                }
            }

            return best;
        }
    }

    /// <summary>
    /// Represents a tracked EventSub subscription assigned to a WebSocket shard.
    /// </summary>
    /// <param name="SubscriptionId">The Twitch subscription identifier.</param>
    /// <param name="WorkspaceId">The owning workspace identifier.</param>
    /// <param name="PlatformOrigin">The workspace origin role.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    /// <param name="ChannelLogin">The channel login.</param>
    /// <param name="Cost">The Twitch subscription cost.</param>
    private sealed record TrackedSubscription(
        Guid SubscriptionId,
        Guid WorkspaceId,
        PlatformEventOrigin PlatformOrigin,
        string ChannelId,
        string ChannelLogin,
        int Cost);

    /// <summary>
    /// Mutable runtime state for a single EventSub WebSocket shard, supporting seamless <c>session_reconnect</c> connection swaps.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Initializes a new instance of the <see cref="ShardState"/> class.
    /// </para>
    /// </remarks>
    /// <param name="connection">The connected EventSub WebSocket.</param>
    /// <param name="sessionId">The initial welcome session ID.</param>
    /// <param name="keepaliveTimeoutSeconds">The negotiated keepalive timeout in seconds.</param>
    /// <param name="poolToken">The pool-level disposal cancellation token.</param>
    private sealed class ShardState(
        IEventSubWebSocketConnection connection,
        string sessionId,
        int keepaliveTimeoutSeconds,
        CancellationToken poolToken)
    {
        /// <summary>
        /// Cancellation source linked to the pool disposal token for stopping this shard.
        /// </summary>
        private readonly CancellationTokenSource _shardCts = CancellationTokenSource.CreateLinkedTokenSource(poolToken);

        /// <summary>
        /// Active subscriptions bound to this shard keyed by subscription ID.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, TrackedSubscription> _subscriptions = new();

        /// <summary>
        /// Current active WebSocket connection for this shard.
        /// </summary>
        private IEventSubWebSocketConnection _connection = connection;

        /// <summary>
        /// Current background receive loop task.
        /// </summary>
        private Task? _loopTask;

        /// <summary>
        /// Total cost across all active subscriptions on this shard.
        /// </summary>
        private int _totalCost;

        /// <summary>
        /// Whether this shard is still connected (<c>1</c>) or disconnected (<c>0</c>).
        /// </summary>
        private int _isConnected = 1;

        /// <summary>
        /// Number of completed <c>session_reconnect</c> swaps.
        /// </summary>
        private int _reconnectCount;

        /// <summary>
        /// Gets the shard lifetime cancellation token.
        /// </summary>
        public CancellationToken Token => this._shardCts.Token;

        /// <summary>
        /// Gets the active Twitch EventSub session identifier for this shard.
        /// </summary>
        public string SessionId { get; private set; } = sessionId;

        /// <summary>
        /// Gets the negotiated keepalive timeout in seconds.
        /// </summary>
        public int KeepaliveTimeoutSeconds { get; private set; } = keepaliveTimeoutSeconds;

        /// <summary>
        /// Gets the current WebSocket connection instance.
        /// </summary>
        public IEventSubWebSocketConnection Connection => Volatile.Read(ref this._connection);

        /// <summary>
        /// Gets a value indicating whether the shard is currently connected.
        /// </summary>
        public bool IsConnected => Volatile.Read(ref this._isConnected) != 0;

        /// <summary>
        /// Gets the number of active subscriptions on this shard.
        /// </summary>
        public int SubscriptionCount => this._subscriptions.Count;

        /// <summary>
        /// Gets the cumulative cost of active subscriptions on this shard.
        /// </summary>
        public int TotalCost => Volatile.Read(ref this._totalCost);

        /// <summary>
        /// Records the background receive loop task for shutdown synchronization.
        /// </summary>
        /// <param name="loopTask">The running receive loop task.</param>
        public void SetLoopTask(Task loopTask) => Volatile.Write(ref this._loopTask, loopTask);

        /// <summary>
        /// Marks the shard as disconnected.
        /// </summary>
        public void MarkDisconnected() => _ = Interlocked.Exchange(ref this._isConnected, 0);

        /// <summary>
        /// Atomically swaps the underlying WebSocket connection and session metadata during <c>session_reconnect</c>.
        /// </summary>
        /// <param name="newConnection">The newly welcomed WebSocket connection.</param>
        /// <param name="newSessionId">The new Twitch session ID.</param>
        /// <param name="newKeepaliveTimeoutSeconds">The new keepalive timeout in seconds.</param>
        public void SwapConnection(
            IEventSubWebSocketConnection newConnection,
            string newSessionId,
            int newKeepaliveTimeoutSeconds)
        {
            _ = Interlocked.Exchange(ref this._connection, newConnection);
            this.SessionId = newSessionId;
            this.KeepaliveTimeoutSeconds = newKeepaliveTimeoutSeconds;
            _ = Interlocked.Increment(ref this._reconnectCount);
        }

        /// <summary>
        /// Registers a subscription on this shard and updates its tracked cost.
        /// </summary>
        /// <param name="subscription">The subscription metadata.</param>
        public void AddSubscription(TrackedSubscription subscription)
        {
            if (this._subscriptions.TryAdd(subscription.SubscriptionId, subscription))
            {
                _ = Interlocked.Add(ref this._totalCost, subscription.Cost);
            }
        }

        /// <summary>
        /// Removes a subscription from this shard and updates its tracked cost.
        /// </summary>
        /// <param name="subscriptionId">The subscription identifier.</param>
        /// <returns><see langword="true"/> if removed; otherwise, <see langword="false"/>.</returns>
        public bool RemoveSubscription(Guid subscriptionId)
        {
            if (this._subscriptions.TryRemove(subscriptionId, out TrackedSubscription? removed))
            {
                _ = Interlocked.Add(ref this._totalCost, -removed.Cost);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Removes all subscriptions owned by <paramref name="workspaceId"/> from this shard.
        /// </summary>
        /// <param name="workspaceId">The workspace identifier.</param>
        public void RemoveWorkspaceSubscriptions(Guid workspaceId)
        {
            foreach (KeyValuePair<Guid, TrackedSubscription> entry in this._subscriptions)
            {
                if (entry.Value.WorkspaceId == workspaceId)
                {
                    _ = this.RemoveSubscription(entry.Key);
                }
            }
        }

        /// <summary>
        /// Resolves the workspace context for an inbound notification on this shard.
        /// </summary>
        /// <param name="subscriptionId">Optional subscription ID reported in the notification payload.</param>
        /// <param name="context">The resolved subscription context when available.</param>
        /// <returns><see langword="true"/> if a workspace context was found; otherwise, <see langword="false"/>.</returns>
        public bool TryResolveWorkspaceContext(Guid? subscriptionId, out TrackedSubscription? context)
        {
            if (subscriptionId.HasValue)
            {
                return this._subscriptions.TryGetValue(subscriptionId.Value, out context);
            }

            if (this._subscriptions.Count == 1)
            {
                using IEnumerator<KeyValuePair<Guid, TrackedSubscription>> enumerator = this._subscriptions.GetEnumerator();
                if (enumerator.MoveNext())
                {
                    context = enumerator.Current.Value;
                    return true;
                }
            }

            context = null;
            return false;
        }

        /// <summary>
        /// Determines whether this shard currently holds at least one tracked subscription owned by <paramref name="workspaceId"/>.
        /// </summary>
        /// <param name="workspaceId">The workspace identifier.</param>
        /// <returns><see langword="true"/> if at least one subscription belongs to <paramref name="workspaceId"/>; otherwise, <see langword="false"/>.</returns>
        public bool HasWorkspaceSubscription(Guid workspaceId)
        {
            foreach (KeyValuePair<Guid, TrackedSubscription> entry in this._subscriptions)
            {
                if (entry.Value.WorkspaceId == workspaceId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Captures a point-in-time diagnostic snapshot of this shard.
        /// </summary>
        /// <returns>An <see cref="EventSubShardSnapshot"/>.</returns>
        public EventSubShardSnapshot ToSnapshot() => new(
            this.SessionId,
            this.SubscriptionCount,
            this.TotalCost,
            this.KeepaliveTimeoutSeconds,
            this.IsConnected,
            Volatile.Read(ref this._reconnectCount));

        /// <summary>
        /// Cancels the shard receive loop, closes the active WebSocket connection, and disposes resources cleanly.
        /// </summary>
        /// <param name="cancellationToken">A cancellation token for the close handshake.</param>
        /// <returns>A <see cref="Task"/> representing the asynchronous shutdown.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shutdown must finish cleanup without throwing.")]
        public async Task ShutdownAsync(CancellationToken cancellationToken)
        {
            this.MarkDisconnected();
            await this._shardCts.CancelAsync().ConfigureAwait(false);

            IEventSubWebSocketConnection currentConnection = this.Connection;
            await currentConnection.CloseAsync(WebSocketCloseStatus.NormalClosure, "Pool shutdown", cancellationToken).ConfigureAwait(false);

            Task? runningLoop = Volatile.Read(ref this._loopTask);
            if (runningLoop is not null)
            {
                try
                {
                    await runningLoop.ConfigureAwait(false);
                }
                catch
                {
                    // Loop errors are already handled inside RunShardReceiveLoopAsync.
                }
            }

            await currentConnection.DisposeAsync().ConfigureAwait(false);
            this._shardCts.Dispose();
        }
    }

    #endregion Private Nested Types
}
