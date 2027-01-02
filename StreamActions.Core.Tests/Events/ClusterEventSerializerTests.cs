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

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Auth;
using StreamActions.Core.Betting;
using StreamActions.Core.Configuration;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Workspaces;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Tests for <see cref="ClusterEventSerializer"/>, <see cref="DefaultWorkspaceShardRouter.ComputeShardForWorkspace"/>, and <see cref="DefaultNodeTopology"/>.
/// </summary>
public sealed class ClusterEventSerializerTests
{
    #region SerializeAndDeserialize

    [Fact]
    [Trait("Member", "Serialize")]
    public void SerializeAndDeserializeRoundTripsAllAllowlistedEventsWithExpectedRoutingAndWorkspace()
    {
        Guid ws = Guid.Parse("12345678-90ab-cdef-1234-567890abcdef");
        DateTimeOffset now = new(2026, 12, 25, 4, 30, 0, TimeSpan.Zero);
        DateTimeOffset publishedAt = new(2026, 12, 25, 4, 35, 0, TimeSpan.Zero);
        Guid cupId = Guid.NewGuid();

        (object Event, ClusterRoutingTarget ExpectedTarget, Guid? ExpectedWorkspaceId)[] cases =
        [
            (new CacheTagInvalidatedEvent("perm:global", "node-1", now), ClusterRoutingTarget.BroadcastAll, null),
            (
                new ClusterInboundChatMessageEvent(
                    ws,
                    "twitch",
                    "msg-1",
                    "u1",
                    "viewer",
                    "Viewer",
                    ["subscriber"],
                    "ch1",
                    "channel",
                    "hello",
                    now,
                    null,
                    false,
                    true,
                    new Dictionary<string, string> { ["k"] = "v" },
                    "source-0"),
                ClusterRoutingTarget.OwningSinkShard,
                ws),
            (
                new ClusterOutboundChatDispatchEvent(
                    new OutboundChatMessage(ws, "twitch", "ch1", "hi", OutboundChatPriority.CommandReply),
                    "sink-0"),
                ClusterRoutingTarget.OwningSourceShard,
                ws),
            (
                new ClusterOverlayAlertDispatchEvent(ws, "alert", "ding.mp3", "Welcome!", "hook-1", 4.5, 0.8, null, "sink-0"),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (
                new ClusterOverlayVisibilityReportEvent(ws, Guid.NewGuid(), "conn-1", true, true, false, "web-0", now),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (
                new ClusterAnnouncementQueueChangedEvent(ws, "default", "enqueue", "sink-0", now),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (
                new ClusterPartitionRebalanceEvent("sink", "sink_draining", "sink-0", now),
                ClusterRoutingTarget.BroadcastAll,
                null),
            (
                new NormalizedPlatformEvent(ws, "twitch", PlatformEventOrigin.Primary, "ch1", "channel", "m1", "follow", OccurredAtUtc: now),
                ClusterRoutingTarget.OwningSinkShard,
                ws),
            (new AnnouncementQueueUpdatedEvent(ws, now), ClusterRoutingTarget.BroadcastAll, ws),
            (new CommandsInvalidatedEvent(ws), ClusterRoutingTarget.BroadcastAll, ws),
            (new PermissionsInvalidatedEvent(ws), ClusterRoutingTarget.BroadcastAll, ws),
            (
                new ModerationEvent(ws, "delete", "twitch", "ch1", "u1", "baduser", "links", "r1", "delete", null, "spam", false, now),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (
                new OverlayClipTriggerEvent(ws, "twitch", "ch1", "b1", "b", "B", "c1", new Uri("https://clips.twitch.tv/c1"), null, "Clip", 15, now),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (new OverlayControlEvent(ws, Guid.NewGuid(), "show_layer", "layer-1", true, null, false, now), ClusterRoutingTarget.BroadcastAll, ws),
            (
                new OverlayCupUpdatedEvent(
                    ws,
                    cupId,
                    "main-cup",
                    null,
                    null,
                    new CupStateSnapshot(cupId, ws, "main-cup", null, null, 100, 10, CupOverflowBehavior.SpillOver, "glass", null, null, [], now),
                    [],
                    false,
                    false,
                    now),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (
                new OverlayEmoteBurstEvent(
                    ws,
                    null,
                    "twitch",
                    "ch1",
                    "Viewer",
                    [new OverlayEmoteBurstParticle("e1", "Kappa", "twitch", new Uri("https://static-cdn.jtvnw.net/emoticons/v2/25/default/dark/3.0"), false, 48)],
                    OccurredAtUtc: now),
                ClusterRoutingTarget.BroadcastAll,
                ws),
            (new CounterUpdatedEvent(ws, "deaths", CounterScopeMode.Global, string.Empty, 41, 42, now), ClusterRoutingTarget.BroadcastAll, ws),
            (new OverlayGoalBarUpdatedEvent(ws, "charity", 125.50m, 500.00m, "USD", "twitch", false, now), ClusterRoutingTarget.BroadcastAll, ws),
            (new PlatformFollowReceivedEvent(ws, "twitch", "ch1", "u1", "viewer", now), ClusterRoutingTarget.OwningSinkShard, ws),
            (
                new PlatformSuspiciousUserMessageEvent(
                    ws,
                    "twitch",
                    "ch1",
                    "m1",
                    new ChatUser("twitch", "u1", "viewer", "Viewer"),
                    "hi",
                    "restricted",
                    null,
                    now),
                ClusterRoutingTarget.OwningSinkShard,
                ws),
            (new PlatformUserUnbannedEvent(ws, "twitch", "u1", "mod1", true, now), ClusterRoutingTarget.OwningSinkShard, ws),
            (new StreamLifecycleChangedEvent(ws, "twitch", PlatformEventOrigin.Primary, "ch1", true, OccurredAtUtc: now), ClusterRoutingTarget.OwningSinkShard, ws),
            (new ViewerLevelUpEvent(ws, "twitch", "u1", "Viewer", 2, 3, 1500, "VIP", null, now), ClusterRoutingTarget.BroadcastAll, ws),
            (new ChannelPointRedemptionRequestedEvent(ws, "twitch", "ch1", "r1", "rew1", "Hydrate", 100, null, "u1", "viewer", "Viewer", null, now), ClusterRoutingTarget.OwningSinkShard, ws),
            (new InstanceBroadcastUpdatedEvent("Maintenance", InstanceBroadcastSeverity.Warning, now.AddHours(1), now), ClusterRoutingTarget.BroadcastAll, null),
            (new WorkspaceBackupUpdatedEvent(Guid.NewGuid(), BackupArchiveScope.Workspace, ws, WorkspaceBackupJobStatus.Running, 50, "stage.export", null, null, null, now), ClusterRoutingTarget.AllWebNodes, ws),
            (new UserSessionsRevokedEvent(Guid.NewGuid(), Guid.NewGuid()), ClusterRoutingTarget.BroadcastAll, null),
            (new BettingPoolUpdatedEvent(ws, Guid.NewGuid(), "Opened", BettingPoolStatus.Open, BettingPayoutMode.Parimutuel, "Win?", "win", 0, 0, null, [], now), ClusterRoutingTarget.BroadcastAll, ws),
            (new PollUpdatedEvent(ws, Guid.NewGuid(), "Opened", EngagementInstanceStatus.Open, PollResultsVisibility.Live, PollDisplayType.BarChart, true, true, 0, 0, [], now), ClusterRoutingTarget.BroadcastAll, ws),
            (new ViewerQueueUpdatedEvent(ws, Guid.NewGuid(), "Opened", EngagementInstanceStatus.Open, now), ClusterRoutingTarget.BroadcastAll, ws),
            (new RaffleUpdatedEvent(ws, Guid.NewGuid(), "Opened", EngagementInstanceStatus.Open, true, "Prize", "prize", 0, 0, 0, now), ClusterRoutingTarget.BroadcastAll, ws),
            (new RaffleWinnerChatMessageEvent(ws, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Winner", "twitch", "u1", "Winner", "hi!", true, now, now.AddMinutes(1), now), ClusterRoutingTarget.OwningSinkShard, ws),
            (new SongQueueUpdatedEvent(ws, "Requested", null, 1, now), ClusterRoutingTarget.BroadcastAll, ws),
        ];

        _ = cases.Select(static c => c.Event.GetType()).Should().BeEquivalentTo(ClusterEventSerializer.RegisteredEventTypes);

        foreach ((object evt, ClusterRoutingTarget expectedTarget, Guid? expectedWorkspaceId) in cases)
        {
            ClusterEventEnvelope envelope = ClusterEventSerializer.Serialize(evt, "origin-node-1", publishedAt);

            _ = envelope.EventType.Should().Be(evt.GetType().Name);
            _ = envelope.OriginInstanceId.Should().Be("origin-node-1");
            _ = envelope.Target.Should().Be(expectedTarget);
            _ = envelope.WorkspaceId.Should().Be(expectedWorkspaceId);
            _ = envelope.PublishedAtUtc.Should().Be(publishedAt);
            _ = ClusterEventSerializer.IsAllowedEventType(envelope.EventType).Should().BeTrue();
            _ = ClusterEventSerializer.GetRoutingTarget(evt.GetType()).Should().Be(expectedTarget);

            object roundTripped = ClusterEventSerializer.Deserialize(envelope);
            _ = roundTripped.GetType().Should().Be(evt.GetType());
        }
    }

    [Fact]
    [Trait("Member", "Deserialize")]
    public void DeserializeAndSerializeRejectUnknownEventTypes()
    {
        ClusterEventEnvelope unknownEnvelope = new(
            "System.Diagnostics.Process, System.Diagnostics.Process",
            "{}",
            "rogue-node",
            ClusterRoutingTarget.BroadcastAll,
            null,
            DateTimeOffset.UtcNow);

        _ = ClusterEventSerializer.IsAllowedEventType(unknownEnvelope.EventType).Should().BeFalse();
        _ = ClusterEventSerializer.TryDeserialize(unknownEnvelope, out object? deserialized).Should().BeFalse();
        _ = deserialized.Should().BeNull();

        Action deserializeAct = () => ClusterEventSerializer.Deserialize(unknownEnvelope);
        _ = deserializeAct.Should().Throw<ArgumentException>()
            .WithParameterName("envelope");

        UnregisteredEvent unregistered = new("nope");
        _ = ClusterEventSerializer.IsAllowedEventType(typeof(UnregisteredEvent)).Should().BeFalse();
        _ = ClusterEventSerializer.TrySerialize(unregistered, "node-1", DateTimeOffset.UtcNow, out ClusterEventEnvelope? env).Should().BeFalse();
        _ = env.Should().BeNull();

        Action serializeAct = () => ClusterEventSerializer.Serialize(unregistered, "node-1", DateTimeOffset.UtcNow);
        _ = serializeAct.Should().Throw<ArgumentException>()
            .WithParameterName("eventData");
    }

    [Fact]
    [Trait("Member", "PublishToEventBusAsync")]
    public async Task PublishToEventBusAsyncPublishesTypedEventAndIgnoresUnknownTypes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);

        Guid ws = Guid.NewGuid();
        TaskCompletionSource<CommandsInvalidatedEvent> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = bus.Subscribe<CommandsInvalidatedEvent>((evt, cancellationToken) =>
        {
            _ = received.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        ClusterEventEnvelope validEnvelope = ClusterEventSerializer.Serialize(
            new CommandsInvalidatedEvent(ws),
            "sink-1",
            DateTimeOffset.UtcNow);

        bool published = await ClusterEventSerializer.PublishToEventBusAsync(bus, validEnvelope, ct);
        _ = published.Should().BeTrue();

        CommandsInvalidatedEvent delivered = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = delivered.WorkspaceId.Should().Be(ws);

        ClusterEventEnvelope invalidEnvelope = new("UnknownEvent", "{}", "node-x", ClusterRoutingTarget.BroadcastAll, null, DateTimeOffset.UtcNow);
        _ = (await ClusterEventSerializer.PublishToEventBusAsync(bus, invalidEnvelope, ct)).Should().BeFalse();
    }

    #endregion

    #region ComputeShardForWorkspace

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [Trait("Member", "ComputeShardForWorkspace")]
    public void ComputeShardForWorkspaceIsDeterministicAndDistributesAcrossShards(int totalShards)
    {
        HashSet<int> observedShards = [];

        for (int i = 0; i < 64; i++)
        {
            Guid workspaceId = Guid.NewGuid();
            int first = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, totalShards);
            int second = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, totalShards);

            _ = first.Should().Be(second);
            _ = first.Should().BeInRange(0, totalShards - 1);
            _ = observedShards.Add(first);
        }

        _ = observedShards.Count.Should().Be(totalShards);
    }

    #endregion

    #region DefaultNodeTopology

    [Theory]
    [InlineData(NodeMode.AllInOne, false, true, true, true, false)]
    [InlineData(NodeMode.Source, false, true, false, false, false)]
    [InlineData(NodeMode.Sink, true, false, true, false, true)]
    [InlineData(NodeMode.Web, false, false, false, true, false)]
    [InlineData(NodeMode.Hub, false, false, false, false, true)]
    [Trait("Member", "DefaultNodeTopology")]
    public void DefaultNodeTopologyExposesAccurateCapabilityFlagsForAllModes(
        NodeMode mode,
        bool hostClusterHub,
        bool expectedSources,
        bool expectedSinks,
        bool expectedWeb,
        bool expectedHub)
    {
        INodeTopology topology = new DefaultNodeTopology(new NodeBootstrapOptions
        {
            Mode = mode,
            HostClusterHub = hostClusterHub,
        });

        _ = topology.RunsPlatformSources.Should().Be(expectedSources);
        _ = topology.RunsProcessingSinks.Should().Be(expectedSinks);
        _ = topology.RunsWebFrontend.Should().Be(expectedWeb);
        _ = topology.HostsClusterHub.Should().Be(expectedHub);
    }

    [Theory]
    [InlineData(NodeMode.AllInOne, 1, false, true)]
    [InlineData(NodeMode.AllInOne, 1, true, true)]
    [InlineData(NodeMode.Web, 1, false, true)]
    [InlineData(NodeMode.Web, 1, true, true)]
    [InlineData(NodeMode.Hub, 1, false, false)]
    [InlineData(NodeMode.Hub, 1, true, true)]
    [InlineData(NodeMode.Source, 1, false, false)]
    [InlineData(NodeMode.Source, 1, true, true)]
    [InlineData(NodeMode.Source, 2, true, false)]
    [InlineData(NodeMode.Sink, 1, false, false)]
    [InlineData(NodeMode.Sink, 1, true, true)]
    [InlineData(NodeMode.Sink, 2, true, false)]
    [Trait("Member", "DefaultNodeTopology")]
    public void DefaultNodeTopologyRunsWebFrontendHonorsOptInOnlyForAllInOneWebHubAndSingleShardSourceOrSink(
        NodeMode mode,
        int totalShards,
        bool hostWebFrontend,
        bool expectedRunsWebFrontend)
    {
        INodeTopology topology = new DefaultNodeTopology(new NodeBootstrapOptions
        {
            Mode = mode,
            TotalShards = totalShards,
            HostWebFrontend = hostWebFrontend,
        });

        _ = topology.RunsWebFrontend.Should().Be(expectedRunsWebFrontend);
    }

    #endregion

    private sealed record UnregisteredEvent(string Value);
}
