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

using FluentAssertions;
using StreamActions.Core.Cluster;
using Xunit;

namespace StreamActions.Core.Tests.Cluster;

/// <summary>
/// Unit tests for <see cref="RendezvousPartitionAssigner"/>.
/// </summary>
public sealed class RendezvousPartitionAssignerTests
{
    #region SelectOwner
    [Fact]
    [Trait("Member", "SelectOwner")]
    public void SelectOwnerWithEmptyOrWhitespacePeersReturnsNull()
    {
        string? owner = RendezvousPartitionAssigner.SelectOwner(0, ["", "   "]);
        _ = owner.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "SelectOwner")]
    public void SelectOwnerOrderIndependentAndDeterministicReturnsSameOwner()
    {
        string[] orderA = ["sink-1", "sink-2", "sink-3"];
        string[] orderB = ["sink-3", "sink-1", "sink-2", "sink-1"];

        for (int bucket = 0; bucket < 64; bucket++)
        {
            string? a = RendezvousPartitionAssigner.SelectOwner(bucket, orderA);
            string? b = RendezvousPartitionAssigner.SelectOwner(bucket, orderB);
            _ = a.Should().NotBeNull();
            _ = a.Should().Be(b);
        }
    }
    #endregion

    #region AssignBuckets
    [Fact]
    [Trait("Member", "AssignBuckets")]
    public void AssignBucketsWithThreeNodesDistributesEvenlyAcross256Buckets()
    {
        string[] nodes = ["sink-a", "sink-b", "sink-c"];
        IReadOnlyDictionary<int, string> assignments = RendezvousPartitionAssigner.AssignBuckets(256, nodes);

        _ = assignments.Should().HaveCount(256);
        Dictionary<string, int> counts = nodes.ToDictionary(static n => n, static _ => 0, StringComparer.Ordinal);
        foreach (string owner in assignments.Values)
        {
            counts[owner]++;
        }

        // Expected ~85.3 buckets per node; allow statistical variance while guaranteeing balanced spread.
        foreach (int count in counts.Values)
        {
            _ = count.Should().BeInRange(55, 115);
        }
    }

    [Fact]
    [Trait("Member", "AssignBuckets")]
    public void AssignBucketsScaleUpThreeToFourNodesMovesMinimalKeysAndZeroBetweenExistingNodes()
    {
        string[] threeNodes = ["sink-0", "sink-1", "sink-2"];
        string[] fourNodes = ["sink-0", "sink-1", "sink-2", "sink-3"];

        IReadOnlyDictionary<int, string> before = RendezvousPartitionAssigner.AssignBuckets(256, threeNodes);
        IReadOnlyDictionary<int, string> after = RendezvousPartitionAssigner.AssignBuckets(256, fourNodes);

        int movedToNewNode = 0;
        int movedBetweenExistingNodes = 0;
        for (int bucket = 0; bucket < 256; bucket++)
        {
            string previousOwner = before[bucket];
            string nextOwner = after[bucket];
            if (!string.Equals(previousOwner, nextOwner, StringComparison.Ordinal))
            {
                if (string.Equals(nextOwner, "sink-3", StringComparison.Ordinal))
                {
                    movedToNewNode++;
                }
                else
                {
                    movedBetweenExistingNodes++;
                }
            }
        }

        _ = movedBetweenExistingNodes.Should().Be(0);
        // Expected ~25% (64 of 256) buckets move to the 4th node.
        _ = movedToNewNode.Should().BeInRange(40, 90);
    }

    [Fact]
    [Trait("Member", "AssignBuckets")]
    public void AssignBucketsScaleDownFourToTwoNodesRedistributesEvenlyWithoutMovingSurvivingBuckets()
    {
        string[] fourNodes = ["sink-0", "sink-1", "sink-2", "sink-3"];
        string[] twoNodes = ["sink-0", "sink-1"];

        IReadOnlyDictionary<int, string> before = RendezvousPartitionAssigner.AssignBuckets(256, fourNodes);
        IReadOnlyDictionary<int, string> after = RendezvousPartitionAssigner.AssignBuckets(256, twoNodes);

        for (int bucket = 0; bucket < 256; bucket++)
        {
            _ = before[bucket] is "sink-0" or "sink-1"
                ? after[bucket].Should().Be(before[bucket])
                : after[bucket].Should().BeOneOf("sink-0", "sink-1");
        }

        int sink0Count = after.Values.Count(static o => o == "sink-0");
        int sink1Count = after.Values.Count(static o => o == "sink-1");
        _ = (sink0Count + sink1Count).Should().Be(256);
        _ = sink0Count.Should().BeInRange(96, 160);
        _ = sink1Count.Should().BeInRange(96, 160);
    }
    #endregion

    #region AssignBucketsWeighted
    [Fact]
    [Trait("Member", "AssignBucketsWeighted")]
    public void AssignBucketsWeightedWithHeavilyLoadedPeerSmoothlyReducesAssignedBucketsAndRemainsDeterministic()
    {
        Dictionary<string, double> scoresA = new(StringComparer.Ordinal)
        {
            ["source-light"] = 0.0d,
            ["source-heavy"] = 3.0d,
            ["  "] = 10.0d,
        };
        Dictionary<string, double> scoresB = new(StringComparer.Ordinal)
        {
            ["source-heavy"] = 3.0d,
            ["source-light"] = -1.0d,
        };

        IReadOnlyDictionary<int, string> first = RendezvousPartitionAssigner.AssignBucketsWeighted(512, scoresA);
        IReadOnlyDictionary<int, string> second = RendezvousPartitionAssigner.AssignBucketsWeighted(512, scoresB);

        _ = first.Should().Equal(second);

        int lightCount = first.Values.Count(static o => o == "source-light");
        int heavyCount = first.Values.Count(static o => o == "source-heavy");

        _ = (lightCount + heavyCount).Should().Be(512);
        // Expected split is ~80% light (weight 1.0) vs ~20% heavy (weight 0.25).
        _ = lightCount.Should().BeGreaterThan(heavyCount);
        _ = heavyCount.Should().BeInRange(60, 150);
    }

    [Fact]
    [Trait("Member", "AssignBucketsWeighted")]
    public void AssignBucketsWeightedWithEmptyScoresReturnsEmptyDictionary()
    {
        IReadOnlyDictionary<int, string> assignments = RendezvousPartitionAssigner.AssignBucketsWeighted(
            16,
            new Dictionary<string, double>(StringComparer.Ordinal));

        _ = assignments.Should().BeEmpty();
    }
    #endregion
}

