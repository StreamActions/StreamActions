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

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Deterministic Highest Random Weight (Rendezvous Hashing) assigner mapping virtual buckets to active cluster nodes.
/// </summary>
public static class RendezvousPartitionAssigner
{
    /// <summary>
    /// Selects the deterministic preferred owner instance identifier for <paramref name="bucketId"/> among <paramref name="activeInstanceIds"/>.
    /// </summary>
    /// <param name="bucketId">The zero-based virtual bucket identifier.</param>
    /// <param name="activeInstanceIds">The collection of active non-draining peer instance identifiers.</param>
    /// <returns>The winning instance identifier, or <see langword="null"/> if <paramref name="activeInstanceIds"/> has no non-empty entries.</returns>
    public static string? SelectOwner(int bucketId, IEnumerable<string> activeInstanceIds)
    {
        ArgumentNullException.ThrowIfNull(activeInstanceIds);

        List<string> sortedPeers = NormalizeAndSortPeers(activeInstanceIds);
        return sortedPeers.Count == 0
            ? null
            : SelectOwnerFromSortedPeers(bucketId, sortedPeers);
    }

    /// <summary>
    /// Computes the deterministic owner mapping for every virtual bucket <c>0 .. <paramref name="bucketCount"/> - 1</c>.
    /// </summary>
    /// <param name="bucketCount">The total number of virtual buckets.</param>
    /// <param name="activeInstanceIds">The collection of active non-draining peer instance identifiers.</param>
    /// <returns>A dictionary mapping each virtual bucket identifier to its preferred owner instance identifier.</returns>
    public static IReadOnlyDictionary<int, string> AssignBuckets(
        int bucketCount,
        IEnumerable<string> activeInstanceIds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bucketCount, 1);
        ArgumentNullException.ThrowIfNull(activeInstanceIds);

        List<string> sortedPeers = NormalizeAndSortPeers(activeInstanceIds);
        Dictionary<int, string> assignments = new(bucketCount);
        if (sortedPeers.Count == 0)
        {
            return assignments;
        }

        for (int bucketId = 0; bucketId < bucketCount; bucketId++)
        {
            assignments[bucketId] = SelectOwnerFromSortedPeers(bucketId, sortedPeers);
        }

        return assignments;
    }

    /// <summary>
    /// Selects the winning owner from an already sorted, deduplicated peer list using <c>SHA-256(bucketId + ":" + instanceId)</c>.
    /// </summary>
    /// <param name="bucketId">The zero-based virtual bucket identifier.</param>
    /// <param name="sortedPeers">Sorted, non-empty, distinct peer instance identifiers.</param>
    /// <returns>The instance identifier with the highest SHA-256 weight.</returns>
    internal static string SelectOwnerFromSortedPeers(int bucketId, IReadOnlyList<string> sortedPeers)
    {
        if (sortedPeers.Count == 1)
        {
            return sortedPeers[0];
        }

        string bucketPrefix = string.Create(CultureInfo.InvariantCulture, $"{bucketId}:");
        string bestOwner = sortedPeers[0];
        Span<byte> bestHash = stackalloc byte[32];
        Span<byte> candidateHash = stackalloc byte[32];

        ComputeWeight(bucketPrefix, bestOwner, bestHash);

        for (int i = 1; i < sortedPeers.Count; i++)
        {
            string candidate = sortedPeers[i];
            ComputeWeight(bucketPrefix, candidate, candidateHash);

            int comparison = candidateHash.SequenceCompareTo(bestHash);
            if (comparison > 0 || (comparison == 0 && StringComparer.Ordinal.Compare(candidate, bestOwner) < 0))
            {
                bestOwner = candidate;
                candidateHash.CopyTo(bestHash);
            }
        }

        return bestOwner;
    }

    /// <summary>
    /// Normalizes, deduplicates, and sorts active peer instance identifiers using ordinal comparison.
    /// </summary>
    /// <param name="activeInstanceIds">The raw active peer instance identifiers.</param>
    /// <returns>A sorted list of distinct non-empty instance identifiers.</returns>
    internal static List<string> NormalizeAndSortPeers(IEnumerable<string> activeInstanceIds)
    {
        HashSet<string> unique = new(StringComparer.Ordinal);
        foreach (string? raw in activeInstanceIds)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                _ = unique.Add(raw.Trim());
            }
        }

        List<string> sorted = [.. unique];
        sorted.Sort(StringComparer.Ordinal);
        return sorted;
    }

    /// <summary>
    /// Computes the 256-bit SHA-256 weight for <paramref name="bucketPrefix"/> concatenated with <paramref name="instanceId"/>.
    /// </summary>
    /// <param name="bucketPrefix">Preformatted <c>"{bucketId}:"</c> prefix.</param>
    /// <param name="instanceId">The peer instance identifier.</param>
    /// <param name="destination">The 32-byte destination span for the hash digest.</param>
    private static void ComputeWeight(string bucketPrefix, string instanceId, Span<byte> destination)
    {
        int maxByteCount = Encoding.UTF8.GetMaxByteCount(bucketPrefix.Length + instanceId.Length);
        byte[]? rented = maxByteCount > 512 ? new byte[maxByteCount] : null;
        Span<byte> utf8Buffer = rented is not null ? rented : stackalloc byte[maxByteCount];

        int prefixBytes = Encoding.UTF8.GetBytes(bucketPrefix, utf8Buffer);
        int idBytes = Encoding.UTF8.GetBytes(instanceId, utf8Buffer[prefixBytes..]);
        _ = SHA256.HashData(utf8Buffer[..(prefixBytes + idBytes)], destination);
    }
}

