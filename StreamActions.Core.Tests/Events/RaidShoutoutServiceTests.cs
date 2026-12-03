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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Unit tests for <see cref="RaidShoutoutService"/> and <see cref="ShoutoutCommandHandler"/>.
/// </summary>
public sealed class RaidShoutoutServiceTests
{
    #region ExecuteRaidAutoShoutoutAsync

    [Fact]
    [Trait("Member", "ExecuteRaidAutoShoutoutAsync")]
    public async Task ExecuteRaidAutoShoutoutAsyncCombinesChatTemplateNativeShoutoutAndClipOverlayTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubEventSettingsStore settingsStore = new(new WorkspaceEventSettings
        {
            WorkspaceId = workspaceId,
            AutoShoutoutOnRaidEnabled = true,
            TriggerClipOnRaidShoutout = true,
            AutoShoutoutMessageTemplate = "Thanks {target} ({viewers} viewers)! Go watch {url} playing {game {1}}!",
        });
        RecordingChatDispatcher chatDispatcher = new();
        RecordingOverlayDispatcher overlayDispatcher = new();
        StubShoutoutProvider provider = new();
        provider.ChannelSummaries["raider_one"] = new PlatformChannelSummary("t-1", "raider_one", "RaiderOne", "Hollow Knight");
        PlatformClipInfo clip = new(
            "clip-1",
            new Uri("https://clips.twitch.tv/clip-1"),
            new Uri("https://clips.twitch.tv/embed?clip=clip-1"),
            "Epic Boss Fight",
            22.5,
            fakeTime.GetUtcNow());
        provider.Clips["t-1"] = clip;

        List<ICommandTagHandler> handlers = [.. CoreTagRegistryFactory.CreateDefaultHandlers(), new StubGameTagHandler("Hollow Knight")];
        TagRegistry tagRegistry = new(handlers);

        TaskCompletionSource<OverlayClipTriggerEvent> clipEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<OverlayClipTriggerEvent>((evt, _ct) =>
        {
            _ = clipEventTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        RaidShoutoutService service = new(
            providers: [provider],
            tagRegistry: tagRegistry,
            eventSettingsStore: settingsStore,
            outboundChatDispatcher: chatDispatcher,
            eventBus: eventBus,
            overlayAlertDispatcher: overlayDispatcher,
            timeProvider: fakeTime);

        RaidShoutoutExecutionResult result = await service.ExecuteRaidAutoShoutoutAsync(
            new RaidAutoShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "t-1", "raider_one", "RaiderOne", ViewerCount: 42),
            ct);

        OverlayClipTriggerEvent clipEvent = await clipEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = result.ChatDispatched.Should().BeTrue();
        _ = result.RenderedChatMessage.Should().Be("Thanks raider_one (42 viewers)! Go watch https://twitch.tv/raider_one playing Hollow Knight!");
        _ = result.NativeStatus.Should().Be(NativeShoutoutOutcome.Sent);
        _ = result.ClipTriggered.Should().BeTrue();
        _ = result.Clip.Should().Be(clip);
        _ = chatDispatcher.Messages.Should().ContainSingle().Which.Message.Should().Be(result.RenderedChatMessage);
        _ = provider.SentShoutouts.Should().ContainSingle(static s => s.FromBroadcasterId == "host-1" && s.ToBroadcasterId == "t-1");
        _ = clipEvent.ClipId.Should().Be("clip-1");
        _ = clipEvent.TargetBroadcasterId.Should().Be("t-1");
        _ = overlayDispatcher.Alerts.Should().ContainSingle(static a => a.File == "https://clips.twitch.tv/embed?clip=clip-1");
    }

    [Fact]
    [Trait("Member", "ExecuteRaidAutoShoutoutAsync")]
    public async Task ExecuteRaidAutoShoutoutAsyncWhenTriggerClipDisabledSkipsClipLookupAndOverlayTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        StubEventSettingsStore settingsStore = new(new WorkspaceEventSettings
        {
            WorkspaceId = workspaceId,
            TriggerClipOnRaidShoutout = false,
        });
        StubShoutoutProvider provider = new();
        provider.ChannelSummaries["raider"] = new PlatformChannelSummary("t-1", "raider", "Raider", "Chess");
        provider.Clips["t-1"] = new PlatformClipInfo("c-1", new Uri("https://clips.twitch.tv/c-1"), null, "Mate", 10, DateTimeOffset.UtcNow);
        RecordingOverlayDispatcher overlayDispatcher = new();

        RaidShoutoutService service = new(
            providers: [provider],
            eventSettingsStore: settingsStore,
            overlayAlertDispatcher: overlayDispatcher);

        RaidShoutoutExecutionResult result = await service.ExecuteRaidAutoShoutoutAsync(
            new RaidAutoShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "t-1", "raider", "Raider", 10),
            ct);

        _ = result.ClipTriggered.Should().BeFalse();
        _ = provider.ClipLookupCount.Should().Be(0);
        _ = overlayDispatcher.Alerts.Should().BeEmpty();
    }

    #endregion

    #region ProcessQueuedShoutoutsAsync

    [Fact]
    [Trait("Member", "ProcessQueuedShoutoutsAsync")]
    public async Task ProcessQueuedShoutoutsAsyncEnforces2MinuteGlobalCooldownDeduplicationAnd60MinuteTargetCooldown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubShoutoutProvider provider = new();
        provider.ChannelSummaries["alice"] = new PlatformChannelSummary("t-alice", "alice", "Alice", "Art");
        provider.ChannelSummaries["bob"] = new PlatformChannelSummary("t-bob", "bob", "Bob", "Music");
        provider.ChannelSummaries["carol"] = new PlatformChannelSummary("t-carol", "carol", "Carol", "Coding");

        RaidShoutoutService service = new(providers: [provider], timeProvider: fakeTime);

        // 1. First shoutout sends immediately.
        RaidShoutoutExecutionResult r1 = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "@alice"),
            ct);
        _ = r1.NativeStatus.Should().Be(NativeShoutoutOutcome.Sent);

        // 2. Same target within 60 minutes is skipped.
        RaidShoutoutExecutionResult r1Repeat = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "alice"),
            ct);
        _ = r1Repeat.NativeStatus.Should().Be(NativeShoutoutOutcome.SkippedTargetCooldown);

        // 3. Different targets within 2-minute global window are queued in FIFO order and deduplicated.
        RaidShoutoutExecutionResult r2 = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "bob"),
            ct);
        RaidShoutoutExecutionResult r2Dup = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "bob"),
            ct);
        RaidShoutoutExecutionResult r3 = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "carol"),
            ct);

        _ = r2.NativeStatus.Should().Be(NativeShoutoutOutcome.QueuedGlobalCooldown);
        _ = r2Dup.NativeStatus.Should().Be(NativeShoutoutOutcome.DeduplicatedAlreadyQueued);
        _ = r3.NativeStatus.Should().Be(NativeShoutoutOutcome.QueuedGlobalCooldown);
        _ = service.GetQueuedCount(workspaceId, "twitch", "host-1").Should().Be(2);

        // Before 2 minutes elapse, draining sends nothing.
        fakeTime.Advance(TimeSpan.FromSeconds(90));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(0);

        // At +2 minutes, FIFO head (bob) drains; carol waits another 2 minutes.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(1);
        _ = service.GetQueuedCount(workspaceId, "twitch", "host-1").Should().Be(1);
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(0);

        // At +4 minutes, carol drains.
        fakeTime.Advance(TimeSpan.FromMinutes(2));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(1);
        _ = service.GetQueuedCount(workspaceId, "twitch", "host-1").Should().Be(0);
        _ = provider.SentShoutouts.Select(static s => s.ToBroadcasterId).Should().Equal("t-alice", "t-bob", "t-carol");

        // After 60 minutes from alice's original shoutout, alice is eligible again.
        fakeTime.Advance(TimeSpan.FromMinutes(57));
        RaidShoutoutExecutionResult r1After60 = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "alice"),
            ct);
        _ = r1After60.NativeStatus.Should().Be(NativeShoutoutOutcome.Sent);
    }

    [Fact]
    [Trait("Member", "ProcessQueuedShoutoutsAsync")]
    public async Task ProcessQueuedShoutoutsAsyncWhenProviderRateLimitedRequeuesRespectingRetryAfterSeconds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubShoutoutProvider provider = new()
        {
            NextResultOverride = new ShoutoutSendResult(Succeeded: false, IsRateLimited: true, RetryAfterSeconds: 45, ErrorMessage: "429"),
        };
        provider.ChannelSummaries["alice"] = new PlatformChannelSummary("t-alice", "alice", "Alice");

        RaidShoutoutService service = new(providers: [provider], timeProvider: fakeTime);

        RaidShoutoutExecutionResult initial = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "twitch", "host-1", "streamer", "alice"),
            ct);

        _ = initial.NativeStatus.Should().Be(NativeShoutoutOutcome.RequeuedRateLimited);
        _ = service.GetQueuedCount(workspaceId, "twitch", "host-1").Should().Be(1);

        // Still inside 45s RetryAfter window -> should not retry yet.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(0);

        // Clear override and advance past RetryAfter -> queued item drains.
        provider.NextResultOverride = null;
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(1);
        _ = service.GetQueuedCount(workspaceId, "twitch", "host-1").Should().Be(0);
        _ = provider.SentShoutouts.Should().HaveCount(2);
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ShoutoutCommandHandlerSupportsSoShoutoutBotSoAndEnforcesModeratorPermission()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        StubShoutoutProvider provider = new();
        provider.ChannelSummaries["friend"] = new PlatformChannelSummary("t-friend", "friend", "Friend", "Indie");
        RaidShoutoutService shoutoutService = new(
            providers: [provider],
            tagRegistry: rig.TagRegistry,
            outboundChatDispatcher: rig.OutboundDispatcher,
            timeProvider: rig.TimeProvider);

        ShoutoutCommandHandler handler = new(shoutoutService, rig.WorkspaceStore, rig.Localizer);
        rig.BuiltInRegistry.Register(handler);
        rig.PermissionStore.Grants.Add(new StreamActions.Core.Entities.Permissions.PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.ModeratorGroupId,
            PermissionKey = BuiltInPermissionKeys.ActionTriggerAlert,
            State = PermissionState.Allow,
        });

        // Regular viewer is denied by default moderator permission.
        CommandDispatchResult viewerResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("so", ["friend"], designations: PlatformUserDesignations.None, userId: "u-viewer", username: "viewer"),
            ct);
        _ = viewerResult.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Moderator invokes !so, !shoutout, and !bot so.
        CommandDispatchResult modSo = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("so", ["friend"], designations: PlatformUserDesignations.Moderator, userId: "u-mod", username: "mod"),
            ct);
        CommandDispatchResult modAlias = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("shoutout", ["friend"], designations: PlatformUserDesignations.Moderator, userId: "u-mod", username: "mod"),
            ct);
        CommandDispatchResult modBotSub = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("bot", ["so", "friend"], "so friend", designations: PlatformUserDesignations.Moderator, userId: "u-mod", username: "mod"),
            ct);

        _ = modSo.Executed.Should().BeTrue();
        _ = modAlias.Executed.Should().BeTrue();
        _ = modBotSub.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Should().HaveCount(3);
        _ = provider.SentShoutouts.Should().ContainSingle(static s => s.ToBroadcasterId == "t-friend");
    }

    #endregion

    private sealed class StubGameTagHandler(string gameName) : ICommandTagHandler
    {
        public string TagName => "game";

        public ValueTask<TagResult> EvaluateAsync(
            ITagEvaluationContext context,
            IReadOnlyList<TemplateNode> unevaluatedArgs,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(TagResult.Complete(gameName));
    }

    private sealed class StubEventSettingsStore(WorkspaceEventSettings settings) : IWorkspaceEventSettingsStore
    {
        public ValueTask<WorkspaceEventSettings> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        public ValueTask<WorkspaceEventSettings> UpsertAsync(WorkspaceEventSettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);
    }

    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        public ConcurrentQueue<OutboundChatMessage> Messages { get; } = new();

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingOverlayDispatcher : IOverlayAlertDispatcher
    {
        public List<(Guid WorkspaceId, string File, double DurationSeconds, string? Message)> Alerts { get; } = [];

        public ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default)
        {
            this.Alerts.Add((workspaceId, file, durationSeconds, message));
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5, string? css = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class StubShoutoutProvider : IRaidShoutoutPlatformProvider
    {
        public string PlatformId => "twitch";
        public Dictionary<string, PlatformChannelSummary> ChannelSummaries { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, PlatformClipInfo> Clips { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(Guid WorkspaceId, string FromBroadcasterId, string ToBroadcasterId)> SentShoutouts { get; } = [];
        public ShoutoutSendResult? NextResultOverride { get; set; }
        public int ClipLookupCount { get; private set; }

        public ValueTask<ShoutoutSendResult> SendNativeShoutoutAsync(
            Guid workspaceId,
            string fromBroadcasterId,
            string toBroadcasterId,
            CancellationToken cancellationToken = default)
        {
            this.SentShoutouts.Add((workspaceId, fromBroadcasterId, toBroadcasterId));
            return ValueTask.FromResult(this.NextResultOverride ?? new ShoutoutSendResult(Succeeded: true));
        }

        public ValueTask<PlatformClipInfo?> GetRandomRecentClipAsync(
            Guid workspaceId,
            string broadcasterId,
            CancellationToken cancellationToken = default)
        {
            this.ClipLookupCount++;
            return ValueTask.FromResult(this.Clips.GetValueOrDefault(broadcasterId));
        }

        public ValueTask<PlatformChannelSummary?> GetChannelSummaryAsync(
            Guid workspaceId,
            string broadcasterLoginOrId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ChannelSummaries.GetValueOrDefault(broadcasterLoginOrId));
    }
}
