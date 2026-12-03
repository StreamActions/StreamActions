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
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;
using StreamActions.Core.Templates.Handlers;
using StreamActions.Core.Tests.Commands;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Unit tests for <see cref="StreamSessionTracker"/>, <see cref="LurkCommandHandler"/>,
/// <see cref="UnlurkCommandHandler"/>, and lurk filtering in <see cref="RandomChatterTagHandler"/>.
/// </summary>
public sealed class StreamSessionTrackerTests
{
    #region TryRecordFirstChatOfStream

    [Fact]
    [Trait("Member", "TryRecordFirstChatOfStream")]
    public async Task TryRecordFirstChatOfStreamResetsAcrossOfflineAndNewOnlineTransitions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using StreamSessionTracker tracker = new(fakeTime, eventBus);
        Guid workspaceId = Guid.CreateVersion7();

        // Offline stream does not record first chat.
        _ = tracker.TryRecordFirstChatOfStream(workspaceId, "twitch", "u1").Should().BeFalse();

        // Transition online via EventBus.
        await eventBus.PublishAsync(
            new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", IsOnline: true, StreamId: "stream-1", Title: "Any%", CategoryName: "Hollow Knight"),
            ct);
        await WaitUntilAsync(async () => await tracker.IsStreamLiveAsync(workspaceId, "twitch", ct).ConfigureAwait(false), ct);

        _ = (await tracker.IsStreamLiveAsync(workspaceId, "twitch", ct)).Should().BeTrue();
        _ = (await tracker.GetCurrentGameCategoryAsync(workspaceId, "twitch", ct)).Should().Be("Hollow Knight");
        _ = tracker.GetSessionState(workspaceId, "twitch")!.CurrentTitle.Should().Be("Any%");

        _ = tracker.TryRecordFirstChatOfStream(workspaceId, "twitch", "u1").Should().BeTrue();
        _ = tracker.TryRecordFirstChatOfStream(workspaceId, "twitch", "u1").Should().BeFalse();

        // channel.update updates game and title without resetting first-chat tracking.
        await eventBus.PublishAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-cu-1",
                "channel.update",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["categoryName"] = "Silksong",
                    ["title"] = "First Playthrough",
                }),
            ct);
        await WaitUntilAsync(
            () => ValueTask.FromResult(string.Equals(tracker.GetSessionState(workspaceId, "twitch")?.CurrentGame, "Silksong", StringComparison.Ordinal)),
            ct);

        _ = (await tracker.GetCurrentGameCategoryAsync(workspaceId, "twitch", ct)).Should().Be("Silksong");
        _ = tracker.GetSessionState(workspaceId, "twitch")!.CurrentTitle.Should().Be("First Playthrough");
        _ = tracker.TryRecordFirstChatOfStream(workspaceId, "twitch", "u1").Should().BeFalse();

        // Offline and new online reset spoken viewers.
        await eventBus.PublishAsync(new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", IsOnline: false), ct);
        await WaitUntilAsync(async () => !await tracker.IsStreamLiveAsync(workspaceId, "twitch", ct).ConfigureAwait(false), ct);
        _ = (await tracker.IsStreamLiveAsync(workspaceId, "twitch", ct)).Should().BeFalse();

        await eventBus.PublishAsync(new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", IsOnline: true, StreamId: "stream-2"), ct);
        await WaitUntilAsync(async () => await tracker.IsStreamLiveAsync(workspaceId, "twitch", ct).ConfigureAwait(false), ct);
        _ = tracker.TryRecordFirstChatOfStream(workspaceId, "twitch", "u1").Should().BeTrue();
    }

    #endregion

    #region LurkTracking

    [Fact]
    [Trait("Member", "TryEndLurk")]
    public void LurkAndUnlurkTracksExactFakeTimeProviderDurationAndPreservesOriginalStartOnRepeatLurk()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using StreamSessionTracker tracker = new(fakeTime);
        Guid workspaceId = Guid.CreateVersion7();

        tracker.SetLurking(workspaceId, "twitch", "u1", "Alice");
        _ = tracker.IsLurking(workspaceId, "twitch", "u1").Should().BeTrue();
        _ = tracker.IsLurkingByIdOrUsername(workspaceId, "twitch", "@alice").Should().BeTrue();
        _ = tracker.GetLurkingUserIds(workspaceId, "twitch").Should().ContainSingle(static id => id == "u1");

        fakeTime.Advance(TimeSpan.FromMinutes(15));
        tracker.SetLurking(workspaceId, "twitch", "u1", "Alice");

        fakeTime.Advance(TimeSpan.FromMinutes(5));
        bool ended = tracker.TryEndLurk(workspaceId, "twitch", "u1", out TimeSpan duration);

        _ = ended.Should().BeTrue();
        _ = duration.Should().Be(TimeSpan.FromMinutes(20));
        _ = tracker.IsLurking(workspaceId, "twitch", "u1").Should().BeFalse();
        _ = tracker.TryEndLurk(workspaceId, "twitch", "u1", out _).Should().BeFalse();
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task LurkAndUnlurkCommandHandlersHonorSettingsTemplatesMentionSuppressionAndReturnTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        using StreamSessionTracker tracker = new(rig.TimeProvider, rig.EventBus, rig.StreamStatusProvider);
        InMemoryEventSettingsStore settingsStore = new();
        RecordingTriggerDispatcher triggerDispatcher = new();

        LurkCommandHandler lurkHandler = new(tracker, settingsStore, rig.Localizer, rig.TagRegistry);
        UnlurkCommandHandler unlurkHandler = new(tracker, triggerDispatcher, settingsStore, rig.Localizer, rig.TagRegistry);
        rig.BuiltInRegistry.Register(lurkHandler);
        rig.BuiltInRegistry.Register(unlurkHandler);

        // Default settings: LurkSuppressMentions = true -> no @ prefix.
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("lurk", userId: "u1", username: "alice", displayName: "Alice"), ct);
        _ = tracker.IsLurking(CommandTestHarness.DefaultWorkspaceId, "twitch", "u1").Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Alice is now lurking. Enjoy the lurk!");

        rig.TimeProvider.Advance(TimeSpan.FromMinutes(12).Add(TimeSpan.FromSeconds(30)));
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("unlurk", userId: "u1", username: "alice", displayName: "Alice"), ct);
        _ = tracker.IsLurking(CommandTestHarness.DefaultWorkspaceId, "twitch", "u1").Should().BeFalse();
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("Welcome back, Alice!").And.Contain("12m 30s");
        _ = triggerDispatcher.DispatchedEvents.Should().ContainSingle(static e => e.TriggerId == BuiltInTriggerIds.ViewerReturnFromLurk);
        _ = triggerDispatcher.DispatchedEvents[0].Payload["lurkDurationSeconds"].Should().Be("750");

        // Invoking !unlurk when not lurking returns notice without triggering return-from-lurk.
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("unlurk", userId: "u1", username: "alice", displayName: "Alice"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("not currently lurking");
        _ = triggerDispatcher.DispatchedEvents.Should().HaveCount(1);

        // Custom templates + LurkSuppressMentions = false -> preserves @mention.
        _ = await settingsStore.UpsertAsync(
            new WorkspaceEventSettings
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                LurkSuppressMentions = false,
                LurkMessageTemplate = "Have a cozy lurk @{sender}!",
                UnlurkMessageTemplate = "Glad you're back @{sender} ({duration})!",
            },
            ct);

        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("bot", ["lurk"], "lurk", userId: "u2", username: "bob", displayName: "Bob"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Have a cozy lurk @Bob!");

        rig.TimeProvider.Advance(TimeSpan.FromSeconds(45));
        _ = await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("bot", ["unlurk"], "unlurk", userId: "u2", username: "bob", displayName: "Bob"), ct);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Glad you're back @Bob (45s)!");
    }

    #endregion

    #region RandomChatterTagHandler

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task RandomChatterTagHandlerExcludesLurkingViewersWhenConfiguredAndStripsMentionsOtherwise()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using StreamSessionTracker tracker = new(fakeTime);
        InMemoryEventSettingsStore settingsStore = new();
        StubChatterProvider chatterProvider = new(["@lurker", "active_viewer"]);
        TagRegistry registry = CoreTagRegistryFactory.CreateDefaultRegistry();
        Guid workspaceId = Guid.CreateVersion7();

        tracker.SetLurking(workspaceId, "twitch", "u-lurk", "lurker");

        TagEvaluationDependencies deps = new()
        {
            ChannelChatterProvider = chatterProvider,
            StreamSessionTracker = tracker,
            WorkspaceEventSettingsStore = settingsStore,
            TimeProvider = fakeTime,
        };

        ChatMessage msg = new(
            workspaceId,
            "twitch",
            "m1",
            new ChatUser("twitch", "u-req", "requester", "Requester", PlatformUserDesignations.None),
            new ChatChannel(workspaceId, "twitch", "ch1", "streamer"),
            "!roll",
            fakeTime.GetUtcNow());

        TagEvaluationContext ctx = new(msg, registry, dependencies: deps, timeProvider: fakeTime);
        TemplateParseResult parsed = TemplateParser.Parse("{random_chatter}", registry);

        // Default LurkExcludeFromRandomChatter = true -> never picks lurking viewer.
        TagResult excludedResult = await TemplateEvaluator.EvaluateAsync(parsed.Root, ctx, cancellationToken: ct);
        _ = excludedResult.Value.Should().Be("active_viewer");
        _ = chatterProvider.LastExcludeLurking.Should().BeTrue();

        // Disable exclusion while keeping LurkSuppressMentions = true -> if lurker is picked, '@' is stripped.
        chatterProvider.SetChatters(["@lurker"]);
        _ = await settingsStore.UpsertAsync(
            new WorkspaceEventSettings
            {
                WorkspaceId = workspaceId,
                LurkExcludeFromRandomChatter = false,
                LurkSuppressMentions = true,
            },
            ct);

        TagResult includedSuppressed = await TemplateEvaluator.EvaluateAsync(parsed.Root, ctx, cancellationToken: ct);
        _ = includedSuppressed.Value.Should().Be("lurker");
        _ = chatterProvider.LastExcludeLurking.Should().BeFalse();
    }

    #endregion

    /// <summary>
    /// Polls <paramref name="condition"/> briefly until <see cref="InMemoryEventBus"/> delivers the published event.
    /// </summary>
    /// <param name="condition">The completion predicate.</param>
    /// <param name="ct">A token to monitor for cancellation requests.</param>
    private static async Task WaitUntilAsync(Func<ValueTask<bool>> condition, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!await condition().ConfigureAwait(false) && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceEventSettingsStore"/> test double.
    /// </summary>
    private sealed class InMemoryEventSettingsStore : IWorkspaceEventSettingsStore
    {
        /// <summary>
        /// Stored settings keyed by workspace identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceEventSettings> _settings = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceEventSettings> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceEventSettings? existing)
                ? existing
                : new WorkspaceEventSettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<WorkspaceEventSettings> UpsertAsync(WorkspaceEventSettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// Recording <see cref="IActionBlockTriggerDispatcher"/> test double.
    /// </summary>
    private sealed class RecordingTriggerDispatcher : IActionBlockTriggerDispatcher
    {
        /// <summary>
        /// Gets captured trigger events.
        /// </summary>
        public List<ActionBlockTriggerEvent> DispatchedEvents { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ActionExecutionTrace>> DispatchEventTriggerAsync(ActionBlockTriggerEvent triggerEvent, CancellationToken cancellationToken = default)
        {
            this.DispatchedEvents.Add(triggerEvent);
            return ValueTask.FromResult<IReadOnlyList<ActionExecutionTrace>>([]);
        }

        /// <inheritdoc/>
        public void RecordStreamStatusChange(Guid workspaceId, bool isLive)
        {
        }

        /// <inheritdoc/>
        public ValueTask<int> EvaluateDueSchedulesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);
    }

    /// <summary>
    /// Stub <see cref="IChannelChatterProvider"/> returning configured chatters.
    /// </summary>
    private sealed class StubChatterProvider(IReadOnlyList<string> chatters) : IChannelChatterProvider
    {
        /// <summary>
        /// Backing chatter list.
        /// </summary>
        private IReadOnlyList<string> _chatters = chatters;

        /// <summary>
        /// Gets the most recent <c>excludeLurking</c> argument passed by the caller.
        /// </summary>
        public bool LastExcludeLurking { get; private set; }

        /// <summary>
        /// Replaces the active chatter list.
        /// </summary>
        public void SetChatters(IReadOnlyList<string> chatters) => this._chatters = chatters;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetActiveChattersAsync(
            Guid workspaceId,
            string platformId,
            bool excludeLurking = true,
            CancellationToken cancellationToken = default)
        {
            this.LastExcludeLurking = excludeLurking;
            return ValueTask.FromResult(this._chatters);
        }
    }
}
