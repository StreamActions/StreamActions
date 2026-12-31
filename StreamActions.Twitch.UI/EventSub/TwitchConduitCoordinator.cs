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
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.Api.EventSub.Objects;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Twitch.UI.Abstractions;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using TwitchConduitShardDisabled = StreamActions.Twitch.EventSub.Conduit.Shard.Disabled;
using TwitchEventSubClient = StreamActions.Twitch.EventSub.EventSub;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Describes a Twitch OAuth application client scope evaluated by <see cref="TwitchConduitCoordinator"/>.
/// </summary>
/// <param name="ClientId">The Twitch application client identifier.</param>
/// <param name="WorkspaceId">Optional workspace identifier when scoped to a custom workspace OAuth app; <see langword="null"/> for the instance root app.</param>
/// <param name="IsInstanceApp">Whether this scope uses the instance root application.</param>
/// <param name="WorkspacesForClientId">Number of Twitch-connected workspaces sharing <paramref name="ClientId"/>.</param>
/// <param name="ShardingMode">Active cluster partition assignment mode.</param>
/// <param name="TotalShards">Configured static shard count.</param>
/// <param name="RootOverride">Optional instance-level EventSub transport mode override.</param>
public sealed record TwitchConduitScopeTarget(
    string ClientId,
    Guid? WorkspaceId,
    bool IsInstanceApp,
    int WorkspacesForClientId,
    ShardAssignmentMode ShardingMode,
    int TotalShards,
    string? RootOverride);

/// <summary>
/// Captures a point-in-time diagnostic view of a managed Twitch EventSub Conduit and its shard leases.
/// </summary>
/// <param name="ConduitId">The Twitch Conduit identifier.</param>
/// <param name="ScopeKey">The owning Twitch client identifier.</param>
/// <param name="DesiredShardCount">The desired shard count.</param>
/// <param name="ActiveShardCount">The currently provisioned shard count on Twitch.</param>
/// <param name="PreferredTransportKind">The preferred shard transport mechanism.</param>
/// <param name="ScaleDownCandidateSinceUtc">The UTC timestamp when scale-down cooldown began, if pending.</param>
/// <param name="Shards">The shard lease records for this Conduit scope.</param>
public sealed record TwitchConduitDiagnosticsSnapshot(
    string? ConduitId,
    string ScopeKey,
    int DesiredShardCount,
    int ActiveShardCount,
    PlatformShardTransportKind PreferredTransportKind,
    DateTimeOffset? ScaleDownCandidateSinceUtc,
    IReadOnlyList<PlatformShardLease> Shards);

/// <summary>
/// Coordinates Twitch EventSub Conduit lifecycle, dynamic shard scaling with compaction cooldown,
/// atomic lease-fenced WebSocket and Webhook shard workers, zero-downtime <c>SIGTERM</c> handoff,
/// and <c>conduit.shard.disabled</c> self-healing across source nodes.
/// </summary>
public sealed partial class TwitchConduitCoordinator : IPlatformShardParticipant, IAsyncDisposable
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    /// <summary>
    /// Shard path segment used when registering the Conduit control webhook (<c>conduit.shard.disabled</c>).
    /// </summary>
    private const string _controlWebhookShardSegment = "control";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional DI scope factory used to acquire scoped <see cref="ITwitchWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional root service provider used for lazy cycle-free resolution of optional cluster services.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional test factory creating App Access Token leases for a given optional workspace ID.
    /// </summary>
    private readonly Func<Guid?, CancellationToken, ValueTask<TwitchWorkspaceSessionLease?>>? _appSessionFactory;

    /// <summary>
    /// Optional test factory listing candidate Conduit client scopes.
    /// </summary>
    private readonly Func<CancellationToken, ValueTask<IReadOnlyList<TwitchConduitScopeTarget>>>? _scopeTargetsProvider;

    /// <summary>
    /// Optional test callback returning the count of independent pooled EventSub WebSocket connections.
    /// </summary>
    private readonly Func<double>? _independentConnectionCountProvider;

    /// <summary>
    /// Notification dispatcher routing Conduit notifications, revocations, and shard-disabled events.
    /// </summary>
    private readonly TwitchEventSubNotificationDispatcher _dispatcher;

    /// <summary>
    /// Transport resolver deciding between Direct and Conduit modes and validating HTTPS webhook URLs.
    /// </summary>
    private readonly TwitchEventSubTransportResolver _transportResolver;

    /// <summary>
    /// Helix EventSub and Conduit API client abstraction.
    /// </summary>
    private readonly IEventSubSubscriptionApiClient _apiClient;

    /// <summary>
    /// WebSocket transport abstraction for opening Conduit shard connections.
    /// </summary>
    private readonly IEventSubWebSocketTransport _webSocketTransport;

    /// <summary>
    /// Persistent store for per-client-ID Conduit state and webhook signing secrets.
    /// </summary>
    private readonly IPlatformConduitStateStore _conduitStateStore;

    /// <summary>
    /// Persistent lease store coordinating shard ownership and fencing tokens across source nodes.
    /// </summary>
    private readonly IPlatformShardLeaseStore _shardLeaseStore;

    /// <summary>
    /// Coordinator timing, cooldown, and load-weight options.
    /// </summary>
    private readonly TwitchConduitCoordinatorOptions _options;

    /// <summary>
    /// Time provider governing cooldowns, assignment timeouts, keepalives, and drain waits.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for Conduit coordination diagnostics.
    /// </summary>
    private readonly ILogger<TwitchConduitCoordinator> _logger;

    /// <summary>
    /// Gate serializing short reconciliation and shard-state transitions without spanning WebSocket receive loops or drain waits.
    /// </summary>
    private readonly SemaphoreSlim _reconcileGate = new(1, 1);

    /// <summary>
    /// Active locally owned Conduit shards keyed by <c>(ClientId, ShardIndex)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<OwnedShardKey, ManagedConduitShard> _ownedShards = new();

    /// <summary>
    /// Tracks Conduit IDs whose <c>conduit.shard.disabled</c> v1 subscription has been verified in this process.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _verifiedControlSubscriptions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Tracks the latest cluster instance identifier observed during reconciliation.
    /// </summary>
    private string _currentInstanceId = string.Empty;

    /// <summary>
    /// Tracks the latest public webhook base URL observed during reconciliation.
    /// </summary>
    private string? _lastPublicWebhookBaseUrl;

    /// <summary>
    /// Tracks whether this node is currently draining (<c>1</c>) or active (<c>0</c>).
    /// </summary>
    private int _isDraining;

    /// <summary>
    /// Tracks whether this coordinator has been disposed (<c>1</c>) or is active (<c>0</c>).
    /// </summary>
    private int _disposed;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchConduitCoordinator"/> class for dependency injection.
    /// </summary>
    /// <param name="scopeFactory">The service scope factory for resolving scoped session providers.</param>
    /// <param name="serviceProvider">The root service provider for lazy resolution of optional cluster services.</param>
    /// <param name="dispatcher">The EventSub notification dispatcher.</param>
    /// <param name="transportResolver">The EventSub transport resolver.</param>
    /// <param name="conduitStateStore">The persistent Conduit state store.</param>
    /// <param name="shardLeaseStore">The persistent shard lease store.</param>
    /// <param name="options">Optional coordinator configuration options.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchConduitCoordinator(
        IServiceScopeFactory scopeFactory,
        IServiceProvider serviceProvider,
        TwitchEventSubNotificationDispatcher dispatcher,
        TwitchEventSubTransportResolver transportResolver,
        IPlatformConduitStateStore conduitStateStore,
        IPlatformShardLeaseStore shardLeaseStore,
        IOptions<TwitchConduitCoordinatorOptions>? options = null,
        TimeProvider? timeProvider = null,
        ILogger<TwitchConduitCoordinator>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(transportResolver);
        ArgumentNullException.ThrowIfNull(conduitStateStore);
        ArgumentNullException.ThrowIfNull(shardLeaseStore);

        TimeProvider resolvedTimeProvider = timeProvider ?? TimeProvider.System;
        this._scopeFactory = scopeFactory;
        this._serviceProvider = serviceProvider;
        this._dispatcher = dispatcher;
        this._transportResolver = transportResolver;
        this._apiClient = new DefaultEventSubSubscriptionApiClient();
        this._webSocketTransport = new DefaultEventSubWebSocketTransport(resolvedTimeProvider);
        this._conduitStateStore = conduitStateStore;
        this._shardLeaseStore = shardLeaseStore;
        this._options = options?.Value ?? new TwitchConduitCoordinatorOptions();
        this._timeProvider = resolvedTimeProvider;
        this._logger = logger ?? NullLogger<TwitchConduitCoordinator>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchConduitCoordinator"/> class with injectable API, WebSocket, and scope seams for offline testing.
    /// </summary>
    /// <param name="appSessionFactory">Factory acquiring App Access Token session leases for an optional workspace ID.</param>
    /// <param name="scopeTargetsProvider">Factory listing active Twitch client scopes to reconcile.</param>
    /// <param name="dispatcher">The EventSub notification dispatcher.</param>
    /// <param name="transportResolver">The EventSub transport resolver.</param>
    /// <param name="apiClient">The Helix EventSub and Conduit API seam.</param>
    /// <param name="webSocketTransport">The EventSub WebSocket transport seam.</param>
    /// <param name="conduitStateStore">The Conduit state store.</param>
    /// <param name="shardLeaseStore">The shard lease store.</param>
    /// <param name="options">Optional coordinator configuration options.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="independentConnectionCountProvider">Optional callback returning independent WebSocket pool connection count.</param>
    internal TwitchConduitCoordinator(
        Func<Guid?, CancellationToken, ValueTask<TwitchWorkspaceSessionLease?>> appSessionFactory,
        Func<CancellationToken, ValueTask<IReadOnlyList<TwitchConduitScopeTarget>>> scopeTargetsProvider,
        TwitchEventSubNotificationDispatcher dispatcher,
        TwitchEventSubTransportResolver transportResolver,
        IEventSubSubscriptionApiClient apiClient,
        IEventSubWebSocketTransport webSocketTransport,
        IPlatformConduitStateStore conduitStateStore,
        IPlatformShardLeaseStore shardLeaseStore,
        TwitchConduitCoordinatorOptions? options = null,
        TimeProvider? timeProvider = null,
        ILogger<TwitchConduitCoordinator>? logger = null,
        Func<double>? independentConnectionCountProvider = null)
    {
        ArgumentNullException.ThrowIfNull(appSessionFactory);
        ArgumentNullException.ThrowIfNull(scopeTargetsProvider);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(transportResolver);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(webSocketTransport);
        ArgumentNullException.ThrowIfNull(conduitStateStore);
        ArgumentNullException.ThrowIfNull(shardLeaseStore);

        this._appSessionFactory = appSessionFactory;
        this._scopeTargetsProvider = scopeTargetsProvider;
        this._dispatcher = dispatcher;
        this._transportResolver = transportResolver;
        this._apiClient = apiClient;
        this._webSocketTransport = webSocketTransport;
        this._conduitStateStore = conduitStateStore;
        this._shardLeaseStore = shardLeaseStore;
        this._options = options ?? new TwitchConduitCoordinatorOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<TwitchConduitCoordinator>.Instance;
        this._independentConnectionCountProvider = independentConnectionCountProvider;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _twitchPlatformId;

    /// <inheritdoc/>
    public bool SupportsDynamicShardScaling => true;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask ReconcileShardsAsync(
        PlatformShardReconcileContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        Volatile.Write(ref this._currentInstanceId, context.CurrentInstanceId);
        Volatile.Write(ref this._lastPublicWebhookBaseUrl, context.PublicWebhookBaseUrl);

        if (context.IsCurrentNodeDraining)
        {
            return;
        }

        await this._reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref this._isDraining) != 0 || Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            IReadOnlyList<TwitchConduitScopeTarget> targets = await this.DiscoverScopeTargetsAsync(cancellationToken).ConfigureAwait(false);
            int nonDrainingNodeCount = context.ActiveSourceNodes.Count(static n => !n.IsDraining);
            int desiredShards = Math.Max(1, nonDrainingNodeCount);

            foreach (TwitchConduitScopeTarget target in targets)
            {
                if (string.IsNullOrWhiteSpace(target.ClientId))
                {
                    continue;
                }

                await this.ReconcileScopeAsync(target, context, nonDrainingNodeCount, desiredShards, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._reconcileGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask PrepareForDrainAsync(CancellationToken cancellationToken = default)
    {
        _ = Interlocked.Exchange(ref this._isDraining, 1);

        List<ManagedConduitShard> drainingShards = [.. this._ownedShards.Values];
        if (drainingShards.Count == 0)
        {
            return;
        }

        foreach (ManagedConduitShard shard in drainingShards)
        {
            _ = await this._shardLeaseStore
                .MarkShardHandingOffAsync(_twitchPlatformId, shard.ClientId, shard.ShardIndex, pendingOwnerInstanceId: null, cancellationToken)
                .ConfigureAwait(false);
        }

        string currentInstanceId = this.ResolveCurrentInstanceId();
        TimeSpan drainTimeout = this._options.DrainTimeout > TimeSpan.Zero ? this._options.DrainTimeout : TimeSpan.FromSeconds(25);
        TimeSpan pollInterval = this._options.DrainPollInterval > TimeSpan.Zero ? this._options.DrainPollInterval : TimeSpan.FromMilliseconds(250);
        DateTimeOffset deadline = this._timeProvider.GetUtcNow() + drainTimeout;

        HashSet<OwnedShardKey> remaining = [.. drainingShards.Select(static s => new OwnedShardKey(s.ClientId, s.ShardIndex))];
        while (remaining.Count > 0 && !cancellationToken.IsCancellationRequested && this._timeProvider.GetUtcNow() < deadline)
        {
            List<OwnedShardKey> takenOver = [];
            foreach (string clientId in remaining.Select(static r => r.ClientId).Distinct(StringComparer.Ordinal).ToList())
            {
                IReadOnlyList<PlatformShardLease> leases = await this._shardLeaseStore
                    .GetShardLeasesAsync(_twitchPlatformId, clientId, cancellationToken)
                    .ConfigureAwait(false);

                foreach (OwnedShardKey key in remaining.Where(r => string.Equals(r.ClientId, clientId, StringComparison.Ordinal)))
                {
                    PlatformShardLease? lease = leases.FirstOrDefault(l => l.ShardIndex == key.ShardIndex);
                    ManagedConduitShard? managed = drainingShards.FirstOrDefault(s =>
                        string.Equals(s.ClientId, key.ClientId, StringComparison.Ordinal) && s.ShardIndex == key.ShardIndex);

                    if (lease is null
                        || !string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal)
                        || (managed is not null && lease.FencingToken > managed.FencingToken))
                    {
                        takenOver.Add(key);
                    }
                }
            }

            foreach (OwnedShardKey key in takenOver)
            {
                _ = remaining.Remove(key);
            }

            if (remaining.Count == 0)
            {
                break;
            }

            try
            {
                await Task.Delay(pollInterval, this._timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        foreach (ManagedConduitShard shard in drainingShards)
        {
            OwnedShardKey key = new(shard.ClientId, shard.ShardIndex);
            _ = this._ownedShards.TryRemove(key, out _);
            await shard.ShutdownAsync().ConfigureAwait(false);

            if (remaining.Contains(key))
            {
                await this._shardLeaseStore
                    .ReleaseShardLeaseAsync(_twitchPlatformId, shard.ClientId, shard.ShardIndex, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }

        LogDrainCompleted(this._logger, drainingShards.Count, remaining.Count);
    }

    /// <inheritdoc/>
    public ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        double conduitLoad = this._ownedShards.Count * Math.Max(0.0d, this._options.ConduitShardLoadWeight);
        double independentConnections = this._independentConnectionCountProvider is not null
            ? this._independentConnectionCountProvider()
            : this._serviceProvider?.GetService<EventSubConnectionPool>()?.GetAllShardSnapshots().Count ?? 0.0d;
        double independentLoad = Math.Max(0.0d, independentConnections) * Math.Max(0.0d, this._options.IndependentConnectionLoadWeight);

        return ValueTask.FromResult(conduitLoad + independentLoad);
    }

    /// <summary>
    /// Responds immediately to a <c>conduit.shard.disabled</c> notification by reconnecting and re-assigning the owned shard,
    /// or reclaiming and assigning an unowned/expired/handing-off shard slot.
    /// </summary>
    /// <param name="conduitId">The Conduit identifier reported by Twitch.</param>
    /// <param name="shardId">The disabled shard identifier string.</param>
    /// <param name="status">The disabled shard status reported by Twitch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the self-healing operation.</returns>
    public async ValueTask HandleShardDisabledAsync(
        Guid conduitId,
        string shardId,
        ConduitShard.ShardStatus? status,
        CancellationToken cancellationToken = default)
    {
        if (conduitId == Guid.Empty
            || !int.TryParse(shardId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int shardIndex)
            || shardIndex < 0
            || Volatile.Read(ref this._isDraining) != 0
            || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        string conduitIdString = conduitId.ToString("D", CultureInfo.InvariantCulture);
        PlatformConduitState? state = await this._conduitStateStore
            .GetByConduitIdAsync(_twitchPlatformId, conduitIdString, cancellationToken)
            .ConfigureAwait(false);
        if (state is null)
        {
            LogShardDisabledUnknownConduit(this._logger, conduitIdString, shardId);
            return;
        }

        LogShardDisabledReceived(this._logger, conduitIdString, shardIndex, status?.ToString() ?? "unknown");

        await this._reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            AcquiredAppSession appLease = await this.AcquireAppSessionAsync(workspaceId: null, cancellationToken).ConfigureAwait(false);
            await using (appLease.ConfigureAwait(false))
            {
                if (appLease.Lease is not { } resolvedLease)
                {
                    return;
                }

                OwnedShardKey key = new(state.ScopeKey, shardIndex);
                string? publicWebhookBaseUrl = Volatile.Read(ref this._lastPublicWebhookBaseUrl);

                if (this._ownedShards.TryGetValue(key, out ManagedConduitShard? existing))
                {
                    if (existing.TransportKind == PlatformShardTransportKind.Webhook)
                    {
                        _ = await this.AssignWebhookShardAsync(
                            resolvedLease.TwitchSession,
                            conduitId,
                            conduitIdString,
                            state,
                            shardIndex,
                            publicWebhookBaseUrl,
                            cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await existing.TriggerReconnectAsync(cancellationToken).ConfigureAwait(false);
                    }

                    return;
                }

                IReadOnlyList<PlatformShardLease> leases = await this._shardLeaseStore
                    .GetShardLeasesAsync(_twitchPlatformId, state.ScopeKey, cancellationToken)
                    .ConfigureAwait(false);
                PlatformShardLease? lease = leases.FirstOrDefault(l => l.ShardIndex == shardIndex);
                DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
                string currentInstanceId = this.ResolveCurrentInstanceId();

                if (lease is null || !IsLeaseAcquirable(lease, currentInstanceId, nowUtc))
                {
                    return;
                }

                _ = await this.AcquireAndActivateShardAsync(
                    resolvedLease.TwitchSession,
                    state,
                    conduitId,
                    conduitIdString,
                    lease,
                    state.PreferredTransportKind,
                    publicWebhookBaseUrl,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._reconcileGate.Release();
        }
    }

    /// <summary>
    /// Returns point-in-time diagnostic snapshots for persisted Twitch Conduits and their shard leases.
    /// </summary>
    /// <param name="clientId">Optional client identifier filter; when <see langword="null"/>, returns all Twitch Conduits.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="TwitchConduitDiagnosticsSnapshot"/> entries.</returns>
    public async ValueTask<IReadOnlyList<TwitchConduitDiagnosticsSnapshot>> GetDiagnosticsAsync(
        string? clientId = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PlatformConduitState> states = !string.IsNullOrWhiteSpace(clientId)
            ? (await this._conduitStateStore.GetAsync(_twitchPlatformId, clientId.Trim(), cancellationToken).ConfigureAwait(false)) is { } single
                ? [single]
                : []
            : await this._conduitStateStore.GetAllForPlatformAsync(_twitchPlatformId, cancellationToken).ConfigureAwait(false);

        List<TwitchConduitDiagnosticsSnapshot> snapshots = [];
        foreach (PlatformConduitState state in states)
        {
            IReadOnlyList<PlatformShardLease> leases = await this._shardLeaseStore
                .GetShardLeasesAsync(_twitchPlatformId, state.ScopeKey, cancellationToken)
                .ConfigureAwait(false);
            snapshots.Add(new TwitchConduitDiagnosticsSnapshot(
                state.ConduitId,
                state.ScopeKey,
                state.DesiredShardCount,
                state.ActiveShardCount,
                state.PreferredTransportKind,
                state.ScaleDownCandidateSinceUtc,
                leases));
        }

        return snapshots;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        List<ManagedConduitShard> shards = [.. this._ownedShards.Values];
        this._ownedShards.Clear();

        foreach (ManagedConduitShard shard in shards)
        {
            await shard.ShutdownAsync().ConfigureAwait(false);
        }

        this._reconcileGate.Dispose();
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Cancels a <see cref="CancellationTokenSource"/> timer state without throwing if already disposed.
    /// </summary>
    /// <param name="state">The cancellation source object.</param>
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
                // Timer fired concurrently with disposal after wait completed.
            }
        }
    }

    /// <summary>
    /// Determines whether <paramref name="lease"/> is eligible to be acquired by <paramref name="currentInstanceId"/> at <paramref name="nowUtc"/>.
    /// </summary>
    /// <param name="lease">The shard lease record.</param>
    /// <param name="currentInstanceId">The local source node instance identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns><see langword="true"/> if acquirable; otherwise, <see langword="false"/>.</returns>
    private static bool IsLeaseAcquirable(PlatformShardLease lease, string currentInstanceId, DateTimeOffset nowUtc) =>
        string.IsNullOrWhiteSpace(lease.OwnerInstanceId)
        || lease.LeaseExpiresAtUtc <= nowUtc
        || (lease.IsHandingOff
            && !string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal)
            && (string.IsNullOrWhiteSpace(lease.PendingOwnerInstanceId)
                || string.Equals(lease.PendingOwnerInstanceId, currentInstanceId, StringComparison.Ordinal)));

    /// <summary>
    /// Resolves the local source node instance identifier from the latest reconciliation context or optional <see cref="INodeTopology"/>.
    /// </summary>
    /// <returns>The instance identifier string.</returns>
    private string ResolveCurrentInstanceId()
    {
        string recorded = Volatile.Read(ref this._currentInstanceId);
        return !string.IsNullOrWhiteSpace(recorded)
            ? recorded
            : this._serviceProvider?.GetService<INodeTopology>()?.InstanceId ?? string.Empty;
    }

    /// <summary>
    /// Discovers candidate Twitch client scopes eligible for Conduit management.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The candidate scope targets.</returns>
    private async ValueTask<IReadOnlyList<TwitchConduitScopeTarget>> DiscoverScopeTargetsAsync(CancellationToken cancellationToken)
    {
        if (this._scopeTargetsProvider is not null)
        {
            return await this._scopeTargetsProvider(cancellationToken).ConfigureAwait(false);
        }

        IPlatformShardingSettingsProvider? settingsProvider = this._serviceProvider?.GetService<IPlatformShardingSettingsProvider>();
        PlatformShardingSettings? settings = settingsProvider is not null
            ? await settingsProvider.GetSettingsAsync(cancellationToken).ConfigureAwait(false)
            : null;
        IPartitionLeaseCoordinator? leaseCoordinator = this._serviceProvider?.GetService<IPartitionLeaseCoordinator>();
        INodeTopology? topology = this._serviceProvider?.GetService<INodeTopology>();

        ShardAssignmentMode shardingMode = leaseCoordinator?.AssignmentMode ?? ShardAssignmentMode.Static;
        int totalShards = topology?.TotalShards ?? 1;
        string? rootOverride = settings?.TwitchEventSubTransportMode;

        IWorkspacePlatformRegistry? registry = this._serviceProvider?.GetService<IWorkspacePlatformRegistry>();
        IReadOnlyList<WorkspacePlatformAttachment> attachments = registry is not null
            ? await registry.GetAttachmentsForPlatformAsync(_twitchPlatformId, cancellationToken).ConfigureAwait(false)
            : [];

        Dictionary<string, (Guid? WorkspaceId, bool IsInstanceApp, int Count)> counts = new(StringComparer.Ordinal);
        AcquiredAppSession rootSession = await this.AcquireAppSessionAsync(workspaceId: null, cancellationToken).ConfigureAwait(false);
        await using (rootSession.ConfigureAwait(false))
        {
            if (rootSession.Lease is { } rootLease)
            {
                string? rootClientId = rootLease.ClientId ?? rootLease.TwitchSession.CustomClientId;
                if (!string.IsNullOrWhiteSpace(rootClientId))
                {
                    counts[rootClientId] = (null, true, attachments.Count);
                }
            }
        }

        IReadOnlyList<PlatformConduitState> persistedStates = await this._conduitStateStore
            .GetAllForPlatformAsync(_twitchPlatformId, cancellationToken)
            .ConfigureAwait(false);
        foreach (PlatformConduitState state in persistedStates)
        {
            _ = counts.TryAdd(state.ScopeKey, (null, true, attachments.Count));
        }

        return
        [
            .. counts.Select(pair => new TwitchConduitScopeTarget(
                pair.Key,
                pair.Value.WorkspaceId,
                pair.Value.IsInstanceApp,
                pair.Value.Count,
                shardingMode,
                totalShards,
                rootOverride)),
        ];
    }

    /// <summary>
    /// Acquires an App Access Token session lease and optional DI service scope that are disposed together.
    /// </summary>
    /// <param name="workspaceId">Optional workspace identifier, or <see langword="null"/> for instance root credentials.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AcquiredAppSession"/> holding the lease and owning scope, if created.</returns>
    private async ValueTask<AcquiredAppSession> AcquireAppSessionAsync(
        Guid? workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._appSessionFactory is not null)
        {
            TwitchWorkspaceSessionLease? directLease = await this._appSessionFactory(workspaceId, cancellationToken).ConfigureAwait(false);
            return new AcquiredAppSession(scope: null, directLease);
        }

        if (this._scopeFactory is null)
        {
            return default;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        try
        {
            ITwitchWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<ITwitchWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            TwitchWorkspaceSessionLease? lease = await provider
                .GetAppSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            if (lease is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            return new AcquiredAppSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Reconciles leader Conduit lifecycle and local worker shard leases for a single Twitch client-ID scope.
    /// </summary>
    /// <param name="target">The scope target metadata.</param>
    /// <param name="context">The cluster reconciliation context.</param>
    /// <param name="nonDrainingNodeCount">The count of active non-draining source nodes.</param>
    /// <param name="desiredShards">The desired Conduit shard count.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the reconciliation operation.</returns>
    private async Task ReconcileScopeAsync(
        TwitchConduitScopeTarget target,
        PlatformShardReconcileContext context,
        int nonDrainingNodeCount,
        int desiredShards,
        CancellationToken cancellationToken)
    {
        AcquiredAppSession acquired = await this.AcquireAppSessionAsync(target.WorkspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            TwitchWorkspaceSessionLease? appLease = acquired.Lease;
            bool hasAppAccessToken = appLease is not null && !string.IsNullOrWhiteSpace(appLease.TwitchSession.Token?.OAuth);

            PlatformConduitState? state = await this._conduitStateStore
                .GetAsync(_twitchPlatformId, target.ClientId, cancellationToken)
                .ConfigureAwait(false);

            TwitchEventSubTransportResolution resolution = this._transportResolver.Resolve(
                new TwitchEventSubTransportContext(
                    ClientId: target.ClientId,
                    WorkspaceId: target.WorkspaceId ?? Guid.Empty,
                    IsInstanceApp: target.IsInstanceApp,
                    WorkspacesForClientId: target.WorkspacesForClientId,
                    ActiveSourceNodes: nonDrainingNodeCount,
                    ShardingMode: target.ShardingMode,
                    TotalShards: target.TotalShards,
                    RootOverride: target.RootOverride,
                    WorkspaceOverride: null,
                    HasAppAccessToken: hasAppAccessToken,
                    PublicWebhookBaseUrl: context.PublicWebhookBaseUrl,
                    HasExistingConduit: !string.IsNullOrWhiteSpace(state?.ConduitId),
                    WorkspaceThreshold: context.WorkspaceThreshold));

            if (!resolution.UsesConduit || appLease is null)
            {
                await this.ReleaseOwnedShardsForScopeAsync(target.ClientId, cancellationToken).ConfigureAwait(false);
                return;
            }

            PlatformShardTransportKind preferredTransport = resolution.UsesWebhook
                ? PlatformShardTransportKind.Webhook
                : PlatformShardTransportKind.WebSocket;

            if (context.IsSourceLeader)
            {
                state = await this.ReconcileLeaderAsync(
                    appLease.TwitchSession,
                    target.ClientId,
                    state,
                    desiredShards,
                    preferredTransport,
                    context.PublicWebhookBaseUrl,
                    cancellationToken).ConfigureAwait(false);
            }

            if (state is null || !Guid.TryParse(state.ConduitId, out Guid conduitGuid) || conduitGuid == Guid.Empty)
            {
                return;
            }

            await this.ReconcileWorkerShardsAsync(
                appLease.TwitchSession,
                state,
                conduitGuid,
                state.ConduitId,
                context.CurrentInstanceId,
                nonDrainingNodeCount,
                preferredTransport,
                context.PublicWebhookBaseUrl,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Performs leader-only Conduit creation/reuse, <c>conduit.shard.disabled</c> control subscription verification,
    /// dynamic scale-up, and safe cooldown-gated scale-down compaction.
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="existingState">The previously persisted Conduit state, if any.</param>
    /// <param name="desiredShards">The desired Conduit shard count.</param>
    /// <param name="preferredTransport">The preferred shard transport kind.</param>
    /// <param name="publicWebhookBaseUrl">Optional public HTTPS webhook base URL.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="PlatformConduitState"/>, or <see langword="null"/> if creation/reuse failed.</returns>
    private async Task<PlatformConduitState?> ReconcileLeaderAsync(
        TwitchSession appSession,
        string clientId,
        PlatformConduitState? existingState,
        int desiredShards,
        PlatformShardTransportKind preferredTransport,
        string? publicWebhookBaseUrl,
        CancellationToken cancellationToken)
    {
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        PlatformConduitState? state = existingState;

        if (state is null || string.IsNullOrWhiteSpace(state.ConduitId))
        {
            state = await this.ReuseOrCreateConduitAsync(
                appSession,
                clientId,
                existingState,
                desiredShards,
                preferredTransport,
                nowUtc,
                cancellationToken).ConfigureAwait(false);
            if (state is null)
            {
                return null;
            }
        }

        if (!Guid.TryParse(state.ConduitId, out Guid conduitGuid) || conduitGuid == Guid.Empty)
        {
            return state;
        }

        string conduitIdString = state.ConduitId;
        if (string.IsNullOrWhiteSpace(state.WebhookSecret))
        {
            state = state with
            {
                WebhookSecret = GenerateWebhookSecret(),
                UpdatedAtUtc = nowUtc,
            };
            await this._conduitStateStore.UpsertAsync(state, cancellationToken).ConfigureAwait(false);
        }

        await this._shardLeaseStore
            .EnsureShardSlotsAsync(_twitchPlatformId, clientId, conduitIdString, Math.Max(1, state.ActiveShardCount), cancellationToken)
            .ConfigureAwait(false);

        await this.EnsureControlSubscriptionAsync(
            appSession,
            clientId,
            conduitGuid,
            conduitIdString,
            state.WebhookSecret,
            publicWebhookBaseUrl,
            cancellationToken).ConfigureAwait(false);

        if (desiredShards > state.ActiveShardCount)
        {
            ResponseData<Conduit>? updateResponse = await this._apiClient
                .UpdateConduitAsync(
                    appSession,
                    new ConduitUpdateParameters { Id = conduitGuid, ShardCount = desiredShards },
                    cancellationToken)
                .ConfigureAwait(false);

            if (updateResponse is not null && updateResponse.IsSuccessStatusCode)
            {
                await this._shardLeaseStore
                    .EnsureShardSlotsAsync(_twitchPlatformId, clientId, conduitIdString, desiredShards, cancellationToken)
                    .ConfigureAwait(false);

                state = state with
                {
                    DesiredShardCount = desiredShards,
                    ActiveShardCount = desiredShards,
                    PreferredTransportKind = preferredTransport,
                    ScaleDownCandidateSinceUtc = null,
                    UpdatedAtUtc = nowUtc,
                };
                await this._conduitStateStore.UpsertAsync(state, cancellationToken).ConfigureAwait(false);
                LogConduitScaled(this._logger, conduitIdString, "up", desiredShards);
            }

            return state;
        }

        if (desiredShards < state.ActiveShardCount)
        {
            if (!state.ScaleDownCandidateSinceUtc.HasValue)
            {
                state = state with
                {
                    DesiredShardCount = desiredShards,
                    PreferredTransportKind = preferredTransport,
                    ScaleDownCandidateSinceUtc = nowUtc,
                    UpdatedAtUtc = nowUtc,
                };
                await this._conduitStateStore.UpsertAsync(state, cancellationToken).ConfigureAwait(false);
                return state;
            }

            if (nowUtc - state.ScaleDownCandidateSinceUtc.Value >= this._options.ScaleDownCooldown)
            {
                IReadOnlyList<PlatformShardLease> leases = await this._shardLeaseStore
                    .GetShardLeasesAsync(_twitchPlatformId, clientId, cancellationToken)
                    .ConfigureAwait(false);

                List<PlatformShardLease> slotsAbove = [.. leases.Where(l => l.ShardIndex >= desiredShards)];
                List<PlatformShardLease> ownedAbove = [.. slotsAbove.Where(l => !string.IsNullOrWhiteSpace(l.OwnerInstanceId))];
                List<PlatformShardLease> freeBelow = [.. leases.Where(l => l.ShardIndex < desiredShards && (string.IsNullOrWhiteSpace(l.OwnerInstanceId) || l.LeaseExpiresAtUtc <= nowUtc))];

                if (ownedAbove.Count > 0 && freeBelow.Count > 0)
                {
                    foreach (PlatformShardLease slot in ownedAbove)
                    {
                        _ = await this._shardLeaseStore
                            .MarkShardHandingOffAsync(_twitchPlatformId, clientId, slot.ShardIndex, pendingOwnerInstanceId: null, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                bool allAboveReleased = slotsAbove.All(static s => string.IsNullOrWhiteSpace(s.OwnerInstanceId));
                if (allAboveReleased)
                {
                    ResponseData<Conduit>? shrinkResponse = await this._apiClient
                        .UpdateConduitAsync(
                            appSession,
                            new ConduitUpdateParameters { Id = conduitGuid, ShardCount = desiredShards },
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (shrinkResponse is not null && shrinkResponse.IsSuccessStatusCode)
                    {
                        _ = await this._shardLeaseStore
                            .PruneReleasedShardSlotsAboveAsync(_twitchPlatformId, clientId, desiredShards, cancellationToken)
                            .ConfigureAwait(false);

                        state = state with
                        {
                            DesiredShardCount = desiredShards,
                            ActiveShardCount = desiredShards,
                            PreferredTransportKind = preferredTransport,
                            ScaleDownCandidateSinceUtc = null,
                            UpdatedAtUtc = nowUtc,
                        };
                        await this._conduitStateStore.UpsertAsync(state, cancellationToken).ConfigureAwait(false);
                        LogConduitScaled(this._logger, conduitIdString, "down", desiredShards);
                    }
                }
                else if (state.DesiredShardCount != desiredShards || state.PreferredTransportKind != preferredTransport)
                {
                    state = state with
                    {
                        DesiredShardCount = desiredShards,
                        PreferredTransportKind = preferredTransport,
                        UpdatedAtUtc = nowUtc,
                    };
                    await this._conduitStateStore.UpsertAsync(state, cancellationToken).ConfigureAwait(false);
                }
            }

            return state;
        }

        if (state.ScaleDownCandidateSinceUtc.HasValue
            || state.DesiredShardCount != desiredShards
            || state.PreferredTransportKind != preferredTransport)
        {
            state = state with
            {
                DesiredShardCount = desiredShards,
                PreferredTransportKind = preferredTransport,
                ScaleDownCandidateSinceUtc = null,
                UpdatedAtUtc = nowUtc,
            };
            await this._conduitStateStore.UpsertAsync(state, cancellationToken).ConfigureAwait(false);
        }

        return state;
    }

    /// <summary>
    /// Reuses an existing Twitch Conduit returned by Helix or creates a new one and persists its state and webhook secret.
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="existingState">Previously persisted state, if any.</param>
    /// <param name="desiredShards">Initial shard count when creating a new Conduit.</param>
    /// <param name="preferredTransport">The preferred shard transport kind.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="PlatformConduitState"/>, or <see langword="null"/> if Helix failed.</returns>
    private async Task<PlatformConduitState?> ReuseOrCreateConduitAsync(
        TwitchSession appSession,
        string clientId,
        PlatformConduitState? existingState,
        int desiredShards,
        PlatformShardTransportKind preferredTransport,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ResponseData<Conduit>? listResponse = await this._apiClient
            .GetConduitsAsync(appSession, cancellationToken)
            .ConfigureAwait(false);

        Conduit? selected = null;
        if (listResponse is { IsSuccessStatusCode: true, Data.Count: > 0 })
        {
            if (existingState is not null && Guid.TryParse(existingState.ConduitId, out Guid preferredGuid))
            {
                selected = listResponse.Data.FirstOrDefault(c => c.Id == preferredGuid);
            }

            selected ??= listResponse.Data.FirstOrDefault(static c => c.Id.HasValue && c.Id.Value != Guid.Empty);
        }

        if (selected is null)
        {
            ResponseData<Conduit>? createResponse = await this._apiClient
                .CreateConduitAsync(
                    appSession,
                    new ConduitCreationParameters { ShardCount = desiredShards },
                    cancellationToken)
                .ConfigureAwait(false);

            if (createResponse is null || !createResponse.IsSuccessStatusCode || createResponse.Data is not { Count: > 0 })
            {
                LogConduitCreationFailed(this._logger, clientId, createResponse is not null ? createResponse.Status.ToString() : "null");
                return null;
            }

            selected = createResponse.Data[0];
        }

        if (selected.Id is not Guid conduitGuid || conduitGuid == Guid.Empty)
        {
            return null;
        }

        string conduitIdString = conduitGuid.ToString("D", CultureInfo.InvariantCulture);
        int activeShards = Math.Max(1, selected.ShardCount ?? desiredShards);
        string webhookSecret = !string.IsNullOrWhiteSpace(existingState?.WebhookSecret)
            ? existingState.WebhookSecret
            : GenerateWebhookSecret();

        PlatformConduitState persisted = new(
            PlatformId: _twitchPlatformId,
            ScopeKey: clientId,
            ConduitId: conduitIdString,
            DesiredShardCount: desiredShards,
            ActiveShardCount: activeShards,
            PreferredTransportKind: preferredTransport,
            WebhookSecret: webhookSecret,
            ScaleDownCandidateSinceUtc: null,
            CreatedAtUtc: existingState?.CreatedAtUtc ?? nowUtc,
            UpdatedAtUtc: nowUtc);

        await this._conduitStateStore.UpsertAsync(persisted, cancellationToken).ConfigureAwait(false);
        await this._shardLeaseStore
            .EnsureShardSlotsAsync(_twitchPlatformId, clientId, conduitIdString, activeShards, cancellationToken)
            .ConfigureAwait(false);

        return persisted;
    }

    /// <summary>
    /// Ensures the <c>conduit.shard.disabled</c> v1 control subscription is registered for the Conduit when public HTTPS webhooks are available.
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="conduitGuid">The Conduit GUID.</param>
    /// <param name="conduitIdString">The formatted Conduit identifier string.</param>
    /// <param name="webhookSecret">The Conduit webhook signing secret.</param>
    /// <param name="publicWebhookBaseUrl">Optional public HTTPS webhook base URL.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the verification operation.</returns>
    private async Task EnsureControlSubscriptionAsync(
        TwitchSession appSession,
        string clientId,
        Guid conduitGuid,
        string conduitIdString,
        string webhookSecret,
        string? publicWebhookBaseUrl,
        CancellationToken cancellationToken)
    {
        if (this._verifiedControlSubscriptions.ContainsKey(conduitIdString))
        {
            return;
        }

        string? callbackUrl = TwitchEventSubTransportResolver.BuildConduitWebhookCallbackUrl(
            publicWebhookBaseUrl,
            conduitIdString,
            _controlWebhookShardSegment);
        if (string.IsNullOrWhiteSpace(callbackUrl))
        {
            return;
        }

        ResponseData<EventSubSubscription>? subs = await this._apiClient
            .GetSubscriptionsAsync(appSession, type: TwitchConduitShardDisabled.Type, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        bool alreadyExists = subs?.Data?.Any(s =>
            string.Equals(s.Type, TwitchConduitShardDisabled.Type, StringComparison.OrdinalIgnoreCase)
            && s.Condition is ConduitCondition condition
            && condition.ConduitId == conduitGuid
            && s.Status is EventSubSubscription.SubscriptionStatus.Enabled
                or EventSubSubscription.SubscriptionStatus.WebhookCallbackVerificationPending) == true;

        if (alreadyExists)
        {
            _ = this._verifiedControlSubscriptions.TryAdd(conduitIdString, 0);
            return;
        }

        ResponseData<EventSubSubscription>? created = await this._apiClient
            .CreateSubscriptionAsync(
                appSession,
                new EventSubSubscriptionCreationParameters
                {
                    Type = TwitchConduitShardDisabled.Type,
                    Version = TwitchConduitShardDisabled.Version,
                    Condition = new ConduitCondition
                    {
                        ClientId = clientId,
                        ConduitId = conduitGuid,
                    },
                    Transport = new EventSubTransport
                    {
                        Method = EventSubTransport.TransportMethod.Webhook,
                        Callback = callbackUrl,
                        Secret = webhookSecret,
                    },
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (created is not null && created.IsSuccessStatusCode)
        {
            _ = this._verifiedControlSubscriptions.TryAdd(conduitIdString, 0);
        }
    }

    /// <summary>
    /// Renews existing leases owned by this node, compacts owned slots above <see cref="PlatformConduitState.DesiredShardCount"/> during scale-down,
    /// and acquires unowned, expired, or handing-off shard slots up to fair share.
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="state">The persisted Conduit state.</param>
    /// <param name="conduitGuid">The Conduit GUID.</param>
    /// <param name="conduitIdString">The formatted Conduit ID string.</param>
    /// <param name="currentInstanceId">The local source node instance ID.</param>
    /// <param name="nonDrainingNodeCount">The count of active non-draining source nodes.</param>
    /// <param name="preferredTransport">The preferred shard transport kind.</param>
    /// <param name="publicWebhookBaseUrl">Optional public HTTPS webhook base URL.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the worker reconciliation pass.</returns>
    private async Task ReconcileWorkerShardsAsync(
        TwitchSession appSession,
        PlatformConduitState state,
        Guid conduitGuid,
        string conduitIdString,
        string currentInstanceId,
        int nonDrainingNodeCount,
        PlatformShardTransportKind preferredTransport,
        string? publicWebhookBaseUrl,
        CancellationToken cancellationToken)
    {
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        IReadOnlyList<PlatformShardLease> leases = await this._shardLeaseStore
            .GetShardLeasesAsync(_twitchPlatformId, state.ScopeKey, cancellationToken)
            .ConfigureAwait(false);

        List<ManagedConduitShard> currentlyOwned = [.. this._ownedShards.Values.Where(s => string.Equals(s.ClientId, state.ScopeKey, StringComparison.Ordinal))];
        int ownedCount = 0;

        foreach (ManagedConduitShard managed in currentlyOwned)
        {
            bool renewed = await this._shardLeaseStore
                .TryRenewShardLeaseAsync(_twitchPlatformId, state.ScopeKey, managed.ShardIndex, managed.FencingToken, managed.Status, cancellationToken)
                .ConfigureAwait(false);

            if (!renewed)
            {
                _ = this._ownedShards.TryRemove(new OwnedShardKey(managed.ClientId, managed.ShardIndex), out _);
                await managed.ShutdownAsync().ConfigureAwait(false);
                continue;
            }

            ownedCount++;
        }

        bool cooldownElapsed = state.ScaleDownCandidateSinceUtc.HasValue
            && nowUtc - state.ScaleDownCandidateSinceUtc.Value >= this._options.ScaleDownCooldown;
        if (cooldownElapsed && state.DesiredShardCount < state.ActiveShardCount)
        {
            List<PlatformShardLease> freeBelow = [.. leases
                .Where(l => l.ShardIndex < state.DesiredShardCount && IsLeaseAcquirable(l, currentInstanceId, nowUtc))
                .OrderBy(static l => l.ShardIndex)];

            List<ManagedConduitShard> ownedAbove = [.. this._ownedShards.Values
                .Where(s => string.Equals(s.ClientId, state.ScopeKey, StringComparison.Ordinal) && s.ShardIndex >= state.DesiredShardCount)
                .OrderByDescending(static s => s.ShardIndex)];

            foreach (ManagedConduitShard extraShard in ownedAbove)
            {
                if (freeBelow.Count > 0)
                {
                    PlatformShardLease targetBelow = freeBelow[0];
                    freeBelow.RemoveAt(0);
                    bool migrated = await this.AcquireAndActivateShardAsync(
                        appSession,
                        state,
                        conduitGuid,
                        conduitIdString,
                        targetBelow,
                        preferredTransport,
                        publicWebhookBaseUrl,
                        cancellationToken).ConfigureAwait(false);
                    if (migrated)
                    {
                        _ = this._ownedShards.TryRemove(new OwnedShardKey(extraShard.ClientId, extraShard.ShardIndex), out _);
                        await extraShard.ShutdownAsync().ConfigureAwait(false);
                        await this._shardLeaseStore
                            .ReleaseShardLeaseAsync(_twitchPlatformId, extraShard.ClientId, extraShard.ShardIndex, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            leases = await this._shardLeaseStore
                .GetShardLeasesAsync(_twitchPlatformId, state.ScopeKey, cancellationToken)
                .ConfigureAwait(false);
        }

        int maxShardsForNode = (int)Math.Ceiling((double)Math.Max(1, state.ActiveShardCount) / Math.Max(1, nonDrainingNodeCount));
        ownedCount = this._ownedShards.Values.Count(s => string.Equals(s.ClientId, state.ScopeKey, StringComparison.Ordinal));
        bool waitingForAboveSlotCompaction = state.DesiredShardCount < state.ActiveShardCount
            && leases.Any(l => l.ShardIndex >= state.DesiredShardCount && !string.IsNullOrWhiteSpace(l.OwnerInstanceId));

        if (waitingForAboveSlotCompaction && ownedCount > 0)
        {
            return;
        }

        IEnumerable<PlatformShardLease> candidates = leases
            .Where(l => l.ShardIndex < state.ActiveShardCount
                && (!cooldownElapsed || l.ShardIndex < state.DesiredShardCount)
                && !this._ownedShards.ContainsKey(new OwnedShardKey(state.ScopeKey, l.ShardIndex))
                && IsLeaseAcquirable(l, currentInstanceId, nowUtc))
            .OrderBy(static l => l.ShardIndex);

        foreach (PlatformShardLease candidate in candidates)
        {
            if (ownedCount >= maxShardsForNode)
            {
                break;
            }

            if (await this.AcquireAndActivateShardAsync(
                appSession,
                state,
                conduitGuid,
                conduitIdString,
                candidate,
                preferredTransport,
                publicWebhookBaseUrl,
                cancellationToken).ConfigureAwait(false))
            {
                ownedCount++;
            }
        }
    }

    /// <summary>
    /// Atomically acquires the database lease for <paramref name="lease"/> FIRST, then connects and assigns the WebSocket or Webhook shard transport.
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="state">The persisted Conduit state.</param>
    /// <param name="conduitGuid">The Conduit GUID.</param>
    /// <param name="conduitIdString">The formatted Conduit ID string.</param>
    /// <param name="lease">The candidate shard lease row.</param>
    /// <param name="transportKind">The transport mechanism to assign.</param>
    /// <param name="publicWebhookBaseUrl">Optional public HTTPS webhook base URL.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if lease acquisition and transport activation succeeded; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shard activation failure must release the lease cleanly without aborting reconciliation of other shards.")]
    private async Task<bool> AcquireAndActivateShardAsync(
        TwitchSession appSession,
        PlatformConduitState state,
        Guid conduitGuid,
        string conduitIdString,
        PlatformShardLease lease,
        PlatformShardTransportKind transportKind,
        string? publicWebhookBaseUrl,
        CancellationToken cancellationToken)
    {
        // Always acquire the DB lease FIRST before opening a WebSocket or updating Twitch shard transport.
        long? fencingToken = await this._shardLeaseStore
            .TryAcquireShardLeaseAsync(_twitchPlatformId, state.ScopeKey, lease.ShardIndex, lease.FencingToken, transportKind, cancellationToken)
            .ConfigureAwait(false);
        if (!fencingToken.HasValue)
        {
            return false;
        }

        try
        {
            ConduitShardHost shardHost = this.CreateShardHost();
            if (transportKind == PlatformShardTransportKind.Webhook)
            {
                string assignedStatus = await this.AssignWebhookShardAsync(
                    appSession,
                    conduitGuid,
                    conduitIdString,
                    state,
                    lease.ShardIndex,
                    publicWebhookBaseUrl,
                    cancellationToken).ConfigureAwait(false);

                ManagedConduitShard webhookShard = new(
                    shardHost,
                    state.ScopeKey,
                    conduitGuid,
                    conduitIdString,
                    lease.ShardIndex,
                    fencingToken.Value,
                    PlatformShardTransportKind.Webhook,
                    assignedStatus);
                this._ownedShards[new OwnedShardKey(state.ScopeKey, lease.ShardIndex)] = webhookShard;
                _ = await this._shardLeaseStore
                    .TryRenewShardLeaseAsync(_twitchPlatformId, state.ScopeKey, lease.ShardIndex, fencingToken.Value, assignedStatus, cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }

            ManagedConduitShard wsShard = new(
                shardHost,
                state.ScopeKey,
                conduitGuid,
                conduitIdString,
                lease.ShardIndex,
                fencingToken.Value,
                PlatformShardTransportKind.WebSocket,
                "connecting");

            try
            {
                await wsShard.StartWebSocketAsync(appSession, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await wsShard.ShutdownAsync().ConfigureAwait(false);
                throw;
            }

            this._ownedShards[new OwnedShardKey(state.ScopeKey, lease.ShardIndex)] = wsShard;
            _ = await this._shardLeaseStore
                .TryRenewShardLeaseAsync(_twitchPlatformId, state.ScopeKey, lease.ShardIndex, fencingToken.Value, wsShard.Status, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            LogShardActivationFailed(this._logger, conduitIdString, lease.ShardIndex, transportKind, ex);
            await this._shardLeaseStore
                .ReleaseShardLeaseAsync(_twitchPlatformId, state.ScopeKey, lease.ShardIndex, CancellationToken.None)
                .ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>
    /// Assigns a Conduit shard to inbound HTTPS webhook delivery using the scope's persisted webhook signing secret.
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="conduitGuid">The Conduit GUID.</param>
    /// <param name="conduitIdString">The formatted Conduit ID string.</param>
    /// <param name="state">The persisted Conduit state containing the webhook secret.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="publicWebhookBaseUrl">The public HTTPS webhook base URL.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The reported Twitch shard status string.</returns>
    private async Task<string> AssignWebhookShardAsync(
        TwitchSession appSession,
        Guid conduitGuid,
        string conduitIdString,
        PlatformConduitState state,
        int shardIndex,
        string? publicWebhookBaseUrl,
        CancellationToken cancellationToken)
    {
        string shardIdString = shardIndex.ToString(CultureInfo.InvariantCulture);
        string callbackUrl = TwitchEventSubTransportResolver.BuildConduitWebhookCallbackUrl(
            publicWebhookBaseUrl,
            conduitIdString,
            shardIdString)
            ?? throw new InvalidOperationException("Conduit Webhook transport requires a valid public HTTPS base URL on port 443.");

        string secret = !string.IsNullOrWhiteSpace(state.WebhookSecret)
            ? state.WebhookSecret
            : throw new InvalidOperationException("Conduit Webhook transport requires a persisted webhook signing secret.");

        using CancellationTokenSource assignTimeoutCts = this.CreateTimeoutCts(this._options.ShardAssignTimeout, cancellationToken, out ITimer timer);
        using (timer)
        {
            ConduitShardUpdateResponse? response = await this._apiClient
                .UpdateConduitShardsAsync(
                    appSession,
                    new ConduitShardUpdateParameters
                    {
                        ConduitId = conduitGuid,
                        Shards =
                        [
                            new ConduitShardUpdateShardParameters
                            {
                                Id = shardIdString,
                                Transport = new ConduitShardTransport
                                {
                                    Method = ConduitShardTransport.TransportMethod.Webhook,
                                    Callback = callbackUrl,
                                    Secret = secret,
                                },
                            },
                        ],
                    },
                    assignTimeoutCts.Token)
                .ConfigureAwait(false);

            EnsureShardUpdateSucceeded(response, conduitIdString, shardIdString);
            return response?.Data is { Count: > 0 } data && data[0].Status is { } webhookStatus
                ? webhookStatus.ToString()
                : "webhook_callback_verification_pending";
        }
    }

    /// <summary>
    /// Assigns a Conduit shard to an active EventSub WebSocket <paramref name="sessionId"/> within <see cref="TwitchConduitCoordinatorOptions.ShardAssignTimeout"/> (default 10s).
    /// </summary>
    /// <param name="appSession">The authorized App Access Token session.</param>
    /// <param name="conduitGuid">The Conduit GUID.</param>
    /// <param name="conduitIdString">The formatted Conduit ID string.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="sessionId">The freshly welcomed Twitch WebSocket session ID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The reported Twitch shard status string.</returns>
    private async Task<string> AssignWebSocketShardAsync(
        TwitchSession appSession,
        Guid conduitGuid,
        string conduitIdString,
        int shardIndex,
        string sessionId,
        CancellationToken cancellationToken)
    {
        string shardIdString = shardIndex.ToString(CultureInfo.InvariantCulture);
        TimeSpan timeout = this._options.ShardAssignTimeout > TimeSpan.Zero ? this._options.ShardAssignTimeout : TimeSpan.FromSeconds(10);

        using CancellationTokenSource assignTimeoutCts = this.CreateTimeoutCts(timeout, cancellationToken, out ITimer timer);
        using (timer)
        {
            ConduitShardUpdateResponse? response = await this._apiClient
                .UpdateConduitShardsAsync(
                    appSession,
                    new ConduitShardUpdateParameters
                    {
                        ConduitId = conduitGuid,
                        Shards =
                        [
                            new ConduitShardUpdateShardParameters
                            {
                                Id = shardIdString,
                                Transport = new ConduitShardTransport
                                {
                                    Method = ConduitShardTransport.TransportMethod.Websocket,
                                    SessionId = sessionId,
                                },
                            },
                        ],
                    },
                    assignTimeoutCts.Token)
                .ConfigureAwait(false);

            EnsureShardUpdateSucceeded(response, conduitIdString, shardIdString);
            return response?.Data is { Count: > 0 } data && data[0].Status is { } wsStatus
                ? wsStatus.ToString()
                : "enabled";
        }
    }

    /// <summary>
    /// Validates a Helix <c>PATCH /eventsub/conduits/shards</c> response and throws on HTTP failure or per-shard error entries.
    /// </summary>
    /// <param name="response">The Helix shard update response.</param>
    /// <param name="conduitId">The Conduit identifier.</param>
    /// <param name="shardId">The shard identifier.</param>
    private static void EnsureShardUpdateSucceeded(
        ConduitShardUpdateResponse? response,
        string conduitId,
        string shardId)
    {
        if (response is null || !response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to assign Conduit '{conduitId}' shard '{shardId}' (status: {response?.Status}).");
        }

        if (response.Errors is { Count: > 0 } errors)
        {
            ConduitShardUpdateError? shardError = errors.FirstOrDefault(e => string.Equals(e.Id, shardId, StringComparison.Ordinal));
            if (shardError is not null)
            {
                throw new InvalidOperationException(
                    $"Twitch rejected Conduit '{conduitId}' shard '{shardId}': {shardError.Code} - {shardError.Message}");
            }
        }
    }

    /// <summary>
    /// Releases all locally owned Conduit shards belonging to <paramref name="clientId"/> when Conduit mode is no longer active.
    /// </summary>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the release operation.</returns>
    private async Task ReleaseOwnedShardsForScopeAsync(string clientId, CancellationToken cancellationToken)
    {
        List<ManagedConduitShard> toRelease = [.. this._ownedShards.Values.Where(s => string.Equals(s.ClientId, clientId, StringComparison.Ordinal))];
        foreach (ManagedConduitShard shard in toRelease)
        {
            _ = this._ownedShards.TryRemove(new OwnedShardKey(shard.ClientId, shard.ShardIndex), out _);
            await shard.ShutdownAsync().ConfigureAwait(false);
            await this._shardLeaseStore
                .ReleaseShardLeaseAsync(_twitchPlatformId, shard.ClientId, shard.ShardIndex, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates a non-disposable host dependency adapter for a <see cref="ManagedConduitShard"/>.
    /// </summary>
    /// <returns>A <see cref="ConduitShardHost"/> providing coordinator services and callbacks.</returns>
    private ConduitShardHost CreateShardHost() =>
        new(
            this._options,
            this._webSocketTransport,
            this._dispatcher,
            this._shardLeaseStore,
            this._timeProvider,
            this._ownedShards,
            () => Volatile.Read(ref this._isDraining) != 0,
            this.AcquireAppSessionAsync,
            this.AssignWebSocketShardAsync);

    /// <summary>
    /// Creates a linked timeout <see cref="CancellationTokenSource"/> backed by <see cref="_timeProvider"/>.
    /// </summary>
    /// <param name="timeout">The timeout duration.</param>
    /// <param name="outerToken">The outer cancellation token.</param>
    /// <param name="timer">Receives the disposable timer that must be disposed by the caller.</param>
    /// <returns>The created linked <see cref="CancellationTokenSource"/>.</returns>
    private CancellationTokenSource CreateTimeoutCts(
        TimeSpan timeout,
        CancellationToken outerToken,
        out ITimer timer) =>
        CreateTimeoutCts(this._timeProvider, timeout, outerToken, out timer);

    /// <summary>
    /// Creates a linked timeout <see cref="CancellationTokenSource"/> backed by <paramref name="timeProvider"/>.
    /// </summary>
    /// <param name="timeProvider">The time provider creating the timeout timer.</param>
    /// <param name="timeout">The timeout duration.</param>
    /// <param name="outerToken">The outer cancellation token.</param>
    /// <param name="timer">Receives the disposable timer that must be disposed by the caller.</param>
    /// <returns>The created linked <see cref="CancellationTokenSource"/>.</returns>
    private static CancellationTokenSource CreateTimeoutCts(
        TimeProvider timeProvider,
        TimeSpan timeout,
        CancellationToken outerToken,
        out ITimer timer)
    {
        CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerToken);
        timer = timeProvider.CreateTimer(CancelTokenSafe, timeoutCts, timeout, Timeout.InfiniteTimeSpan);
        return timeoutCts;
    }

    /// <summary>
    /// Generates a cryptographically random 64-character lowercase hexadecimal webhook signing secret.
    /// </summary>
    /// <returns>The generated webhook secret string.</returns>
    private static string GenerateWebhookSecret() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Logs when Conduit creation fails on Helix.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="status">The reported HTTP status.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create Twitch EventSub Conduit for client '{ClientId}' (status: {Status}).")]
    private static partial void LogConduitCreationFailed(ILogger logger, string clientId, string status);

    /// <summary>
    /// Logs when a Conduit is scaled up or down.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="conduitId">The Conduit identifier.</param>
    /// <param name="direction">The scaling direction (<c>up</c> or <c>down</c>).</param>
    /// <param name="newShardCount">The updated shard count.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Scaled Twitch EventSub Conduit '{ConduitId}' {Direction} to {NewShardCount} shard(s).")]
    private static partial void LogConduitScaled(ILogger logger, string conduitId, string direction, int newShardCount);

    /// <summary>
    /// Logs when activating a leased Conduit shard fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="conduitId">The Conduit identifier.</param>
    /// <param name="shardIndex">The shard index.</param>
    /// <param name="transportKind">The attempted transport kind.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed activating Twitch Conduit '{ConduitId}' shard {ShardIndex} ({TransportKind}).")]
    private static partial void LogShardActivationFailed(ILogger logger, string conduitId, int shardIndex, PlatformShardTransportKind transportKind, Exception exception);

    /// <summary>
    /// Logs when a <c>conduit.shard.disabled</c> notification arrives for an unknown Conduit ID.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="conduitId">The reported Conduit ID.</param>
    /// <param name="shardId">The reported shard ID.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring conduit.shard.disabled for unknown Conduit '{ConduitId}' shard '{ShardId}'.")]
    private static partial void LogShardDisabledUnknownConduit(ILogger logger, string conduitId, string shardId);

    /// <summary>
    /// Logs when a <c>conduit.shard.disabled</c> self-healing event is received.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="conduitId">The Conduit ID.</param>
    /// <param name="shardIndex">The disabled shard index.</param>
    /// <param name="status">The reported disabled status.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Received conduit.shard.disabled for Conduit '{ConduitId}' shard {ShardIndex} (status: {Status}); initiating recovery.")]
    private static partial void LogShardDisabledReceived(ILogger logger, string conduitId, int shardIndex, string status);

    /// <summary>
    /// Logs completion of graceful drain handoff for owned Conduit shards.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="totalShards">Total shards owned at drain start.</param>
    /// <param name="unclaimedCount">Shards not claimed by a replacement node before drain timeout.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Completed Twitch Conduit drain for {TotalShards} shard(s); {UnclaimedCount} released on timeout.")]
    private static partial void LogDrainCompleted(ILogger logger, int totalShards, int unclaimedCount);

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Composite dictionary key identifying a locally owned Conduit shard.
    /// </summary>
    /// <param name="ClientId">The Twitch application client identifier.</param>
    /// <param name="ShardIndex">The zero-based shard index.</param>
    private readonly record struct OwnedShardKey(string ClientId, int ShardIndex);

    /// <summary>
    /// Holds an acquired App Access Token lease and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    /// <param name="scope">The owning async DI scope, if created.</param>
    /// <param name="lease">The leased workspace session.</param>
    private readonly struct AcquiredAppSession(AsyncServiceScope? scope, TwitchWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Gets the acquired <see cref="TwitchWorkspaceSessionLease"/>, if available.
        /// </summary>
        public TwitchWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Provides non-disposable host dependencies and callbacks to a <see cref="ManagedConduitShard"/>.
    /// </summary>
    /// <param name="Options">The coordinator timing and reconnect options.</param>
    /// <param name="WebSocketTransport">The WebSocket transport used to open shard connections.</param>
    /// <param name="Dispatcher">The notification dispatcher for Conduit events.</param>
    /// <param name="ShardLeaseStore">The persistent shard lease store.</param>
    /// <param name="TimeProvider">The time provider for timeouts and reconnect backoff.</param>
    /// <param name="OwnedShards">The locally owned shard registry.</param>
    /// <param name="IsDraining">Returns whether the coordinator is currently draining.</param>
    /// <param name="AcquireAppSessionAsync">Acquires a leased App Access Token session.</param>
    /// <param name="AssignWebSocketShardAsync">Assigns a connected WebSocket session ID to a Conduit shard.</param>
    private sealed record ConduitShardHost(
        TwitchConduitCoordinatorOptions Options,
        IEventSubWebSocketTransport WebSocketTransport,
        TwitchEventSubNotificationDispatcher Dispatcher,
        IPlatformShardLeaseStore ShardLeaseStore,
        TimeProvider TimeProvider,
        ConcurrentDictionary<OwnedShardKey, ManagedConduitShard> OwnedShards,
        Func<bool> IsDraining,
        Func<Guid?, CancellationToken, ValueTask<AcquiredAppSession>> AcquireAppSessionAsync,
        Func<TwitchSession, Guid, string, int, string, CancellationToken, Task<string>> AssignWebSocketShardAsync);

    /// <summary>
    /// Manages the runtime WebSocket connection, receive loop, reconnect handoff, and status for a single leased Conduit shard.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="ManagedConduitShard"/> class.
    /// </remarks>
    /// <param name="host">The non-disposable host dependency adapter.</param>
    /// <param name="clientId">The Twitch application client ID.</param>
    /// <param name="conduitGuid">The Conduit GUID.</param>
    /// <param name="conduitIdString">The formatted Conduit ID string.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="fencingToken">The fencing token held for this lease.</param>
    /// <param name="transportKind">The active transport kind.</param>
    /// <param name="status">The initial shard status.</param>
    private sealed class ManagedConduitShard(
        ConduitShardHost host,
        string clientId,
        Guid conduitGuid,
        string conduitIdString,
        int shardIndex,
        long fencingToken,
        PlatformShardTransportKind transportKind,
        string status) : IAsyncDisposable
    {
        /// <summary>
        /// Non-disposable host dependencies and callbacks provided by the coordinator.
        /// </summary>
        private readonly ConduitShardHost _host = host;

        /// <summary>
        /// Cancellation source stopping this shard's receive and reconnect loop.
        /// </summary>
        private readonly CancellationTokenSource _shardCts = new();

        /// <summary>
        /// Disposal guard flag (<c>0</c> = active, <c>1</c> = disposed).
        /// </summary>
        private int _disposed;

        /// <summary>
        /// Current WebSocket connection instance for WebSocket shards.
        /// </summary>
        private IEventSubWebSocketConnection? _connection;

        /// <summary>
        /// Background receive loop task.
        /// </summary>
        private Task? _loopTask;

        /// <summary>
        /// Negotiated keepalive timeout in seconds.
        /// </summary>
        private int _keepaliveTimeoutSeconds = 10;

        /// <summary>
        /// Gets the Twitch application client identifier.
        /// </summary>
        public string ClientId { get; } = clientId;

        /// <summary>
        /// Gets the Conduit GUID.
        /// </summary>
        public Guid ConduitGuid { get; } = conduitGuid;

        /// <summary>
        /// Gets the formatted Conduit identifier string.
        /// </summary>
        public string ConduitIdString { get; } = conduitIdString;

        /// <summary>
        /// Gets the zero-based shard index.
        /// </summary>
        public int ShardIndex { get; } = shardIndex;

        /// <summary>
        /// Gets the fencing token protecting this shard lease.
        /// </summary>
        public long FencingToken { get; } = fencingToken;

        /// <summary>
        /// Gets the active transport kind for this shard.
        /// </summary>
        public PlatformShardTransportKind TransportKind { get; } = transportKind;

        /// <summary>
        /// Gets the latest known status string for this shard.
        /// </summary>
        public string Status { get; private set; } = status;

        /// <summary>
        /// Opens the initial WebSocket connection, awaits <c>session_welcome</c>, assigns the shard within 10s, and starts the receive loop.
        /// </summary>
        /// <param name="appSession">The App Access Token session for shard assignment.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="Task"/> representing the activation operation.</returns>
        public async Task StartWebSocketAsync(TwitchSession appSession, CancellationToken cancellationToken)
        {
            (IEventSubWebSocketConnection connection, EventSubSession welcome) = await this
                .ConnectAndWelcomeAsync(uri: null, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                string assignedStatus = await this._host
                    .AssignWebSocketShardAsync(
                        appSession,
                        this.ConduitGuid,
                        this.ConduitIdString,
                        this.ShardIndex,
                        welcome.Id!,
                        cancellationToken)
                    .ConfigureAwait(false);

                Volatile.Write(ref this._connection, connection);
                this._keepaliveTimeoutSeconds = Math.Clamp(welcome.KeepaliveTimeoutSeconds ?? 10, 10, 600);
                this.Status = assignedStatus;

                this._loopTask = Task.Run(() => this.RunLoopAsync(connection), CancellationToken.None);
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Immediately reconnects and re-assigns this WebSocket shard in response to a <c>conduit.shard.disabled</c> notification.
        /// </summary>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="Task"/> representing the reconnect operation.</returns>
        public async Task TriggerReconnectAsync(CancellationToken cancellationToken)
        {
            IEventSubWebSocketConnection? oldConnection = Volatile.Read(ref this._connection);
            AcquiredAppSession acquired = await this._host
                .AcquireAppSessionAsync(null, cancellationToken)
                .ConfigureAwait(false);
            await using (acquired.ConfigureAwait(false))
            {
                if (acquired.Lease is not { } appLease)
                {
                    return;
                }

                (IEventSubWebSocketConnection replacement, EventSubSession welcome) = await this
                    .ConnectAndWelcomeAsync(uri: null, cancellationToken)
                    .ConfigureAwait(false);
                try
                {
                    string assignedStatus = await this._host
                        .AssignWebSocketShardAsync(
                            appLease.TwitchSession,
                            this.ConduitGuid,
                            this.ConduitIdString,
                            this.ShardIndex,
                            welcome.Id!,
                            cancellationToken)
                        .ConfigureAwait(false);

                    Volatile.Write(ref this._connection, replacement);
                    this._keepaliveTimeoutSeconds = Math.Clamp(welcome.KeepaliveTimeoutSeconds ?? 10, 10, 600);
                    this.Status = assignedStatus;
                    this._loopTask = Task.Run(() => this.RunLoopAsync(replacement), CancellationToken.None);

                    if (oldConnection is not null)
                    {
                        await oldConnection.CloseAsync(WebSocketCloseStatus.NormalClosure, "Shard recovered", CancellationToken.None).ConfigureAwait(false);
                        await oldConnection.DisposeAsync().ConfigureAwait(false);
                    }
                }
                catch
                {
                    await replacement.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => new(this.ShutdownAsync());

        /// <summary>
        /// Stops the receive loop, closes the active WebSocket if any, and disposes resources.
        /// </summary>
        /// <returns>A <see cref="Task"/> representing shutdown.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shutdown must finish cleanup without throwing.")]
        public async Task ShutdownAsync()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            await this._shardCts.CancelAsync().ConfigureAwait(false);

            IEventSubWebSocketConnection? active = Interlocked.Exchange(ref this._connection, null);
            if (active is not null)
            {
                await active.CloseAsync(WebSocketCloseStatus.NormalClosure, "Shard shutdown", CancellationToken.None).ConfigureAwait(false);
            }

            Task? loop = this._loopTask;
            if (loop is not null)
            {
                try
                {
                    await loop.ConfigureAwait(false);
                }
                catch
                {
                    // Loop errors are already handled inside RunLoopAsync.
                }
            }

            if (active is not null)
            {
                await active.DisposeAsync().ConfigureAwait(false);
            }

            this._shardCts.Dispose();
        }

        /// <summary>
        /// Opens a WebSocket connection and waits for <c>session_welcome</c> within <see cref="TwitchConduitCoordinatorOptions.WelcomeTimeout"/>.
        /// </summary>
        /// <param name="uri">Optional reconnect URI override.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>The connected WebSocket and welcome session metadata.</returns>
        private async Task<(IEventSubWebSocketConnection Connection, EventSubSession Welcome)> ConnectAndWelcomeAsync(
            Uri? uri,
            CancellationToken cancellationToken)
        {
            IEventSubWebSocketConnection connection = await this._host.WebSocketTransport
                .ConnectAsync(uri is null ? this._host.Options.KeepaliveTimeoutSeconds : null, uri, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                TimeSpan welcomeTimeout = this._host.Options.WelcomeTimeout > TimeSpan.Zero
                    ? this._host.Options.WelcomeTimeout
                    : TimeSpan.FromSeconds(10);

                using CancellationTokenSource timeoutCts = CreateTimeoutCts(this._host.TimeProvider, welcomeTimeout, cancellationToken, out ITimer timer);
                using (timer)
                {
                    EventSubWebsocketResult result = await connection.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                    return result.Exception is not null
                        ? throw new InvalidOperationException("Failed while awaiting Conduit shard session_welcome.", result.Exception)
                        : result.CloseCode.HasValue
                        ? throw new InvalidOperationException($"Conduit shard WebSocket closed before session_welcome with code {result.CloseCode.Value}.")
                        : result.Event is not EventSubEvent welcomeEvent
                        || welcomeEvent.Metadata?.MessageType != EventMetadata.MessageTypes.SessionWelcome
                        || welcomeEvent.Payload?.Session is not { Id.Length: > 0 } session
                        ? throw new InvalidOperationException("Expected session_welcome message on Conduit shard WebSocket.")
                        : ((IEventSubWebSocketConnection Connection, EventSubSession Welcome))(connection, session);
                }
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Runs the receive loop for <paramref name="connection"/>, dispatching events, handling <c>session_reconnect</c>,
        /// and reconnecting on unexpected drops while this node retains a valid fencing token.
        /// </summary>
        /// <param name="connection">The active WebSocket connection.</param>
        /// <returns>A <see cref="Task"/> completing when the connection is superseded or stopped.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background WebSocket receive loops must isolate errors and reconnect while lease fencing remains valid.")]
        private async Task RunLoopAsync(IEventSubWebSocketConnection connection)
        {
            IEventSubWebSocketConnection currentConnection = connection;
            CancellationToken token = this._shardCts.Token;

            while (!token.IsCancellationRequested && ReferenceEquals(Volatile.Read(ref this._connection), currentConnection))
            {
                TimeSpan watchdogTimeout = TimeSpan.FromSeconds(this._keepaliveTimeoutSeconds) + this._host.Options.KeepaliveGracePeriod;
                if (watchdogTimeout <= TimeSpan.Zero)
                {
                    watchdogTimeout = TimeSpan.FromSeconds(10);
                }

                EventSubWebsocketResult result;
                using (CancellationTokenSource receiveTimeoutCts = CreateTimeoutCts(this._host.TimeProvider, watchdogTimeout, token, out ITimer timer))
                using (timer)
                {
                    try
                    {
                        result = await currentConnection.ReceiveAsync(receiveTimeoutCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        result = new EventSubWebsocketResult { CloseCode = TwitchEventSubClient.CloseCodes.NetworkTimeout };
                    }
                }

                if (token.IsCancellationRequested || !ReferenceEquals(Volatile.Read(ref this._connection), currentConnection))
                {
                    return;
                }

                if (result.CloseCode.HasValue || result.Exception is not null)
                {
                    IEventSubWebSocketConnection? reconnected = await this.TryReconnectAfterDropAsync(currentConnection, token).ConfigureAwait(false);
                    if (reconnected is null)
                    {
                        return;
                    }

                    currentConnection = reconnected;
                    continue;
                }

                if (result.IsDuplicate == true || result.Event is null)
                {
                    continue;
                }

                EventMetadata.MessageTypes? messageType = result.Event.Metadata?.MessageType;
                if (messageType is EventMetadata.MessageTypes.SessionKeepAlive or EventMetadata.MessageTypes.SessionWelcome)
                {
                    continue;
                }

                if (messageType == EventMetadata.MessageTypes.SessionReconnect)
                {
                    Uri? reconnectUrl = (result.Event as EventSubEvent)?.Payload?.Session?.ReconnectUrl;
                    if (reconnectUrl is not null)
                    {
                        IEventSubWebSocketConnection? replacement = await this.TryHandleSessionReconnectAsync(currentConnection, reconnectUrl, token).ConfigureAwait(false);
                        if (replacement is not null)
                        {
                            currentConnection = replacement;
                        }
                    }

                    continue;
                }

                try
                {
                    await this._host.Dispatcher
                        .DispatchConduitEventAsync(this.ConduitIdString, result.Event, this.ClientId, token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                    // Dispatch errors are logged inside dispatcher and must not terminate the shard loop.
                }
            }
        }

        /// <summary>
        /// Opens a replacement socket to <paramref name="reconnectUrl"/>, re-assigns the Conduit shard within 10s, swaps connections, and closes the old socket.
        /// </summary>
        /// <param name="oldConnection">The previous socket.</param>
        /// <param name="reconnectUrl">The Twitch reconnect URL.</param>
        /// <param name="token">The shard cancellation token.</param>
        /// <returns>The replacement connection when swap succeeds; otherwise, <see langword="null"/>.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Reconnect errors must leave the existing socket intact when possible.")]
        private async Task<IEventSubWebSocketConnection?> TryHandleSessionReconnectAsync(
            IEventSubWebSocketConnection oldConnection,
            Uri reconnectUrl,
            CancellationToken token)
        {
            try
            {
                AcquiredAppSession acquired = await this._host.AcquireAppSessionAsync(null, token).ConfigureAwait(false);
                await using (acquired.ConfigureAwait(false))
                {
                    if (acquired.Lease is not { } appLease)
                    {
                        return null;
                    }

                    (IEventSubWebSocketConnection replacement, EventSubSession welcome) = await this
                        .ConnectAndWelcomeAsync(reconnectUrl, token)
                        .ConfigureAwait(false);
                    try
                    {
                        string status = await this._host
                            .AssignWebSocketShardAsync(appLease.TwitchSession, this.ConduitGuid, this.ConduitIdString, this.ShardIndex, welcome.Id!, token)
                            .ConfigureAwait(false);

                        Volatile.Write(ref this._connection, replacement);
                        this._keepaliveTimeoutSeconds = Math.Clamp(welcome.KeepaliveTimeoutSeconds ?? this._keepaliveTimeoutSeconds, 10, 600);
                        this.Status = status;

                        await oldConnection.CloseAsync(WebSocketCloseStatus.NormalClosure, "Reconnected", CancellationToken.None).ConfigureAwait(false);
                        await oldConnection.DisposeAsync().ConfigureAwait(false);
                        return replacement;
                    }
                    catch
                    {
                        await replacement.DisposeAsync().ConfigureAwait(false);
                        throw;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Reconnects and re-assigns the shard after a drop while this node still retains a valid lease fencing token.
        /// </summary>
        /// <param name="droppedConnection">The dropped socket.</param>
        /// <param name="token">The shard cancellation token.</param>
        /// <returns>The replacement connection when reconnected; otherwise, <see langword="null"/>.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Drop recovery must terminate cleanly when lease renewal fails or shutdown begins.")]
        private async Task<IEventSubWebSocketConnection?> TryReconnectAfterDropAsync(
            IEventSubWebSocketConnection droppedConnection,
            CancellationToken token)
        {
            await droppedConnection.DisposeAsync().ConfigureAwait(false);

            try
            {
                bool stillOwned = await this._host.ShardLeaseStore
                    .TryRenewShardLeaseAsync(_twitchPlatformId, this.ClientId, this.ShardIndex, this.FencingToken, "reconnecting", token)
                    .ConfigureAwait(false);
                if (!stillOwned || this._host.IsDraining())
                {
                    _ = this._host.OwnedShards.TryRemove(new OwnedShardKey(this.ClientId, this.ShardIndex), out _);
                    return null;
                }

                if (this._host.Options.ReconnectBackoff > TimeSpan.Zero)
                {
                    await Task.Delay(this._host.Options.ReconnectBackoff, this._host.TimeProvider, token).ConfigureAwait(false);
                }

                AcquiredAppSession acquired = await this._host.AcquireAppSessionAsync(null, token).ConfigureAwait(false);
                await using (acquired.ConfigureAwait(false))
                {
                    if (acquired.Lease is not { } appLease)
                    {
                        return null;
                    }

                    (IEventSubWebSocketConnection replacement, EventSubSession welcome) = await this
                        .ConnectAndWelcomeAsync(uri: null, token)
                        .ConfigureAwait(false);

                    string status = await this._host
                        .AssignWebSocketShardAsync(appLease.TwitchSession, this.ConduitGuid, this.ConduitIdString, this.ShardIndex, welcome.Id!, token)
                        .ConfigureAwait(false);

                    Volatile.Write(ref this._connection, replacement);
                    this._keepaliveTimeoutSeconds = Math.Clamp(welcome.KeepaliveTimeoutSeconds ?? 10, 10, 600);
                    this.Status = status;
                    _ = await this._host.ShardLeaseStore
                        .TryRenewShardLeaseAsync(_twitchPlatformId, this.ClientId, this.ShardIndex, this.FencingToken, status, token)
                        .ConfigureAwait(false);
                    return replacement;
                }
            }
            catch
            {
                _ = this._host.OwnedShards.TryRemove(new OwnedShardKey(this.ClientId, this.ShardIndex), out _);
                return null;
            }
        }
    }

    #endregion Private Nested Types
}
