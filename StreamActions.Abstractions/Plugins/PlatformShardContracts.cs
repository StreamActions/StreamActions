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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Identifies the event transport mechanism used by a platform-managed shard lease.
/// </summary>
public enum PlatformShardTransportKind
{
    /// <summary>
    /// Persistent outbound WebSocket shard transport.
    /// </summary>
    WebSocket = 0,

    /// <summary>
    /// Inbound HTTP webhook event delivery transport.
    /// </summary>
    Webhook = 1,
}

/// <summary>
/// Describes an active source node participating in platform-managed shard coordination.
/// </summary>
/// <param name="InstanceId">The unique instance identifier of the source node.</param>
/// <param name="IsDraining">Whether the source node is currently draining and should not receive new shard assignments.</param>
/// <param name="LoadScore">The node's reported relative load score used for shard placement.</param>
/// <param name="LastHeartbeatUtc">The UTC timestamp of the node's most recent heartbeat.</param>
public sealed record ActiveSourceNodeInfo(
    string InstanceId,
    bool IsDraining,
    double LoadScore,
    DateTimeOffset LastHeartbeatUtc);

/// <summary>
/// Represents a persisted lease record for a single platform-managed shard slot.
/// </summary>
/// <param name="PlatformId">The normalized platform identifier owning the shard.</param>
/// <param name="ScopeKey">The coordination scope key partitioning shard slots for the platform.</param>
/// <param name="ExternalCoordinatorId">The optional external coordinator or conduit identifier associated with the shard scope.</param>
/// <param name="ShardIndex">The zero-based shard index within the scope.</param>
/// <param name="OwnerInstanceId">The instance identifier currently owning the shard lease, or <see langword="null"/> if unowned.</param>
/// <param name="FencingToken">The monotonically increasing fencing token protecting compare-and-swap transitions.</param>
/// <param name="TransportKind">The transport mechanism used by the shard.</param>
/// <param name="ShardStatus">The optional provider-reported status string for the shard.</param>
/// <param name="IsHandingOff">Whether the current owner has marked the shard for graceful handoff to another source node.</param>
/// <param name="PendingOwnerInstanceId">The optional target source node instance identifier expected to claim the shard during handoff.</param>
/// <param name="LeaseAcquiredAtUtc">The UTC timestamp when the current lease was acquired.</param>
/// <param name="LeaseExpiresAtUtc">The UTC timestamp when the current lease expires unless renewed.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the lease record was last updated.</param>
public sealed record PlatformShardLease(
    string PlatformId,
    string ScopeKey,
    string? ExternalCoordinatorId,
    int ShardIndex,
    string? OwnerInstanceId,
    long FencingToken,
    PlatformShardTransportKind TransportKind,
    string? ShardStatus,
    bool IsHandingOff,
    string? PendingOwnerInstanceId,
    DateTimeOffset LeaseAcquiredAtUtc,
    DateTimeOffset LeaseExpiresAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Provides cluster topology and configuration context for a platform-managed shard reconciliation pass.
/// </summary>
/// <param name="CurrentInstanceId">The unique instance identifier of the local source node.</param>
/// <param name="IsSourceLeader">Whether the local source node currently holds source leadership for shard slot management.</param>
/// <param name="IsCurrentNodeDraining">Whether the local source node is currently draining.</param>
/// <param name="ActiveSourceNodes">The active source nodes observed in the cluster.</param>
/// <param name="WorkspaceThreshold">The workspace threshold guiding shard scaling or transport selection.</param>
/// <param name="PublicWebhookBaseUrl">The optional externally reachable base URL used for webhook transport callbacks.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "PublicWebhookBaseUrl is configured and passed as a raw nullable base URL string before transport endpoint composition.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "PublicWebhookBaseUrl is configured and passed as a raw nullable base URL string before transport endpoint composition.")]
public sealed record PlatformShardReconcileContext(
    string CurrentInstanceId,
    bool IsSourceLeader,
    bool IsCurrentNodeDraining,
    IReadOnlyList<ActiveSourceNodeInfo> ActiveSourceNodes,
    int WorkspaceThreshold,
    string? PublicWebhookBaseUrl);

/// <summary>
/// Represents persisted coordinator and scaling state for a platform-managed conduit or multi-shard subscription scope.
/// </summary>
/// <param name="PlatformId">The normalized lowercase platform identifier owning this coordinator scope.</param>
/// <param name="ScopeKey">The coordination scope key partitioning coordinator state within <paramref name="PlatformId"/>.</param>
/// <param name="ConduitId">The optional external platform conduit or coordinator identifier.</param>
/// <param name="DesiredShardCount">The desired number of active shards for this scope.</param>
/// <param name="ActiveShardCount">The currently active number of shards registered for this scope.</param>
/// <param name="PreferredTransportKind">The preferred event transport mechanism for shards within this scope.</param>
/// <param name="WebhookSecret">The optional webhook signing secret for this scope; database-backed stores encrypt this value at rest.</param>
/// <param name="ScaleDownCandidateSinceUtc">The optional UTC timestamp indicating when this scope first became eligible to scale down.</param>
/// <param name="CreatedAtUtc">The UTC timestamp when this coordinator state record was created.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when this coordinator state record was last updated.</param>
public sealed record PlatformConduitState(
    string PlatformId,
    string ScopeKey,
    string? ConduitId,
    int DesiredShardCount,
    int ActiveShardCount,
    PlatformShardTransportKind PreferredTransportKind,
    string? WebhookSecret,
    DateTimeOffset? ScaleDownCandidateSinceUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Persists platform-managed conduit or multi-shard coordinator state across cluster nodes.
/// </summary>
/// <remarks>
/// <para>
/// Database-backed implementations encrypt <see cref="PlatformConduitState.WebhookSecret"/> at rest using ASP.NET Core Data Protection and return the unprotected value on read.
/// </para>
/// </remarks>
public interface IPlatformConduitStateStore
{
    /// <summary>
    /// Retrieves the coordinator state for the specified <paramref name="platformId"/> and <paramref name="scopeKey"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="PlatformConduitState"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<PlatformConduitState?> GetAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the coordinator state matching the specified <paramref name="platformId"/> and external <paramref name="conduitId"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="conduitId">The external conduit or coordinator identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="PlatformConduitState"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<PlatformConduitState?> GetByConduitIdAsync(
        string platformId,
        string conduitId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all coordinator state records for the specified <paramref name="platformId"/> ordered by <see cref="PlatformConduitState.ScopeKey"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of coordinator state records.</returns>
    ValueTask<IReadOnlyList<PlatformConduitState>> GetAllForPlatformAsync(
        string platformId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a coordinator state record keyed by <see cref="PlatformConduitState.PlatformId"/> and <see cref="PlatformConduitState.ScopeKey"/>.
    /// </summary>
    /// <param name="state">The coordinator state record to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpsertAsync(
        PlatformConduitState state,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the coordinator state record for the specified <paramref name="platformId"/> and <paramref name="scopeKey"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask DeleteAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Captures a read-only snapshot of instance-level platform sharding and webhook settings.
/// </summary>
/// <param name="PublicWebhookBaseUrl">The optional externally reachable base URL used for platform webhook callbacks.</param>
/// <param name="WorkspaceThreshold">The workspace count threshold guiding platform-managed shard scaling decisions.</param>
/// <param name="TwitchEventSubTransportMode">The configured transport selection mode for Twitch EventSub.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "PublicWebhookBaseUrl is configured and passed as a raw nullable base URL string before transport endpoint composition.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "PublicWebhookBaseUrl is configured and passed as a raw nullable base URL string before transport endpoint composition.")]
public sealed record PlatformShardingSettings(
    string? PublicWebhookBaseUrl,
    int WorkspaceThreshold,
    string TwitchEventSubTransportMode);

/// <summary>
/// Provides read-only platform sharding and webhook settings and hot-reload notifications to platform plugins.
/// </summary>
public interface IPlatformShardingSettingsProvider
{
    /// <summary>
    /// Occurs when platform sharding or webhook settings change at runtime.
    /// </summary>
    event EventHandler? SettingsChanged;

    /// <summary>
    /// Retrieves the current platform sharding and webhook settings snapshot.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The current <see cref="PlatformShardingSettings"/> snapshot.</returns>
    ValueTask<PlatformShardingSettings> GetSettingsAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Coordinates persisted platform-managed shard leases and active source node discovery without exposing raw clock or lease-duration details to plugins.
/// </summary>
/// <remarks>
/// <para>
/// Implementations resolve the local node's instance identifier, <see cref="TimeProvider"/>, and lease duration internally so platform plugins never compute raw lease timestamps.
/// </para>
/// </remarks>
public interface IPlatformShardLeaseStore
{
    /// <summary>
    /// Returns all active source nodes currently registered in the cluster.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of active source node snapshots.</returns>
    ValueTask<IReadOnlyList<ActiveSourceNodeInfo>> GetActiveSourceNodesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether the local source node is currently elected as the source leader.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the local node is the source leader; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> IsSourceLeaderAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns all shard lease records for the specified <paramref name="platformId"/> and <paramref name="scopeKey"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of shard lease records.</returns>
    ValueTask<IReadOnlyList<PlatformShardLease>> GetShardLeasesAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently ensures shard lease rows exist for indices <c>0</c> through <paramref name="desiredShardCount"/> minus one, updating the external coordinator identifier when <paramref name="externalCoordinatorId"/> is non-<see langword="null"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="externalCoordinatorId">The optional external coordinator identifier to associate with the shard scope.</param>
    /// <param name="desiredShardCount">The desired total number of shard slots.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask EnsureShardSlotsAsync(
        string platformId,
        string scopeKey,
        string? externalCoordinatorId,
        int desiredShardCount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes unowned shard lease rows whose <see cref="PlatformShardLease.OwnerInstanceId"/> is <see langword="null"/> and whose <see cref="PlatformShardLease.ShardIndex"/> is greater than or equal to <paramref name="targetShardCount"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="targetShardCount">The target shard count above or equal to which unowned slots are deleted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of deleted shard lease rows.</returns>
    ValueTask<int> PruneReleasedShardSlotsAboveAsync(
        string platformId,
        string scopeKey,
        int targetShardCount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically attempts to acquire the specified shard lease using compare-and-swap on <paramref name="expectedFencingToken"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="expectedFencingToken">The expected current fencing token for compare-and-swap validation.</param>
    /// <param name="transportKind">The transport mechanism used by the acquiring shard.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The new monotonically incremented fencing token on success, or <see langword="null"/> if the lease could not be acquired.</returns>
    ValueTask<long?> TryAcquireShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        long expectedFencingToken,
        PlatformShardTransportKind transportKind,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Renews an active shard lease held by the local source node with the specified <paramref name="fencingToken"/>.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="fencingToken">The fencing token currently held by the local node.</param>
    /// <param name="shardStatus">An optional provider-reported shard status update.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the lease was renewed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> TryRenewShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        long fencingToken,
        string? shardStatus = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a shard lease currently owned by the local source node as gracefully handing off.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="pendingOwnerInstanceId">The optional target source node instance identifier expected to claim the shard.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the shard lease was marked as handing off; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> MarkShardHandingOffAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        string? pendingOwnerInstanceId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases a single shard lease currently owned by the local source node.
    /// </summary>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="scopeKey">The coordination scope key.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask ReleaseShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases all shard leases currently owned by the local source node.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask ReleaseAllOwnedShardLeasesAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Represents a platform plugin that participates in opt-in platform-managed shard reconciliation and graceful node drain.
/// </summary>
public interface IPlatformShardParticipant
{
    /// <summary>
    /// Gets the normalized platform identifier handled by this participant.
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Gets a value indicating whether this participant supports dynamic runtime scaling of its shard count.
    /// </summary>
    bool SupportsDynamicShardScaling { get; }

    /// <summary>
    /// Reconciles owned shards and coordinator state using the supplied cluster <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The cluster topology and reconciliation context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reconciliation operation.</returns>
    ValueTask ReconcileShardsAsync(
        PlatformShardReconcileContext context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Prepares the participant for graceful node shutdown by initiating handoff or releasing owned shards.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous drain preparation operation.</returns>
    ValueTask PrepareForDrainAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the participant's current relative load score for shard placement decisions.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A relative load score, defaulting to <c>0.0</c>.</returns>
    ValueTask<double> GetCurrentLoadScoreAsync(
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(0.0d);
}
