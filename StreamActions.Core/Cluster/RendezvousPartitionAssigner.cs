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

using System.Buffers.Binary;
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
    /// Computes the deterministic weighted owner mapping for every virtual bucket <c>0 .. <paramref name="bucketCount"/> - 1</c>,
    /// smoothly favoring lower-load peers without starving heavily loaded peers.
    /// </summary>
    /// <param name="bucketCount">The total number of virtual buckets.</param>
    /// <param name="activeNodeLoadScores">A mapping from active peer instance identifier to its relative load score.</param>
    /// <returns>A dictionary mapping each virtual bucket identifier to its preferred owner instance identifier.</returns>
    public static IReadOnlyDictionary<int, string> AssignBucketsWeighted(
        int bucketCount,
        IReadOnlyDictionary<string, double> activeNodeLoadScores)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bucketCount, 1);
        ArgumentNullException.ThrowIfNull(activeNodeLoadScores);

        Dictionary<string, double> normalized = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, double> entry in activeNodeLoadScores)
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            string peerId = entry.Key.Trim();
            double sanitizedLoad = double.IsFinite(entry.Value) && entry.Value > 0.0d
                ? entry.Value
                : double.IsPositiveInfinity(entry.Value)
                    ? 1_000_000.0d
                    : 0.0d;
            double weight = 1.0d / (1.0d + sanitizedLoad);
            normalized[peerId] = weight;
        }

        Dictionary<int, string> assignments = new(bucketCount);
        if (normalized.Count == 0)
        {
            return assignments;
        }

        List<string> sortedPeers = [.. normalized.Keys];
        sortedPeers.Sort(StringComparer.Ordinal);

        if (sortedPeers.Count == 1)
        {
            string onlyPeer = sortedPeers[0];
            for (int bucketId = 0; bucketId < bucketCount; bucketId++)
            {
                assignments[bucketId] = onlyPeer;
            }

            return assignments;
        }

        double[] weights = new double[sortedPeers.Count];
        for (int i = 0; i < sortedPeers.Count; i++)
        {
            weights[i] = normalized[sortedPeers[i]];
        }

        Span<byte> hash = stackalloc byte[32];
        for (int bucketId = 0; bucketId < bucketCount; bucketId++)
        {
            string bucketPrefix = string.Create(CultureInfo.InvariantCulture, $"{bucketId}:");
            string bestOwner = sortedPeers[0];
            double bestScore = ComputeWeightedScore(bucketPrefix, bestOwner, weights[0], hash);

            for (int i = 1; i < sortedPeers.Count; i++)
            {
                string candidate = sortedPeers[i];
                double candidateScore = ComputeWeightedScore(bucketPrefix, candidate, weights[i], hash);
                if (candidateScore > bestScore
                    || (candidateScore.Equals(bestScore) && StringComparer.Ordinal.Compare(candidate, bestOwner) < 0))
                {
                    bestOwner = candidate;
                    bestScore = candidateScore;
                }
            }

            assignments[bucketId] = bestOwner;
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
    /// Computes the weighted Rendezvous Hashing score (<c>weight / -ln(u)</c>) from the SHA-256 digest of <paramref name="bucketPrefix"/> and <paramref name="instanceId"/>.
    /// </summary>
    /// <param name="bucketPrefix">Preformatted <c>"{bucketId}:"</c> prefix.</param>
    /// <param name="instanceId">The peer instance identifier.</param>
    /// <param name="weight">The positive capacity weight derived from the peer's load score.</param>
    /// <param name="hashBuffer">A 32-byte scratch buffer receiving the SHA-256 digest.</param>
    /// <returns>The positive finite weighted Rendezvous score.</returns>
    private static double ComputeWeightedScore(string bucketPrefix, string instanceId, double weight, Span<byte> hashBuffer)
    {
        ComputeWeight(bucketPrefix, instanceId, hashBuffer);
        ulong top64 = BinaryPrimitives.ReadUInt64BigEndian(hashBuffer[..8]);
        // Map the top 53 bits strictly into (0, 1) so -ln(u) is always finite and positive.
        double uniform = ((top64 >> 11) + 0.5d) / (1UL << 53);
        return weight / -Math.Log(uniform);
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

