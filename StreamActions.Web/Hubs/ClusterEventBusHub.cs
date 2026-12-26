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

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Events;
using StreamActions.Web.Cluster;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Authenticated internal SignalR backplane hub (<c>/hubs/cluster-bus</c>) routing allowlisted
/// <see cref="ClusterEventEnvelope"/> payloads between sharded Source, Sink, Web, and co-hosted nodes.
/// </summary>
[AllowAnonymous]
public sealed partial class ClusterEventBusHub : Hub
{
    /// <summary>
    /// Canonical SignalR endpoint path for the cluster event bus hub.
    /// </summary>
    public const string HubPath = "/hubs/cluster-bus";

    /// <summary>
    /// Client-side SignalR method invoked to deliver a routed <see cref="ClusterEventEnvelope"/>.
    /// </summary>
    public const string ReceiveEnvelopeMethod = "ReceiveEnvelope";

    /// <summary>
    /// Hub-side SignalR method invoked by connected nodes to publish a <see cref="ClusterEventEnvelope"/>.
    /// </summary>
    public const string PublishEnvelopeMethod = nameof(PublishEnvelopeAsync);

    /// <summary>
    /// Hub-side SignalR method invoked by connected nodes to register their topology metadata.
    /// </summary>
    public const string RegisterNodeMethod = nameof(RegisterNodeAsync);

    /// <summary>
    /// Hub-side SignalR method invoked by peer Hubs to relay a <see cref="ClusterEventEnvelope"/> with <c>HopCount &gt;= 1</c>.
    /// </summary>
    public const string RelayFromPeerHubMethod = nameof(RelayFromPeerHubAsync);

    /// <summary>
    /// Registry tracking connected peer nodes and computing shard-aware target connections.
    /// </summary>
    private readonly ClusterNodeRegistry _registry;

    /// <summary>
    /// Validator enforcing mutual cluster secret or trusted client certificate authentication.
    /// </summary>
    private readonly ClusterAuthenticationValidator _authValidator;

    /// <summary>
    /// Optional local <see cref="SignalREventBus"/> for injecting envelopes when the hub is co-hosted on an active node.
    /// </summary>
    private readonly SignalREventBus? _clusterEventBus;

    /// <summary>
    /// Optional local node topology describing the hub host's operational mode and shard assignment.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional Hub-to-Hub mesh backplane relaying local client events to peer Hub replicas.
    /// </summary>
    private readonly IClusterHubBackplane? _hubBackplane;

    /// <summary>
    /// Optional dynamic partition lease coordinator supplying local co-hosted bucket ownership.
    /// </summary>
    private readonly IPartitionLeaseCoordinator? _leaseCoordinator;

    /// <summary>
    /// Logger for peer registration and envelope routing diagnostics.
    /// </summary>
    private readonly ILogger<ClusterEventBusHub> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClusterEventBusHub"/> class.
    /// </summary>
    /// <param name="registry">The cluster node registry.</param>
    /// <param name="authValidator">The cluster authentication validator.</param>
    /// <param name="clusterEventBus">Optional local cluster event bus for co-hosted hub injection.</param>
    /// <param name="nodeTopology">Optional local node topology.</param>
    /// <param name="hubBackplane">Optional Hub-to-Hub mesh backplane.</param>
    /// <param name="leaseCoordinator">Optional dynamic partition lease coordinator.</param>
    /// <param name="logger">Optional logger instance.</param>
    public ClusterEventBusHub(
        ClusterNodeRegistry registry,
        ClusterAuthenticationValidator authValidator,
        SignalREventBus? clusterEventBus = null,
        INodeTopology? nodeTopology = null,
        IClusterHubBackplane? hubBackplane = null,
        IPartitionLeaseCoordinator? leaseCoordinator = null,
        ILogger<ClusterEventBusHub>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(authValidator);

        this._registry = registry;
        this._authValidator = authValidator;
        this._clusterEventBus = clusterEventBus;
        this._nodeTopology = nodeTopology;
        this._hubBackplane = hubBackplane;
        this._leaseCoordinator = leaseCoordinator;
        this._logger = logger ?? NullLogger<ClusterEventBusHub>.Instance;
    }

    /// <inheritdoc/>
    public override async Task OnConnectedAsync()
    {
        HttpContext? httpContext = this.Context.GetHttpContext();
        if (httpContext is not null)
        {
            ClusterAuthenticationResult authResult = this._authValidator.Validate(httpContext);
            if (!authResult.IsAuthenticated)
            {
                LogUnauthorizedConnectionAborted(this._logger, this.Context.ConnectionId, authResult.FailureReason ?? "Unauthorized");
                this.Context.Abort();
                return;
            }
        }

        await base.OnConnectedAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Registers the calling peer node's topology and shard assignment with the cluster registry.
    /// </summary>
    /// <param name="registration">The peer node registration metadata.</param>
    /// <returns>A <see cref="Task"/> completing once registration is recorded.</returns>
    /// <exception cref="HubException">Thrown when <paramref name="registration"/> is missing or invalid.</exception>
    public Task RegisterNodeAsync(ClusterNodeRegistration registration)
    {
        if (registration is null || string.IsNullOrWhiteSpace(registration.InstanceId))
        {
            throw new HubException("Valid cluster node registration metadata is required.");
        }

        this._registry.Register(this.Context.ConnectionId, registration);
        LogPeerRegistered(
            this._logger,
            registration.InstanceId,
            registration.Mode,
            registration.ShardId,
            registration.TotalShards,
            this.Context.ConnectionId);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Validates an allowlisted <see cref="ClusterEventEnvelope"/>, routes it to matching local peer nodes,
    /// injects it into the hub host's local bus when co-hosted on an eligible node, and relays to peer Hubs when <see cref="ClusterEventEnvelope.HopCount"/> is <c>0</c>.
    /// </summary>
    /// <param name="envelope">The wire envelope to validate and route.</param>
    /// <returns>A <see cref="Task"/> completing once targeted peer dispatches, local injection, and peer Hub relay finish.</returns>
    /// <exception cref="HubException">Thrown when <paramref name="envelope"/> fails allowlist validation or deserialization.</exception>
    public async Task PublishEnvelopeAsync(ClusterEventEnvelope envelope)
    {
        ValidateAllowlistedEnvelope(envelope);

        await this.DeliverToLocalPeersAndHostAsync(envelope, this.Context.ConnectionAborted).ConfigureAwait(false);

        if (envelope.HopCount == 0 && this._hubBackplane is not null)
        {
            await this._hubBackplane
                .PublishToPeerHubsAsync(envelope, this.Context.ConnectionAborted)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Receives an allowlisted <see cref="ClusterEventEnvelope"/> relayed from a peer Hub replica
    /// (<see cref="ClusterEventEnvelope.HopCount"/> &gt;= 1) and delivers it only to local connected peers and eligible co-hosted local bus without re-relaying.
    /// </summary>
    /// <param name="envelope">The relayed wire envelope.</param>
    /// <returns>A <see cref="Task"/> completing once local delivery finishes.</returns>
    /// <exception cref="HubException">Thrown when <paramref name="envelope"/> fails validation or has <see cref="ClusterEventEnvelope.HopCount"/> &lt; 1.</exception>
    public async Task RelayFromPeerHubAsync(ClusterEventEnvelope envelope)
    {
        ValidateAllowlistedEnvelope(envelope);
        if (envelope.HopCount < 1)
        {
            throw new HubException("Peer Hub relay envelope must have HopCount >= 1.");
        }

        await this.DeliverToLocalPeersAndHostAsync(envelope, this.Context.ConnectionAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates that <paramref name="envelope"/> is non-null, carries a non-empty origin, and deserializes under the strict allowlist.
    /// </summary>
    /// <param name="envelope">The envelope to validate.</param>
    /// <exception cref="HubException">Thrown when validation fails.</exception>
    private static void ValidateAllowlistedEnvelope(ClusterEventEnvelope? envelope)
    {
        if (envelope is null
            || string.IsNullOrWhiteSpace(envelope.OriginInstanceId)
            || !ClusterEventSerializer.IsAllowedEventType(envelope.EventType)
            || !ClusterEventSerializer.TryDeserialize(envelope, out _))
        {
            throw new HubException("Cluster event envelope is invalid or not registered in the allowlist.");
        }
    }

    /// <summary>
    /// Routes <paramref name="envelope"/> to matching local connected client peers and delivers it to the co-hosted local node if eligible.
    /// </summary>
    /// <param name="envelope">The validated cluster wire envelope.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing once local dispatches finish.</returns>
    private async Task DeliverToLocalPeersAndHostAsync(ClusterEventEnvelope envelope, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> targetConnectionIds = this._registry.GetTargetConnectionIds(envelope, this.Context.ConnectionId);
        if (targetConnectionIds.Count > 0)
        {
            await this.Clients
                .Clients(targetConnectionIds)
                .SendAsync(ReceiveEnvelopeMethod, envelope, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._clusterEventBus is not null
            && this._nodeTopology is not null
            && (this._nodeTopology.Mode != NodeMode.Hub || this._nodeTopology.RunsWebFrontend))
        {
            (IReadOnlyCollection<int>? ownedBuckets, int virtualBucketCount) = SignalREventBus.ResolveDynamicBuckets(
                this._nodeTopology,
                this._leaseCoordinator);

            if (ClusterNodeRegistry.IsNodeEligibleForEnvelope(
                this._nodeTopology.Mode,
                this._nodeTopology.ShardId,
                this._nodeTopology.TotalShards,
                this._nodeTopology.InstanceId,
                envelope,
                this._nodeTopology.RunsWebFrontend,
                ownedBuckets,
                virtualBucketCount))
            {
                _ = await this._clusterEventBus
                    .ReceiveFromClusterAsync(envelope, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (this._registry.TryUnregister(this.Context.ConnectionId, out ClusterNodeRegistration? removed))
        {
            LogPeerDisconnected(this._logger, removed.InstanceId, this.Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs when an unauthenticated connection reaches <see cref="ClusterEventBusHub.OnConnectedAsync"/> and is aborted.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="reason">The authentication failure reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Aborted unauthorized cluster bus connection {ConnectionId}: {Reason}.")]
    private static partial void LogUnauthorizedConnectionAborted(ILogger logger, string connectionId, string reason);

    /// <summary>
    /// Logs peer node registration on the cluster bus hub.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The peer instance identifier.</param>
    /// <param name="mode">The peer node mode.</param>
    /// <param name="shardId">The peer shard index.</param>
    /// <param name="totalShards">The peer total shard count.</param>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Cluster peer '{InstanceId}' registered (Mode={Mode}, Shard={ShardId}/{TotalShards}, ConnectionId={ConnectionId}).")]
    private static partial void LogPeerRegistered(ILogger logger, string instanceId, NodeMode mode, int shardId, int totalShards, string connectionId);

    /// <summary>
    /// Logs peer node disconnection from the cluster bus hub.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceId">The peer instance identifier.</param>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Cluster peer '{InstanceId}' disconnected (ConnectionId={ConnectionId}).")]
    private static partial void LogPeerDisconnected(ILogger logger, string instanceId, string connectionId);
}

/// <summary>
/// Middleware and endpoint mapping extensions for securing and exposing <see cref="ClusterEventBusHub"/> at <c>/hubs/cluster-bus</c>.
/// </summary>
public static class ClusterEventBusEndpointExtensions
{
    /// <summary>
    /// Adds authentication middleware enforcing <see cref="ClusterAuthenticationValidator"/> on all HTTP and WebSocket requests
    /// targeting <see cref="ClusterEventBusHub.HubPath"/>.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The configured <see cref="IApplicationBuilder"/>.</returns>
    public static IApplicationBuilder UseClusterEventBusAuthentication(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(static async (httpContext, next) =>
        {
            if (httpContext.Request.Path.StartsWithSegments(ClusterEventBusHub.HubPath, StringComparison.OrdinalIgnoreCase))
            {
                ClusterAuthenticationValidator validator = httpContext.RequestServices.GetRequiredService<ClusterAuthenticationValidator>();
                ClusterAuthenticationResult authResult = validator.Validate(httpContext);
                if (!authResult.IsAuthenticated)
                {
                    httpContext.Response.StatusCode = authResult.FailureStatusCode;
                    return;
                }
            }

            await next().ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Maps <see cref="ClusterEventBusHub"/> at <see cref="ClusterEventBusHub.HubPath"/> with anonymous cookie bypass
    /// so cluster authentication is handled exclusively by <see cref="ClusterAuthenticationValidator"/>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The <see cref="HubEndpointConventionBuilder"/> for further customization.</returns>
    public static HubEndpointConventionBuilder MapClusterEventBusHub(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapHub<ClusterEventBusHub>(ClusterEventBusHub.HubPath)
            .AllowAnonymous();
    }
}
