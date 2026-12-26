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

using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IClusterLeaseStore"/> for tests and non-database environments.
/// </summary>
public sealed class InMemoryClusterLeaseStore : IClusterLeaseStore
{
    /// <summary>
    /// Synchronization lock ensuring atomic compare-and-swap transitions across nodes and leases.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// Cluster node membership records keyed by instance identifier.
    /// </summary>
    private readonly Dictionary<string, ClusterNodeEntity> _nodes = new(StringComparer.Ordinal);

    /// <summary>
    /// Partition lease records keyed by composite (<c>Role</c>, <c>BucketId</c>).
    /// </summary>
    private readonly Dictionary<(string Role, int BucketId), ClusterPartitionLeaseEntity> _leases = [];

    /// <inheritdoc/>
    public ValueTask UpsertNodeHeartbeatAsync(ClusterNodeEntity node, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.InstanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedInstanceId = node.InstanceId.Trim();
        lock (this._gate)
        {
            if (this._nodes.TryGetValue(normalizedInstanceId, out ClusterNodeEntity? existing))
            {
                existing.Mode = node.Mode;
                existing.RunsWebFrontend = node.RunsWebFrontend;
                existing.HostsClusterHub = node.HostsClusterHub;
                existing.HubPeerUrl = node.HubPeerUrl;
                existing.SoftwareVersion = node.SoftwareVersion;
                existing.IsDraining = node.IsDraining;
                existing.LoadScore = node.LoadScore;
                existing.StartedAtUtc = node.StartedAtUtc;
                existing.LastHeartbeatUtc = node.LastHeartbeatUtc;
            }
            else
            {
                ClusterNodeEntity copy = CloneNode(node);
                copy.InstanceId = normalizedInstanceId;
                this._nodes[normalizedInstanceId] = copy;
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask MarkNodeDrainingAsync(string instanceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedInstanceId = instanceId.Trim();
        lock (this._gate)
        {
            if (this._nodes.TryGetValue(normalizedInstanceId, out ClusterNodeEntity? existing))
            {
                existing.IsDraining = true;
                existing.LastHeartbeatUtc = nowUtc;
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask RemoveNodeAsync(string instanceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedInstanceId = instanceId.Trim();
        lock (this._gate)
        {
            _ = this._nodes.Remove(normalizedInstanceId);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<ClusterNodeEntity>> GetActiveNodesAsync(
        DateTimeOffset activeSinceUtc,
        NodeMode? modeFilter = null,
        bool? hostsClusterHubFilter = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<ClusterNodeEntity> result = [];
        lock (this._gate)
        {
            foreach (ClusterNodeEntity node in this._nodes.Values)
            {
                if (node.LastHeartbeatUtc < activeSinceUtc)
                {
                    continue;
                }

                if (modeFilter.HasValue && node.Mode != modeFilter.Value)
                {
                    continue;
                }

                if (hostsClusterHubFilter.HasValue && node.HostsClusterHub != hostsClusterHubFilter.Value)
                {
                    continue;
                }

                result.Add(CloneNode(node));
            }
        }

        result.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
        return ValueTask.FromResult<IReadOnlyList<ClusterNodeEntity>>(result);
    }

    /// <inheritdoc/>
    public ValueTask EnsurePartitionRowsAsync(
        string role,
        int bucketCount,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentOutOfRangeException.ThrowIfLessThan(bucketCount, 1);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedRole = NormalizeRole(role);
        lock (this._gate)
        {
            for (int bucketId = 0; bucketId < bucketCount; bucketId++)
            {
                (string Role, int BucketId) key = (normalizedRole, bucketId);
                if (!this._leases.ContainsKey(key))
                {
                    this._leases[key] = new ClusterPartitionLeaseEntity
                    {
                        Role = normalizedRole,
                        BucketId = bucketId,
                        OwnerInstanceId = null,
                        FencingToken = 0,
                        IsHandingOff = false,
                        PendingOwnerInstanceId = null,
                        LeaseAcquiredAtUtc = nowUtc,
                        LeaseExpiresAtUtc = nowUtc,
                        UpdatedAtUtc = nowUtc,
                    };
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<ClusterPartitionLeaseEntity>> GetPartitionLeasesAsync(
        string role,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedRole = NormalizeRole(role);
        List<ClusterPartitionLeaseEntity> result = [];
        lock (this._gate)
        {
            foreach (ClusterPartitionLeaseEntity lease in this._leases.Values)
            {
                if (string.Equals(lease.Role, normalizedRole, StringComparison.Ordinal))
                {
                    result.Add(CloneLease(lease));
                }
            }
        }

        result.Sort(static (a, b) => a.BucketId.CompareTo(b.BucketId));
        return ValueTask.FromResult<IReadOnlyList<ClusterPartitionLeaseEntity>>(result);
    }

    /// <inheritdoc/>
    public ValueTask<long?> TryAcquireLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        long expectedFencingToken,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        lock (this._gate)
        {
            if (!this._leases.TryGetValue((normalizedRole, bucketId), out ClusterPartitionLeaseEntity? lease))
            {
                return ValueTask.FromResult<long?>(null);
            }

            if (lease.FencingToken != expectedFencingToken)
            {
                return ValueTask.FromResult<long?>(null);
            }

            bool isAcquirable = lease.OwnerInstanceId is null
                || string.Equals(lease.OwnerInstanceId, normalizedInstanceId, StringComparison.Ordinal)
                || lease.IsHandingOff
                || lease.LeaseExpiresAtUtc <= nowUtc;

            if (!isAcquirable)
            {
                return ValueTask.FromResult<long?>(null);
            }

            long nextFencingToken = expectedFencingToken + 1;
            lease.OwnerInstanceId = normalizedInstanceId;
            lease.FencingToken = nextFencingToken;
            lease.IsHandingOff = false;
            lease.PendingOwnerInstanceId = null;
            lease.LeaseAcquiredAtUtc = nowUtc;
            lease.LeaseExpiresAtUtc = expiresAtUtc;
            lease.UpdatedAtUtc = nowUtc;

            return ValueTask.FromResult<long?>(nextFencingToken);
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> TryRenewLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        lock (this._gate)
        {
            if (!this._leases.TryGetValue((normalizedRole, bucketId), out ClusterPartitionLeaseEntity? lease))
            {
                return ValueTask.FromResult(false);
            }

            if (!string.Equals(lease.OwnerInstanceId, normalizedInstanceId, StringComparison.Ordinal)
                || lease.IsHandingOff)
            {
                return ValueTask.FromResult(false);
            }

            lease.LeaseExpiresAtUtc = expiresAtUtc;
            lease.UpdatedAtUtc = nowUtc;
            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> MarkLeaseHandingOffAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        lock (this._gate)
        {
            if (!this._leases.TryGetValue((normalizedRole, bucketId), out ClusterPartitionLeaseEntity? lease))
            {
                return ValueTask.FromResult(false);
            }

            if (!string.Equals(lease.OwnerInstanceId, normalizedInstanceId, StringComparison.Ordinal))
            {
                return ValueTask.FromResult(false);
            }

            lease.IsHandingOff = true;
            lease.UpdatedAtUtc = nowUtc;
            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public ValueTask ReleaseLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        lock (this._gate)
        {
            if (this._leases.TryGetValue((normalizedRole, bucketId), out ClusterPartitionLeaseEntity? lease)
                && string.Equals(lease.OwnerInstanceId, normalizedInstanceId, StringComparison.Ordinal))
            {
                lease.OwnerInstanceId = null;
                lease.IsHandingOff = false;
                lease.PendingOwnerInstanceId = null;
                lease.FencingToken++;
                lease.LeaseExpiresAtUtc = nowUtc;
                lease.UpdatedAtUtc = nowUtc;
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ReleaseAllLeasesForInstanceAsync(
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedInstanceId = instanceId.Trim();
        lock (this._gate)
        {
            foreach (ClusterPartitionLeaseEntity lease in this._leases.Values)
            {
                if (string.Equals(lease.OwnerInstanceId, normalizedInstanceId, StringComparison.Ordinal))
                {
                    lease.OwnerInstanceId = null;
                    lease.IsHandingOff = false;
                    lease.PendingOwnerInstanceId = null;
                    lease.FencingToken++;
                    lease.LeaseExpiresAtUtc = nowUtc;
                    lease.UpdatedAtUtc = nowUtc;
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Normalizes a cluster role string cleanly across standard <c>source</c>/<c>sink</c> and custom roles.
    /// </summary>
    /// <param name="role">The role string to normalize.</param>
    /// <returns>The normalized role string.</returns>
    private static string NormalizeRole(string role)
    {
        string trimmed = role.Trim();
        return string.Equals(trimmed, "source", StringComparison.OrdinalIgnoreCase)
            ? "source"
            : string.Equals(trimmed, "sink", StringComparison.OrdinalIgnoreCase)
            ? "sink"
            : trimmed.ToUpperInvariant();
    }

    /// <summary>
    /// Creates a detached copy of <paramref name="node"/> so callers cannot mutate internal state.
    /// </summary>
    /// <param name="node">The source node entity.</param>
    /// <returns>A cloned <see cref="ClusterNodeEntity"/> instance.</returns>
    private static ClusterNodeEntity CloneNode(ClusterNodeEntity node) =>
        new()
        {
            InstanceId = node.InstanceId,
            Mode = node.Mode,
            RunsWebFrontend = node.RunsWebFrontend,
            HostsClusterHub = node.HostsClusterHub,
            HubPeerUrl = node.HubPeerUrl,
            SoftwareVersion = node.SoftwareVersion,
            IsDraining = node.IsDraining,
            LoadScore = node.LoadScore,
            StartedAtUtc = node.StartedAtUtc,
            LastHeartbeatUtc = node.LastHeartbeatUtc,
        };

    /// <summary>
    /// Creates a detached copy of <paramref name="lease"/> so callers cannot mutate internal state.
    /// </summary>
    /// <param name="lease">The source partition lease entity.</param>
    /// <returns>A cloned <see cref="ClusterPartitionLeaseEntity"/> instance.</returns>
    private static ClusterPartitionLeaseEntity CloneLease(ClusterPartitionLeaseEntity lease) =>
        new()
        {
            Role = lease.Role,
            BucketId = lease.BucketId,
            OwnerInstanceId = lease.OwnerInstanceId,
            FencingToken = lease.FencingToken,
            IsHandingOff = lease.IsHandingOff,
            PendingOwnerInstanceId = lease.PendingOwnerInstanceId,
            LeaseAcquiredAtUtc = lease.LeaseAcquiredAtUtc,
            LeaseExpiresAtUtc = lease.LeaseExpiresAtUtc,
            UpdatedAtUtc = lease.UpdatedAtUtc,
        };
}
