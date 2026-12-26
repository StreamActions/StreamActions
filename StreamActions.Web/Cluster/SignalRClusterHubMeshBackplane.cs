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

using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Web.Hubs;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Web.Cluster;

/// <summary>
/// Active SignalR Hub-to-Hub peer mesh backplane enabling high-availability multi-replica
/// <see cref="ClusterEventBusHub"/> deployments with strictly loop-free 1-hop envelope relay.
/// </summary>
public sealed partial class SignalRClusterHubMeshBackplane : IClusterHubBackplane, IHostedService, IAsyncDisposable
{
    /// <summary>
    /// Host node bootstrap configuration options.
    /// </summary>
    private readonly NodeBootstrapOptions _nodeOptions;

    /// <summary>
    /// Active topology metadata of the local host node.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Optional cluster lease store used for dynamic peer Hub discovery.
    /// </summary>
    private readonly IClusterLeaseStore? _leaseStore;

    /// <summary>
    /// Optional SignalR HTTP connection configurator for mTLS client certificates or test server routing.
    /// </summary>
    private readonly IClusterHubConnectionConfigurator? _connectionConfigurator;

    /// <summary>
    /// Time provider driving active node heartbeat cutoffs and periodic discovery ticks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for peer Hub discovery, connection lifecycle, and relay diagnostics.
    /// </summary>
    private readonly ILogger<SignalRClusterHubMeshBackplane> _logger;

    /// <summary>
    /// Normalized self peer Hub URL excluded from outbound mesh connections, or <see langword="null"/>.
    /// </summary>
    private readonly string? _selfPeerHubUrl;

    /// <summary>
    /// Periodic peer Hub discovery interval.
    /// </summary>
    private readonly TimeSpan _discoveryInterval;

    /// <summary>
    /// Heartbeat freshness window used when querying active peer Hubs from <see cref="_leaseStore"/>.
    /// </summary>
    private readonly TimeSpan _activeWindow;

    /// <summary>
    /// Active outbound SignalR connections to peer Hubs keyed by normalized absolute Hub URI.
    /// </summary>
    private readonly ConcurrentDictionary<string, PeerHubConnectionEntry> _peerConnections = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gate serializing peer Hub discovery and connection reconciliation passes.
    /// </summary>
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>
    /// Cancellation source controlling the background periodic discovery loop.
    /// </summary>
    private CancellationTokenSource? _stoppingCts;

    /// <summary>
    /// Background periodic discovery task when running.
    /// </summary>
    private Task? _backgroundTask;

    /// <summary>
    /// Disposal guard flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SignalRClusterHubMeshBackplane"/> class.
    /// </summary>
    /// <param name="bootstrapOptions">Optional host bootstrap options.</param>
    /// <param name="nodeTopology">Optional active node topology.</param>
    /// <param name="leaseStore">Optional cluster lease store for dynamic peer Hub discovery.</param>
    /// <param name="connectionConfigurator">Optional HTTP connection configurator for mTLS or in-memory test routing.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public SignalRClusterHubMeshBackplane(
        IOptions<BootstrapOptions>? bootstrapOptions = null,
        INodeTopology? nodeTopology = null,
        IClusterLeaseStore? leaseStore = null,
        IClusterHubConnectionConfigurator? connectionConfigurator = null,
        TimeProvider? timeProvider = null,
        ILogger<SignalRClusterHubMeshBackplane>? logger = null)
    {
        this._nodeOptions = bootstrapOptions?.Value.Node ?? new NodeBootstrapOptions();
        this._nodeTopology = nodeTopology ?? new DefaultNodeTopology(this._nodeOptions);
        this._leaseStore = leaseStore;
        this._connectionConfigurator = connectionConfigurator;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<SignalRClusterHubMeshBackplane>.Instance;

        this._discoveryInterval = TimeSpan.FromSeconds(Math.Max(1, this._nodeOptions.LeaseRenewIntervalSeconds));
        this._activeWindow = TimeSpan.FromSeconds(Math.Max(1, this._nodeOptions.LeaseDurationSeconds));
        this._selfPeerHubUrl = TryNormalizePeerHubUri(this._nodeOptions.HubPeerUrl, out Uri? selfUri)
            ? selfUri.AbsoluteUri
            : null;
    }

    /// <inheritdoc/>
    public int ConnectedPeerHubCount
    {
        get
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return 0;
            }

            int count = 0;
            foreach (PeerHubConnectionEntry entry in this._peerConnections.Values)
            {
                if (entry.Connection.State == HubConnectionState.Connected)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<string> GetConnectedPeerHubUrls()
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return [];
        }

        List<string> urls = [];
        foreach (PeerHubConnectionEntry entry in this._peerConnections.Values)
        {
            if (entry.Connection.State == HubConnectionState.Connected)
            {
                urls.Add(entry.Uri.AbsoluteUri);
            }
        }

        urls.Sort(StringComparer.OrdinalIgnoreCase);
        return urls;
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One unavailable peer Hub must not abort relay to remaining healthy peer Hubs.")]
    public async ValueTask PublishToPeerHubsAsync(
        ClusterEventEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (!this._nodeTopology.HostsClusterHub
            || Volatile.Read(ref this._disposed) != 0
            || envelope.HopCount >= 1
            || this._peerConnections.IsEmpty)
        {
            return;
        }

        ClusterEventEnvelope relayed = envelope with { HopCount = envelope.HopCount + 1 };
        PeerHubConnectionEntry[] snapshot = [.. this._peerConnections.Values];

        foreach (PeerHubConnectionEntry entry in snapshot)
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            if (entry.Connection.State != HubConnectionState.Connected)
            {
                continue;
            }

            try
            {
                await entry.Connection
                    .InvokeAsync(ClusterEventBusHub.RelayFromPeerHubMethod, relayed, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogPeerRelayFailed(this._logger, this._nodeTopology.InstanceId, entry.Uri, relayed.EventType, ex);
            }
        }
    }

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!this._nodeTopology.HostsClusterHub)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationToken stoppingToken = nextCts.Token;
        CancellationTokenSource? previousCts = Interlocked.Exchange(ref this._stoppingCts, nextCts);
        if (previousCts is not null)
        {
            try
            {
                await previousCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // Expected if already disposed concurrently.
            }
            finally
            {
                previousCts.Dispose();
            }
        }

        if (Volatile.Read(ref this._disposed) != 0)
        {
            if (Interlocked.CompareExchange(ref this._stoppingCts, null, nextCts) == nextCts)
            {
                try
                {
                    await nextCts.CancelAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    // Expected during concurrent disposal.
                }
                finally
                {
                    nextCts.Dispose();
                }
            }

            ObjectDisposedException.ThrowIf(true, this);
        }

        await this.RefreshPeerHubsAsync(cancellationToken).ConfigureAwait(false);
        this._backgroundTask = this.RunDiscoveryLoopAsync(stoppingToken);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? stoppingCts = Interlocked.Exchange(ref this._stoppingCts, null);
        Task? backgroundTask = Interlocked.Exchange(ref this._backgroundTask, null);

        if (stoppingCts is not null)
        {
            try
            {
                await stoppingCts.CancelAsync().ConfigureAwait(false);
                if (backgroundTask is not null)
                {
                    try
                    {
                        await backgroundTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during shutdown cancellation.
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                // Expected when DisposeAsync races with StopAsync.
            }
            finally
            {
                stoppingCts.Dispose();
            }
        }

        await this.CloseAllPeerConnectionsAsync(stopFirst: true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        CancellationTokenSource? stoppingCts = Interlocked.Exchange(ref this._stoppingCts, null);
        Task? backgroundTask = Interlocked.Exchange(ref this._backgroundTask, null);

        if (stoppingCts is not null)
        {
            try
            {
                await stoppingCts.CancelAsync().ConfigureAwait(false);
                if (backgroundTask is not null)
                {
                    try
                    {
                        await backgroundTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during disposal cancellation.
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                // Expected if StopAsync already disposed the CTS.
            }
            finally
            {
                stoppingCts.Dispose();
            }
        }

        await this.CloseAllPeerConnectionsAsync(stopFirst: false, CancellationToken.None).ConfigureAwait(false);
        this._refreshGate.Dispose();
    }

    /// <summary>
    /// Executes a deterministic peer Hub discovery and connection reconciliation pass.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> completing once peer connections are reconciled.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Transient peer Hub connection failures are isolated and retried on the next discovery tick.")]
    internal async ValueTask RefreshPeerHubsAsync(CancellationToken cancellationToken = default)
    {
        if (!this._nodeTopology.HostsClusterHub || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        try
        {
            await this._refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            Dictionary<string, Uri> desiredPeers = await this.DiscoverPeerHubUrisAsync(cancellationToken).ConfigureAwait(false);

            foreach (string existingUrl in this._peerConnections.Keys)
            {
                bool shouldRemove = !desiredPeers.ContainsKey(existingUrl)
                    || (this._peerConnections.TryGetValue(existingUrl, out PeerHubConnectionEntry? current)
                        && current.Connection.State == HubConnectionState.Disconnected);

                if (shouldRemove && this._peerConnections.TryRemove(existingUrl, out PeerHubConnectionEntry? stale))
                {
                    await DisposeConnectionSafelyAsync(stale.Connection, stopFirst: true, cancellationToken).ConfigureAwait(false);
                    LogPeerHubRemoved(this._logger, this._nodeTopology.InstanceId, stale.Uri);
                }
            }

            foreach (KeyValuePair<string, Uri> desired in desiredPeers)
            {
                if (Volatile.Read(ref this._disposed) != 0 || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (this._peerConnections.ContainsKey(desired.Key))
                {
                    continue;
                }

                HubConnection connection = this.BuildPeerHubConnection(desired.Value);
                try
                {
                    await connection.StartAsync(cancellationToken).ConfigureAwait(false);
                    await this.RegisterAsPeerHubAsync(connection, cancellationToken).ConfigureAwait(false);

                    if (Volatile.Read(ref this._disposed) != 0)
                    {
                        await DisposeConnectionSafelyAsync(connection, stopFirst: true, CancellationToken.None).ConfigureAwait(false);
                        return;
                    }

                    this._peerConnections[desired.Key] = new PeerHubConnectionEntry(desired.Value, connection);
                    LogPeerHubConnected(this._logger, this._nodeTopology.InstanceId, desired.Value);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await DisposeConnectionSafelyAsync(connection, stopFirst: false, CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    await DisposeConnectionSafelyAsync(connection, stopFirst: false, CancellationToken.None).ConfigureAwait(false);
                    LogPeerHubConnectFailed(this._logger, this._nodeTopology.InstanceId, desired.Value, ex);
                }
            }
        }
        finally
        {
            if (Volatile.Read(ref this._disposed) == 0)
            {
                try
                {
                    _ = this._refreshGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Expected if DisposeAsync ran concurrently.
                }
            }
        }
    }

    /// <summary>
    /// Collects and normalizes peer Hub URIs from static <see cref="NodeBootstrapOptions.PeerHubUrls"/>
    /// and active cluster nodes in <see cref="IClusterLeaseStore"/>, excluding this node's own <see cref="NodeBootstrapOptions.HubPeerUrl"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A dictionary mapping normalized absolute URLs to <see cref="Uri"/> instances.</returns>
    private async ValueTask<Dictionary<string, Uri>> DiscoverPeerHubUrisAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, Uri> discovered = new(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(this._nodeOptions.PeerHubUrls))
        {
            string[] staticUrls = this._nodeOptions.PeerHubUrls.Split(
                [',', ';'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (string rawUrl in staticUrls)
            {
                this.TryAddDiscoveredPeer(rawUrl, discovered);
            }
        }

        if (this._leaseStore is not null)
        {
            DateTimeOffset activeSinceUtc = this._timeProvider.GetUtcNow() - this._activeWindow;
            IReadOnlyList<ClusterNodeEntity> activeHubs = await this._leaseStore
                .GetActiveNodesAsync(activeSinceUtc, hostsClusterHubFilter: true, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            foreach (ClusterNodeEntity node in activeHubs)
            {
                if (string.Equals(node.InstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal)
                    || string.IsNullOrWhiteSpace(node.HubPeerUrl))
                {
                    continue;
                }

                this.TryAddDiscoveredPeer(node.HubPeerUrl, discovered);
            }
        }

        return discovered;
    }

    /// <summary>
    /// Normalizes <paramref name="rawUrl"/> and adds it to <paramref name="discovered"/> unless invalid or matching this node's own peer Hub URL.
    /// </summary>
    /// <param name="rawUrl">The raw peer Hub base or endpoint URL.</param>
    /// <param name="discovered">The target dictionary of normalized peer Hub URIs.</param>
    private void TryAddDiscoveredPeer(string? rawUrl, Dictionary<string, Uri> discovered)
    {
        if (!TryNormalizePeerHubUri(rawUrl, out Uri? normalized))
        {
            if (!string.IsNullOrWhiteSpace(rawUrl))
            {
                LogInvalidPeerHubUrl(this._logger, this._nodeTopology.InstanceId, rawUrl);
            }

            return;
        }

        if (this._selfPeerHubUrl is not null
            && string.Equals(normalized.AbsoluteUri, this._selfPeerHubUrl, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = discovered.TryAdd(normalized.AbsoluteUri, normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize a peer Hub URL so its path terminates with <see cref="ClusterEventBusHub.HubPath"/>.
    /// </summary>
    /// <param name="rawUrl">The raw peer Hub URL string.</param>
    /// <param name="normalizedUri">When this method returns <see langword="true"/>, contains the normalized absolute <see cref="Uri"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="rawUrl"/> is a valid absolute HTTP(S) URI; otherwise, <see langword="false"/>.</returns>
    private static bool TryNormalizePeerHubUri(string? rawUrl, [NotNullWhen(true)] out Uri? normalizedUri)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            normalizedUri = null;
            return false;
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? parsed)
            || (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            normalizedUri = null;
            return false;
        }

        normalizedUri = SignalREventBus.BuildClusterHubUri(parsed.AbsoluteUri);
        return true;
    }

    /// <summary>
    /// Builds a configured <see cref="HubConnection"/> to a peer Hub using shared-secret headers and <see cref="IClusterHubConnectionConfigurator.ConfigureForPeerHub"/>.
    /// </summary>
    /// <param name="peerHubUri">The normalized peer Hub URI.</param>
    /// <returns>The configured <see cref="HubConnection"/>.</returns>
    private HubConnection BuildPeerHubConnection(Uri peerHubUri)
    {
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(peerHubUri, options =>
            {
                if (!string.IsNullOrWhiteSpace(this._nodeOptions.ClusterSharedSecret))
                {
                    options.Headers[ClusterAuthenticationValidator.ClusterSecretHeaderName] = this._nodeOptions.ClusterSharedSecret.Trim();
                }

                this._connectionConfigurator?.ConfigureForPeerHub(peerHubUri, options);
            })
            .WithAutomaticReconnect()
            .Build();

        connection.Reconnected += async _ =>
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            try
            {
                await this.RegisterAsPeerHubAsync(connection, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogPeerHubConnectFailed(this._logger, this._nodeTopology.InstanceId, peerHubUri, ex);
            }
        };

        return connection;
    }

    /// <summary>
    /// Registers this Hub replica on a remote peer Hub with <see cref="ClusterNodeRegistration.IsHubPeer"/> set to <see langword="true"/>.
    /// </summary>
    /// <param name="connection">The connected peer Hub connection.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing once peer registration succeeds.</returns>
    private Task RegisterAsPeerHubAsync(HubConnection connection, CancellationToken cancellationToken)
    {
        ClusterNodeRegistration registration = new(
            this._nodeTopology.InstanceId,
            this._nodeTopology.Mode,
            this._nodeTopology.ShardId,
            this._nodeTopology.TotalShards,
            this._nodeTopology.RunsWebFrontend,
            IsHubPeer: true);

        return connection.InvokeAsync(ClusterEventBusHub.RegisterNodeMethod, registration, cancellationToken);
    }

    /// <summary>
    /// Runs the periodic peer Hub discovery timer loop until cancellation.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host stops.</param>
    /// <returns>A <see cref="Task"/> representing the background loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background discovery loop must isolate transient errors so subsequent ticks recover.")]
    private async Task RunDiscoveryLoopAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(this._discoveryInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await this.RefreshPeerHubsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogDiscoveryLoopError(this._logger, this._nodeTopology.InstanceId, ex);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during shutdown.
        }
    }

    /// <summary>
    /// Removes and disposes all tracked outbound peer Hub connections.
    /// </summary>
    /// <param name="stopFirst">Whether to call <see cref="HubConnection.StopAsync"/> prior to disposal.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> completing once all peer connections are disposed.</returns>
    private async ValueTask CloseAllPeerConnectionsAsync(bool stopFirst, CancellationToken cancellationToken)
    {
        foreach (string key in this._peerConnections.Keys)
        {
            if (this._peerConnections.TryRemove(key, out PeerHubConnectionEntry? entry))
            {
                await DisposeConnectionSafelyAsync(entry.Connection, stopFirst, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Safely stops and disposes a <see cref="HubConnection"/> while suppressing shutdown teardown exceptions.
    /// </summary>
    /// <param name="connection">The SignalR connection to dispose.</param>
    /// <param name="stopFirst">Whether to call <see cref="HubConnection.StopAsync"/> before disposal.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> completing once the connection is disposed.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shutdown connection teardown must not throw on already-aborted transports.")]
    private static async ValueTask DisposeConnectionSafelyAsync(
        HubConnection connection,
        bool stopFirst,
        CancellationToken cancellationToken)
    {
        if (stopFirst)
        {
            try
            {
                await connection.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Best-effort stop during teardown.
            }
        }

        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Best-effort dispose during teardown.
        }
    }

    /// <summary>
    /// Logs establishment of a peer Hub mesh connection.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local Hub instance identifier.</param>
    /// <param name="peerHubUri">The connected peer Hub URI.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Cluster Hub '{InstanceId}' connected to peer Hub {PeerHubUri}.")]
    private static partial void LogPeerHubConnected(ILogger logger, string instanceId, Uri peerHubUri);

    /// <summary>
    /// Logs removal of a stale or disconnected peer Hub mesh connection.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local Hub instance identifier.</param>
    /// <param name="peerHubUri">The removed peer Hub URI.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Cluster Hub '{InstanceId}' removed peer Hub {PeerHubUri}.")]
    private static partial void LogPeerHubRemoved(ILogger logger, string instanceId, Uri peerHubUri);

    /// <summary>
    /// Logs a failed peer Hub mesh connection attempt.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local Hub instance identifier.</param>
    /// <param name="peerHubUri">The target peer Hub URI.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster Hub '{InstanceId}' failed connecting to peer Hub {PeerHubUri}.")]
    private static partial void LogPeerHubConnectFailed(ILogger logger, string instanceId, Uri peerHubUri, Exception exception);

    /// <summary>
    /// Logs a failed envelope relay to a peer Hub.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local Hub instance identifier.</param>
    /// <param name="peerHubUri">The target peer Hub URI.</param>
    /// <param name="eventType">The envelope event type name.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster Hub '{InstanceId}' failed relaying '{EventType}' to peer Hub {PeerHubUri}.")]
    private static partial void LogPeerRelayFailed(ILogger logger, string instanceId, Uri peerHubUri, string eventType, Exception exception);

    /// <summary>
    /// Logs an invalid peer Hub URL encountered during discovery.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local Hub instance identifier.</param>
    /// <param name="rawUrl">The unparseable URL string.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster Hub '{InstanceId}' ignored invalid peer Hub URL '{RawUrl}'.")]
    private static partial void LogInvalidPeerHubUrl(ILogger logger, string instanceId, string rawUrl);

    /// <summary>
    /// Logs an unexpected failure during the periodic peer Hub discovery tick.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The local Hub instance identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster Hub '{InstanceId}' periodic peer discovery tick failed.")]
    private static partial void LogDiscoveryLoopError(ILogger logger, string instanceId, Exception exception);

    /// <summary>
    /// Tracks a single outbound peer Hub URI and its SignalR <see cref="HubConnection"/>.
    /// </summary>
    /// <param name="Uri">The normalized absolute peer Hub URI.</param>
    /// <param name="Connection">The managed SignalR client connection.</param>
    private sealed record PeerHubConnectionEntry(Uri Uri, HubConnection Connection);
}
