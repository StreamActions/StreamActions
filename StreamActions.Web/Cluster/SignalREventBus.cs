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

using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Web.Hubs;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Web.Cluster;

/// <summary>
/// Distributed <see cref="IEventBus"/> bridging local <see cref="InMemoryEventBus"/> subscribers with
/// <see cref="ClusterEventBusHub"/> over SignalR while short-circuiting with zero overhead in standalone <see cref="NodeMode.AllInOne"/> mode.
/// </summary>
public sealed partial class SignalREventBus : IEventBus, IHostedService, IAsyncDisposable
{
    /// <summary>
    /// Local bounded in-memory event bus serving subscribers on this node.
    /// </summary>
    private readonly InMemoryEventBus _innerBus;

    /// <summary>
    /// Active node topology governing role, shard, and hub hosting mode.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Node bootstrap options containing backplane URL and cluster shared secret.
    /// </summary>
    private readonly NodeBootstrapOptions _nodeOptions;

    /// <summary>
    /// Registry of connected peer nodes used for direct hub-host dispatches.
    /// </summary>
    private readonly ClusterNodeRegistry _nodeRegistry;

    /// <summary>
    /// Hub context used when this node hosts <see cref="ClusterEventBusHub"/>.
    /// </summary>
    private readonly IHubContext<ClusterEventBusHub>? _hubContext;

    /// <summary>
    /// Optional SignalR HTTP connection configurator for client certificates or in-memory test handlers.
    /// </summary>
    private readonly IClusterHubConnectionConfigurator? _connectionConfigurator;

    /// <summary>
    /// Optional service provider used to resolve <see cref="IPartitionLeaseCoordinator"/> lazily without creating a DI construction cycle.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional Hub-to-Hub mesh backplane used to relay local events when this node hosts the cluster Hub.
    /// </summary>
    private readonly IClusterHubBackplane? _hubBackplane;

    /// <summary>
    /// Optional dynamic partition lease coordinator supplying owned virtual buckets.
    /// </summary>
    private IPartitionLeaseCoordinator? _leaseCoordinator;

    /// <summary>
    /// Time provider used to stamp outgoing <see cref="ClusterEventEnvelope"/> instances.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for SignalR backplane connectivity and dispatch diagnostics.
    /// </summary>
    private readonly ILogger<SignalREventBus> _logger;

    /// <summary>
    /// Normalized cluster backplane hub URI when acting as a client node, or <see langword="null"/>.
    /// </summary>
    private readonly Uri? _backplaneHubUri;

    /// <summary>
    /// Indicates whether this node hosts <see cref="ClusterEventBusHub"/> locally.
    /// </summary>
    private readonly bool _hostsHub;

    /// <summary>
    /// Indicates whether this node connects as a SignalR client to a remote <see cref="ClusterEventBusHub"/>.
    /// </summary>
    private readonly bool _isClient;

    /// <summary>
    /// Cancellation source signaled during shutdown or disposal.
    /// </summary>
    private readonly CancellationTokenSource _disposeCts = new();

    /// <summary>
    /// Gate serializing dynamic bucket ownership re-registration calls on <see cref="_hubConnection"/>.
    /// </summary>
    private readonly SemaphoreSlim _reregisterGate = new(1, 1);

    /// <summary>
    /// Active SignalR client connection when running as a remote peer node.
    /// </summary>
    private HubConnection? _hubConnection;

    /// <summary>
    /// Completion source signaled once the current connection has finished registering its topology with the hub.
    /// </summary>
    private TaskCompletionSource? _registrationReady;

    /// <summary>
    /// Active event handler subscribed to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/>.
    /// </summary>
    private EventHandler<PartitionOwnershipChangedEventArgs>? _ownershipChangedHandler;

    /// <summary>
    /// Disposal flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SignalREventBus"/> class.
    /// </summary>
    /// <param name="bootstrapOptions">Optional host bootstrap options.</param>
    /// <param name="nodeTopology">Optional node topology (defaults to standalone <see cref="NodeMode.AllInOne"/>).</param>
    /// <param name="nodeRegistry">Optional cluster node registry.</param>
    /// <param name="hubContext">Optional SignalR hub context for <see cref="ClusterEventBusHub"/>.</param>
    /// <param name="connectionConfigurator">Optional HTTP connection configurator for mTLS or in-memory test transport.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger for <see cref="SignalREventBus"/>.</param>
    /// <param name="innerBusLogger">Optional logger for the wrapped <see cref="InMemoryEventBus"/>.</param>
    /// <param name="hubBackplane">Optional Hub-to-Hub mesh backplane.</param>
    /// <param name="serviceProvider">Optional service provider for lazy <see cref="IPartitionLeaseCoordinator"/> resolution.</param>
    [ActivatorUtilitiesConstructor]
    public SignalREventBus(
        IOptions<BootstrapOptions>? bootstrapOptions = null,
        INodeTopology? nodeTopology = null,
        ClusterNodeRegistry? nodeRegistry = null,
        IHubContext<ClusterEventBusHub>? hubContext = null,
        IClusterHubConnectionConfigurator? connectionConfigurator = null,
        TimeProvider? timeProvider = null,
        ILogger<SignalREventBus>? logger = null,
        ILogger<InMemoryEventBus>? innerBusLogger = null,
        IClusterHubBackplane? hubBackplane = null,
        IServiceProvider? serviceProvider = null)
    {
        this._nodeOptions = bootstrapOptions?.Value.Node ?? new NodeBootstrapOptions();
        this._nodeTopology = nodeTopology ?? new DefaultNodeTopology(this._nodeOptions);
        this._nodeRegistry = nodeRegistry ?? new ClusterNodeRegistry();
        this._hubContext = hubContext;
        this._connectionConfigurator = connectionConfigurator;
        this._hubBackplane = hubBackplane;
        this._serviceProvider = serviceProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<SignalREventBus>.Instance;
        this._innerBus = new InMemoryEventBus(innerBusLogger ?? NullLogger<InMemoryEventBus>.Instance);

        this._hostsHub = this._nodeTopology.HostsClusterHub;
        string? rawUrl = this._nodeOptions.SignalRBackplaneUrl;
        this._backplaneHubUri = !this._hostsHub && !string.IsNullOrWhiteSpace(rawUrl)
            ? BuildClusterHubUri(rawUrl)
            : null;
        this._isClient = !this._hostsHub && this._backplaneHubUri is not null;
        this.IsStandalone = this._nodeTopology.Mode == NodeMode.AllInOne
            && !this._hostsHub
            && string.IsNullOrWhiteSpace(rawUrl);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SignalREventBus"/> class with an explicit <see cref="IPartitionLeaseCoordinator"/>.
    /// </summary>
    /// <param name="bootstrapOptions">Optional host bootstrap options.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    /// <param name="nodeRegistry">Optional cluster node registry.</param>
    /// <param name="hubContext">Optional SignalR hub context.</param>
    /// <param name="connectionConfigurator">Optional HTTP connection configurator.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="innerBusLogger">Optional inner bus logger.</param>
    /// <param name="leaseCoordinator">Explicit dynamic partition lease coordinator.</param>
    /// <param name="hubBackplane">Optional Hub-to-Hub mesh backplane.</param>
    internal SignalREventBus(
        IOptions<BootstrapOptions>? bootstrapOptions,
        INodeTopology? nodeTopology,
        ClusterNodeRegistry? nodeRegistry,
        IHubContext<ClusterEventBusHub>? hubContext,
        IClusterHubConnectionConfigurator? connectionConfigurator,
        TimeProvider? timeProvider,
        ILogger<SignalREventBus>? logger,
        ILogger<InMemoryEventBus>? innerBusLogger,
        IPartitionLeaseCoordinator leaseCoordinator,
        IClusterHubBackplane? hubBackplane = null)
        : this(
            bootstrapOptions,
            nodeTopology,
            nodeRegistry,
            hubContext,
            connectionConfigurator,
            timeProvider,
            logger,
            innerBusLogger,
            hubBackplane,
            serviceProvider: null) =>
        this._leaseCoordinator = leaseCoordinator;

    /// <summary>
    /// Gets a value indicating whether the bus is operating in zero-overhead standalone <see cref="NodeMode.AllInOne"/> mode.
    /// </summary>
    internal bool IsStandalone { get; }

    /// <inheritdoc/>
    public async ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(eventData);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        await this._innerBus.PublishAsync(eventData, cancellationToken).ConfigureAwait(false);

        if (this.IsStandalone)
        {
            return;
        }

        if (!ClusterEventSerializer.TrySerialize(
            eventData,
            this._nodeTopology.InstanceId,
            this._timeProvider.GetUtcNow(),
            out ClusterEventEnvelope? envelope))
        {
            return;
        }

        if (this._hostsHub)
        {
            if (this._hubContext is not null)
            {
                IReadOnlyList<string> targetConnectionIds = this._nodeRegistry.GetTargetConnectionIds(envelope, senderConnectionId: null);
                if (targetConnectionIds.Count > 0)
                {
                    await this._hubContext.Clients
                        .Clients(targetConnectionIds)
                        .SendAsync(ClusterEventBusHub.ReceiveEnvelopeMethod, envelope, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (envelope.HopCount == 0 && this._hubBackplane is not null)
            {
                await this._hubBackplane.PublishToPeerHubsAsync(envelope, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (this._isClient)
        {
            HubConnection? connection = Volatile.Read(ref this._hubConnection);
            if (connection is not null && connection.State == HubConnectionState.Connected)
            {
                TaskCompletionSource? registrationReady = Volatile.Read(ref this._registrationReady);
                if (registrationReady is not null && !registrationReady.Task.IsCompletedSuccessfully)
                {
                    try
                    {
                        await registrationReady.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        LogClientNotConnected(this._logger, typeof(TEvent).Name, this._nodeTopology.InstanceId);
                        return;
                    }

                    connection = Volatile.Read(ref this._hubConnection);
                    if (connection is null || connection.State != HubConnectionState.Connected)
                    {
                        LogClientNotConnected(this._logger, typeof(TEvent).Name, this._nodeTopology.InstanceId);
                        return;
                    }
                }

                await connection
                    .InvokeAsync(ClusterEventBusHub.PublishEnvelopeMethod, envelope, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            LogClientNotConnected(this._logger, typeof(TEvent).Name, this._nodeTopology.InstanceId);
        }
    }

    /// <inheritdoc/>
    public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(handler);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        return this._innerBus.Subscribe(handler);
    }

    /// <summary>
    /// Deserializes and dispatches a remote <see cref="ClusterEventEnvelope"/> to local subscribers only,
    /// suppressing re-broadcast to the cluster to prevent echo loops.
    /// </summary>
    /// <param name="envelope">The received cluster event envelope.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the envelope was allowlisted and dispatched locally; otherwise, <see langword="false"/>.</returns>
    public ValueTask<bool> ReceiveFromClusterAsync(
        ClusterEventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return Volatile.Read(ref this._disposed) != 0
            || string.Equals(envelope.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal)
            ? ValueTask.FromResult(false)
            : ClusterEventSerializer.PublishToEventBusAsync(this._innerBus, envelope, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        if (!this._isClient || this._backplaneHubUri is null)
        {
            return;
        }

        TaskCompletionSource registrationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref this._registrationReady, registrationReady);

        HubConnection connection = this.BuildHubConnection(this._backplaneHubUri);
        Volatile.Write(ref this._hubConnection, connection);

        try
        {
            await connection.StartAsync(cancellationToken).ConfigureAwait(false);
            await this.RegisterWithHubAsync(connection, cancellationToken).ConfigureAwait(false);

            IPartitionLeaseCoordinator? leaseCoordinator = this.ResolveLeaseCoordinator();
            if (leaseCoordinator is not null && this._nodeTopology.Mode is NodeMode.Source or NodeMode.Sink)
            {
                EventHandler<PartitionOwnershipChangedEventArgs> handler = this.OnLeaseOwnershipChanged;
                EventHandler<PartitionOwnershipChangedEventArgs>? previous = Interlocked.Exchange(ref this._ownershipChangedHandler, handler);
                if (previous is not null)
                {
                    leaseCoordinator.OwnershipChanged -= previous;
                }

                leaseCoordinator.OwnershipChanged += handler;
                if (leaseCoordinator.AssignmentMode == ShardAssignmentMode.DynamicLease)
                {
                    await this.RegisterWithHubAsync(connection, cancellationToken).ConfigureAwait(false);
                }
            }

            _ = registrationReady.TrySetResult();
        }
        catch
        {
            this.UnsubscribeOwnershipChanged();
            _ = registrationReady.TrySetCanceled(cancellationToken);
            if (Interlocked.CompareExchange(ref this._hubConnection, null, connection) == connection)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }

        LogBackplaneConnected(this._logger, this._nodeTopology.InstanceId, this._backplaneHubUri);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        this.UnsubscribeOwnershipChanged();
        _ = Interlocked.Exchange(ref this._registrationReady, null)?.TrySetCanceled(cancellationToken);
        HubConnection? connection = Interlocked.Exchange(ref this._hubConnection, null);
        if (connection is not null)
        {
            try
            {
                await connection.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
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

        this.UnsubscribeOwnershipChanged();
        _ = Interlocked.Exchange(ref this._registrationReady, null)?.TrySetCanceled();
        await this._disposeCts.CancelAsync().ConfigureAwait(false);

        HubConnection? connection = Interlocked.Exchange(ref this._hubConnection, null);
        if (connection is not null)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        this._innerBus.Dispose();
        this._reregisterGate.Dispose();
        this._disposeCts.Dispose();
    }

    /// <summary>
    /// Resolves the full SignalR hub endpoint URI from <paramref name="rawBackplaneUrl"/>.
    /// </summary>
    /// <param name="rawBackplaneUrl">The configured backplane base or hub URL.</param>
    /// <returns>The resolved absolute <see cref="Uri"/> targeting <c>/hubs/cluster-bus</c>.</returns>
    internal static Uri BuildClusterHubUri(string rawBackplaneUrl)
    {
        string trimmed = rawBackplaneUrl.Trim();
        Uri baseUri = new(trimmed, UriKind.Absolute);
        string path = baseUri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith(ClusterEventBusHub.HubPath, StringComparison.OrdinalIgnoreCase))
        {
            return baseUri;
        }

        UriBuilder builder = new(baseUri)
        {
            Path = string.IsNullOrEmpty(path) || string.Equals(path, "/", StringComparison.Ordinal)
                ? ClusterEventBusHub.HubPath
                : $"{path}{ClusterEventBusHub.HubPath}",
        };
        return builder.Uri;
    }

    /// <summary>
    /// Constructs a configured <see cref="HubConnection"/> with automatic reconnect, secret headers, and receive handlers.
    /// </summary>
    /// <param name="hubUri">The target cluster hub URI.</param>
    /// <returns>The configured <see cref="HubConnection"/> instance.</returns>
    private HubConnection BuildHubConnection(Uri hubUri)
    {
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                if (!string.IsNullOrWhiteSpace(this._nodeOptions.ClusterSharedSecret))
                {
                    options.Headers[ClusterAuthenticationValidator.ClusterSecretHeaderName] = this._nodeOptions.ClusterSharedSecret.Trim();
                }

                this._connectionConfigurator?.Configure(options);
            })
            .WithAutomaticReconnect()
            .Build();

        _ = connection.On<ClusterEventEnvelope>(
            ClusterEventBusHub.ReceiveEnvelopeMethod,
            async envelope =>
            {
                if (envelope is null || Volatile.Read(ref this._disposed) != 0)
                {
                    return;
                }

                try
                {
                    _ = await this.ReceiveFromClusterAsync(envelope, this._disposeCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (this._disposeCts.IsCancellationRequested)
                {
                    // Normal shutdown.
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogEnvelopeDispatchError(this._logger, envelope.EventType, envelope.OriginInstanceId, ex);
                }
            });

        connection.Reconnecting += exception =>
        {
            if (Volatile.Read(ref this._disposed) == 0)
            {
                TaskCompletionSource pendingRegistration = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = Interlocked.Exchange(ref this._registrationReady, pendingRegistration)?.TrySetCanceled();
            }

            return Task.CompletedTask;
        };

        connection.Reconnected += async connectionId =>
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            TaskCompletionSource? registrationReady = Volatile.Read(ref this._registrationReady);
            try
            {
                await this.RegisterWithHubAsync(connection, this._disposeCts.Token).ConfigureAwait(false);
                _ = registrationReady?.TrySetResult();
            }
            catch (OperationCanceledException) when (this._disposeCts.IsCancellationRequested)
            {
                _ = registrationReady?.TrySetCanceled();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _ = registrationReady?.TrySetCanceled();
                LogReregisterError(this._logger, this._nodeTopology.InstanceId, ex);
            }
        };

        return connection;
    }

    /// <summary>
    /// Resolves the dynamic virtual bucket ownership snapshot and virtual bucket count when
    /// <see cref="ShardAssignmentMode.DynamicLease"/> is active for a <see cref="NodeMode.Source"/> or <see cref="NodeMode.Sink"/> node.
    /// </summary>
    /// <param name="nodeTopology">The host node topology.</param>
    /// <param name="leaseCoordinator">The optional partition lease coordinator.</param>
    /// <returns>A tuple containing the owned bucket collection (or <see langword="null"/>) and virtual bucket count.</returns>
    internal static (IReadOnlyCollection<int>? OwnedBuckets, int VirtualBucketCount) ResolveDynamicBuckets(
        INodeTopology nodeTopology,
        IPartitionLeaseCoordinator? leaseCoordinator)
    {
        ArgumentNullException.ThrowIfNull(nodeTopology);

        if (leaseCoordinator is { AssignmentMode: ShardAssignmentMode.DynamicLease }
            && nodeTopology.Mode is NodeMode.Source or NodeMode.Sink)
        {
            string role = nodeTopology.Mode == NodeMode.Source ? "source" : "sink";
            return (leaseCoordinator.GetOwnedBuckets(role), leaseCoordinator.VirtualBucketCount);
        }

        return (null, 0);
    }

    /// <summary>
    /// Invokes <see cref="ClusterEventBusHub.RegisterNodeAsync"/> on the connected hub with this node's topology and dynamic bucket ownership.
    /// </summary>
    /// <param name="connection">The active SignalR hub connection.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing once node registration succeeds.</returns>
    private Task RegisterWithHubAsync(HubConnection connection, CancellationToken cancellationToken)
    {
        (IReadOnlyCollection<int>? ownedBuckets, int virtualBucketCount) = ResolveDynamicBuckets(
            this._nodeTopology,
            this.ResolveLeaseCoordinator());

        ClusterNodeRegistration registration = new(
            this._nodeTopology.InstanceId,
            this._nodeTopology.Mode,
            this._nodeTopology.ShardId,
            this._nodeTopology.TotalShards,
            this._nodeTopology.RunsWebFrontend,
            OwnedBuckets: ownedBuckets,
            VirtualBucketCount: virtualBucketCount,
            IsHubPeer: false);

        return connection.InvokeAsync(ClusterEventBusHub.RegisterNodeMethod, registration, cancellationToken);
    }

    /// <summary>
    /// Handles <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> by pushing an updated bucket registration to the active Hub.
    /// </summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The partition ownership transition arguments.</param>
    private void OnLeaseOwnershipChanged(object? sender, PartitionOwnershipChangedEventArgs args)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || this.ResolveLeaseCoordinator()?.AssignmentMode != ShardAssignmentMode.DynamicLease
            || this._nodeTopology.Mode is not (NodeMode.Source or NodeMode.Sink))
        {
            return;
        }

        string expectedRole = this._nodeTopology.Mode == NodeMode.Source ? "source" : "sink";
        if (!string.Equals(args.Role, expectedRole, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        HubConnection? connection = Volatile.Read(ref this._hubConnection);
        if (connection is null || connection.State != HubConnectionState.Connected)
        {
            return;
        }

        _ = this.ReregisterAfterOwnershipChangeAsync();
    }

    /// <summary>
    /// Serializes dynamic bucket re-registration onto <see cref="_hubConnection"/> following an ownership change.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous re-registration.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background re-registration failures are logged without crashing lease rebalance threads.")]
    private async Task ReregisterAfterOwnershipChangeAsync()
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        CancellationToken token;
        try
        {
            token = this._disposeCts.Token;
            await this._reregisterGate.WaitAsync(token).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            HubConnection? connection = Volatile.Read(ref this._hubConnection);
            if (connection is null || connection.State != HubConnectionState.Connected)
            {
                return;
            }

            await this.RegisterWithHubAsync(connection, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (this._disposeCts.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Normal shutdown.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogReregisterError(this._logger, this._nodeTopology.InstanceId, ex);
        }
        finally
        {
            if (Volatile.Read(ref this._disposed) == 0)
            {
                try
                {
                    _ = this._reregisterGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Normal shutdown.
                }
            }
        }
    }

    /// <summary>
    /// Lazily resolves <see cref="IPartitionLeaseCoordinator"/> from <see cref="_serviceProvider"/> when not explicitly supplied.
    /// </summary>
    /// <returns>The resolved <see cref="IPartitionLeaseCoordinator"/>, or <see langword="null"/>.</returns>
    private IPartitionLeaseCoordinator? ResolveLeaseCoordinator()
    {
        IPartitionLeaseCoordinator? coordinator = Volatile.Read(ref this._leaseCoordinator);
        if (coordinator is null && this._serviceProvider is not null)
        {
            coordinator = this._serviceProvider.GetService<IPartitionLeaseCoordinator>();
            if (coordinator is not null)
            {
                _ = Interlocked.CompareExchange(ref this._leaseCoordinator, coordinator, null);
                coordinator = Volatile.Read(ref this._leaseCoordinator);
            }
        }

        return coordinator;
    }

    /// <summary>
    /// Unsubscribes any active <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> handler.
    /// </summary>
    private void UnsubscribeOwnershipChanged()
    {
        EventHandler<PartitionOwnershipChangedEventArgs>? handler = Interlocked.Exchange(ref this._ownershipChangedHandler, null);
        IPartitionLeaseCoordinator? leaseCoordinator = Volatile.Read(ref this._leaseCoordinator);
        if (handler is not null && leaseCoordinator is not null)
        {
            leaseCoordinator.OwnershipChanged -= handler;
        }
    }

    /// <summary>
    /// Logs successful connection and registration with the cluster backplane hub.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local node instance identifier.</param>
    /// <param name="hubUri">The connected hub URI.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Cluster node '{InstanceId}' connected to backplane hub {HubUri}.")]
    private static partial void LogBackplaneConnected(ILogger logger, string instanceId, Uri hubUri);

    /// <summary>
    /// Logs when an outbound cluster event could not be forwarded because the SignalR connection is not currently connected.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="eventType">The event type name.</param>
    /// <param name="instanceId">The local node instance identifier.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped cluster forwarding for '{EventType}' on '{InstanceId}' because the SignalR backplane is not connected.")]
    private static partial void LogClientNotConnected(ILogger logger, string eventType, string instanceId);

    /// <summary>
    /// Logs an unexpected error dispatching a received cluster envelope to local subscribers.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="eventType">The envelope event type name.</param>
    /// <param name="originInstanceId">The originating node instance identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch cluster envelope '{EventType}' from '{OriginInstanceId}'.")]
    private static partial void LogEnvelopeDispatchError(ILogger logger, string eventType, string originInstanceId, Exception exception);

    /// <summary>
    /// Logs a failure re-registering node topology after SignalR automatic reconnection.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local node instance identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to re-register cluster node '{InstanceId}' after reconnect.")]
    private static partial void LogReregisterError(ILogger logger, string instanceId, Exception exception);
}
