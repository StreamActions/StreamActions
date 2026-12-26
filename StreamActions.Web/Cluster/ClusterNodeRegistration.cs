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

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Client;

namespace StreamActions.Web.Cluster;

/// <summary>
/// Registration metadata sent by a peer node upon connecting or reconnecting to <c>/hubs/cluster-bus</c>.
/// </summary>
/// <param name="InstanceId">The unique instance identifier of the connecting node.</param>
/// <param name="Mode">The operational role of the connecting node.</param>
/// <param name="ShardId">The zero-based shard index assigned to the connecting node.</param>
/// <param name="TotalShards">The total number of shards configured for the node's role pool.</param>
/// <param name="RunsWebFrontend">Whether the connecting node co-hosts the Blazor web frontend and overlay hubs.</param>
/// <param name="OwnedBuckets">Optional dynamic virtual partition bucket identifiers currently owned by this node.</param>
/// <param name="VirtualBucketCount">Total configured virtual partition buckets when dynamic leasing is active (<c>0</c> for static sharding).</param>
/// <param name="IsHubPeer">Whether this connection represents another Hub replica in the HA peer Hub mesh.</param>
public sealed record ClusterNodeRegistration(
    string InstanceId,
    NodeMode Mode,
    int ShardId,
    int TotalShards,
    bool RunsWebFrontend = false,
    IReadOnlyCollection<int>? OwnedBuckets = null,
    int VirtualBucketCount = 0,
    bool IsHubPeer = false);

/// <summary>
/// Allows callers (such as mutual-TLS client certificate providers or in-memory test harnesses)
/// to customize the <see cref="HttpConnectionOptions"/> used by <see cref="SignalREventBus"/>
/// and <see cref="SignalRClusterHubMeshBackplane"/>.
/// </summary>
public interface IClusterHubConnectionConfigurator
{
    /// <summary>
    /// Configures the SignalR <see cref="HttpConnectionOptions"/> prior to establishing the cluster backplane connection.
    /// </summary>
    /// <param name="options">The SignalR HTTP connection options to configure.</param>
    void Configure(HttpConnectionOptions options);

    /// <summary>
    /// Configures the SignalR <see cref="HttpConnectionOptions"/> for a specific peer cluster Hub URL.
    /// </summary>
    /// <param name="peerHubUrl">The normalized absolute peer Hub endpoint URL.</param>
    /// <param name="options">The SignalR HTTP connection options to configure.</param>
    void ConfigureForPeerHub(Uri peerHubUrl, HttpConnectionOptions options) => this.Configure(options);
}

/// <summary>
/// Represents the outcome of validating an incoming cluster backplane HTTP or WebSocket upgrade request.
/// </summary>
/// <param name="IsAuthenticated">Whether the caller satisfied mutual cluster authentication.</param>
/// <param name="FailureStatusCode">The HTTP status code to return when authentication fails.</param>
/// <param name="FailureReason">A non-sensitive diagnostic explanation for authentication failure.</param>
public sealed record ClusterAuthenticationResult(
    bool IsAuthenticated,
    int FailureStatusCode,
    string? FailureReason)
{
    /// <summary>
    /// Creates a successful <see cref="ClusterAuthenticationResult"/>.
    /// </summary>
    /// <returns>An authenticated <see cref="ClusterAuthenticationResult"/>.</returns>
    public static ClusterAuthenticationResult Success() =>
        new(IsAuthenticated: true, StatusCodes.Status200OK, FailureReason: null);

    /// <summary>
    /// Creates a failed <see cref="ClusterAuthenticationResult"/>.
    /// </summary>
    /// <param name="statusCode">The HTTP failure status code (<c>401</c> or <c>403</c>).</param>
    /// <param name="reason">The diagnostic failure reason.</param>
    /// <returns>An unauthenticated <see cref="ClusterAuthenticationResult"/>.</returns>
    public static ClusterAuthenticationResult Failure(int statusCode, string reason) =>
        new(IsAuthenticated: false, statusCode, reason);
}
