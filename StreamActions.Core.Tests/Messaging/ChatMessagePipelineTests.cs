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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Timers;
using Xunit;

namespace StreamActions.Core.Tests.Messaging;

/// <summary>
/// Unit tests for <see cref="ChatMessagePipeline"/> and Core DI registration of commands, keywords, timers, and session tracking.
/// </summary>
public sealed class ChatMessagePipelineTests
{
    #region ProcessChatMessageAsync

    [Fact]
    [Trait("Member", "ProcessChatMessageAsync")]
    public async Task ProcessChatMessageAsyncCoordinatesModerationTimersWalkOnAutoUnlurkKeywordsAndCommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        using StreamSessionTracker tracker = new(rig.TimeProvider, rig.EventBus, rig.StreamStatusProvider);
        InMemoryEventSettingsStore settingsStore = new();
        RecordingTriggerDispatcher triggerDispatcher = new();
        InMemoryKeywordRepository keywordRepo = new();
        RecordingSmartTimerService timerService = new();

        LurkCommandHandler lurkHandler = new(tracker, settingsStore, rig.Localizer, rig.TagRegistry);
        UnlurkCommandHandler unlurkHandler = new(tracker, triggerDispatcher, settingsStore, rig.Localizer, rig.TagRegistry);
        rig.BuiltInRegistry.Register(lurkHandler);
        rig.BuiltInRegistry.Register(unlurkHandler);

        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Name = "Greeting",
                Pattern = "hello",
                RoutineJson = new CommandRoutine([new ChatSendActionStep("Hi {sender}!")]).ToJson(),
                IsEnabled = true,
            },
            ct);

        using KeywordListenerService keywordService = new(
            rig.CooldownTracker,
            rig.TagRegistry,
            rig.PermissionService,
            keywordRepo,
            tracker,
            rig.OutboundDispatcher,
            timeProvider: rig.TimeProvider);

        StubModerationService moderationService = new();

        ChatMessagePipeline pipeline = new(
            moderationService,
            rig.Dispatcher,
            keywordService,
            timerService,
            tracker,
            triggerDispatcher,
            rig.OutboundDispatcher,
            settingsStore,
            rig.Localizer,
            rig.TagRegistry,
            rig.TimeProvider);

        tracker.OnStreamOnline(CommandTestHarness.DefaultWorkspaceId, "twitch", "stream-1", "Just Chatting", "Live");

        // 1. Moderated message is blocked before timer line, walk-on, or keyword evaluation.
        ChatMessagePipelineResult blocked = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("badword hello"),
            cancellationToken: ct);
        _ = blocked.Moderation.IsAllowed.Should().BeFalse();
        _ = blocked.TriggeredFirstChatOfStream.Should().BeFalse();
        _ = timerService.RecordedLines.Should().Be(0);
        _ = triggerDispatcher.DispatchedEvents.Should().BeEmpty();

        // 2. First allowed chat fires OnFirstChatOfStream walk-on, records timer line, and evaluates keyword.
        ChatMessagePipelineResult firstAllowed = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("hello chat"),
            cancellationToken: ct);
        _ = firstAllowed.Moderation.IsAllowed.Should().BeTrue();
        _ = firstAllowed.TriggeredFirstChatOfStream.Should().BeTrue();
        _ = firstAllowed.KeywordEvaluation!.ExecutedCount.Should().Be(1);
        _ = timerService.RecordedLines.Should().Be(1);
        _ = triggerDispatcher.DispatchedEvents.Should().ContainSingle(static e => e.TriggerId == BuiltInTriggerIds.FirstChatOfStream);
        _ = rig.OutboundDispatcher.Messages.Should().Contain(static m => m.Message == "Hi Alice!");

        // 3. !lurk starts lurk without firing walk-on a second time or auto-unlurking.
        ChatMessagePipelineResult lurkResult = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("!lurk"),
            cancellationToken: ct);
        _ = lurkResult.TriggeredFirstChatOfStream.Should().BeFalse();
        _ = lurkResult.AutoEndedLurk.Should().BeFalse();
        _ = lurkResult.CommandDispatch!.Executed.Should().BeTrue();
        _ = tracker.IsLurking(CommandTestHarness.DefaultWorkspaceId, "twitch", "viewer-1").Should().BeTrue();
        _ = timerService.RecordedLines.Should().Be(2);

        // 4. Subsequent !lurk keeps lurk active.
        rig.TimeProvider.Advance(TimeSpan.FromMinutes(3));
        ChatMessagePipelineResult repeatLurk = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("!lurk"),
            cancellationToken: ct);
        _ = repeatLurk.AutoEndedLurk.Should().BeFalse();
        _ = tracker.IsLurking(CommandTestHarness.DefaultWorkspaceId, "twitch", "viewer-1").Should().BeTrue();

        // 5. Non-!lurk message auto-ends lurk with welcome-back message and ViewerReturnFromLurk trigger.
        rig.TimeProvider.Advance(TimeSpan.FromMinutes(2));
        ChatMessagePipelineResult returnChat = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("back now!"),
            cancellationToken: ct);
        _ = returnChat.AutoEndedLurk.Should().BeTrue();
        _ = tracker.IsLurking(CommandTestHarness.DefaultWorkspaceId, "twitch", "viewer-1").Should().BeFalse();
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("Welcome back, Alice!").And.Contain("5m");
        _ = triggerDispatcher.DispatchedEvents.Should().ContainSingle(static e => e.TriggerId == BuiltInTriggerIds.ViewerReturnFromLurk);
        _ = triggerDispatcher.DispatchedEvents.Last().Payload["lurkDurationSeconds"].Should().Be("300");

        // 6. Explicit !unlurk while lurking delegates cleanly to UnlurkCommandHandler without double welcome-back.
        _ = await pipeline.ProcessChatMessageAsync(CreateChatMessage("!lurk"), cancellationToken: ct);
        rig.TimeProvider.Advance(TimeSpan.FromSeconds(10));
        int countBeforeUnlurk = rig.OutboundDispatcher.Messages.Count;
        ChatMessagePipelineResult explicitUnlurk = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("!unlurk"),
            cancellationToken: ct);
        _ = explicitUnlurk.CommandDispatch!.Executed.Should().BeTrue();
        _ = explicitUnlurk.AutoEndedLurk.Should().BeFalse();
        _ = (rig.OutboundDispatcher.Messages.Count - countBeforeUnlurk).Should().Be(1);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Contain("Welcome back, Alice!").And.Contain("10s");

        // 7. Offline + new stream.online resets walk-on tracking for the next stream session.
        tracker.OnStreamOffline(CommandTestHarness.DefaultWorkspaceId, "twitch");
        tracker.OnStreamOnline(CommandTestHarness.DefaultWorkspaceId, "twitch", "stream-2");
        ChatMessagePipelineResult nextStreamFirst = await pipeline.ProcessChatMessageAsync(
            CreateChatMessage("hey again"),
            cancellationToken: ct);
        _ = nextStreamFirst.TriggeredFirstChatOfStream.Should().BeTrue();
    }

    #endregion

    #region AddStreamActionsCore

    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public async Task AddStreamActionsCoreRegistersCommandsPluginHandlersKeywordsTimersAndSessionTrackerWithoutCaptiveDependencies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IConfiguration configuration = new ConfigurationBuilder().Build();
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        await using (provider.ConfigureAwait(false))
        {
            IBuiltInCommandRegistry builtInRegistry = provider.GetRequiredService<IBuiltInCommandRegistry>();
            IPluginManager pluginManager = provider.GetRequiredService<IPluginManager>();
            IKeywordListenerService keywordListener = provider.GetRequiredService<IKeywordListenerService>();
            ISmartTimerService smartTimerService = provider.GetRequiredService<ISmartTimerService>();
            IStreamSessionTracker sessionTracker = provider.GetRequiredService<IStreamSessionTracker>();
            IChatMessagePipeline pipeline = provider.GetRequiredService<IChatMessagePipeline>();
            IEnumerable<IHostedService> hostedServices = provider.GetServices<IHostedService>();

            IPlugin? commandsPlugin = pluginManager.GetPlugin("core.commands");
            _ = commandsPlugin.Should().BeOfType<CommandsPlugin>();
            _ = builtInRegistry.ResolveByCommandId("bot.groupcmd").Should().NotBeNull();
            _ = builtInRegistry.ResolveByCommandId("bot.lurk").Should().NotBeNull();
            _ = builtInRegistry.ResolveByCommandId("bot.unlurk").Should().NotBeNull();
            _ = keywordListener.Should().BeOfType<KeywordListenerService>();
            _ = smartTimerService.Should().BeOfType<SmartTimerService>();
            _ = sessionTracker.Should().BeOfType<StreamSessionTracker>();
            _ = pipeline.Should().BeOfType<ChatMessagePipeline>();
            _ = hostedServices.Should().ContainSingle(static s => s is SmartTimerHostedService);

            await commandsPlugin!.InitializeAsync(new StubPluginContext(provider), ct);
        }
    }

    #endregion

    /// <summary>
    /// Creates an inbound <see cref="ChatMessage"/> for pipeline integration tests.
    /// </summary>
    private static ChatMessage CreateChatMessage(string rawText) =>
        new(
            CommandTestHarness.DefaultWorkspaceId,
            "twitch",
            Guid.NewGuid().ToString("N"),
            new ChatUser("twitch", "viewer-1", "alice", "Alice", PlatformUserDesignations.None),
            new ChatChannel(CommandTestHarness.DefaultWorkspaceId, "twitch", "chan-1", "streamer"),
            rawText,
            DateTimeOffset.UnixEpoch);

    /// <summary>
    /// Stub <see cref="IModerationService"/> blocking messages containing <c>badword</c> and allowing all others.
    /// </summary>
    private sealed class StubModerationService : IModerationService
    {
        /// <inheritdoc/>
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(
            IChatMessage message,
            string? currentGame = null,
            string? currentTitle = null,
            bool isSuspiciousUser = false,
            CancellationToken cancellationToken = default) => message.RawText.Contains("badword", StringComparison.OrdinalIgnoreCase)
                ? ValueTask.FromResult(new ModerationResult
                {
                    IsAllowed = false,
                    RecommendedAction = ModerationActionType.DeleteOnly,
                    FilterCategory = ModerationFilterCategory.BannedPhrases,
                    MatchedRuleName = "BlockedWord",
                })
                : ValueTask.FromResult(new ModerationResult { IsAllowed = true });

        /// <inheritdoc/>
        public void InvalidateWorkspaceCache(Guid workspaceId) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string sampleText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) => throw new NotImplementedException();
    }

    /// <summary>
    /// Recording <see cref="ISmartTimerService"/> test double.
    /// </summary>
    private sealed class RecordingSmartTimerService : ISmartTimerService
    {
        /// <summary>
        /// Gets the total number of recorded chat lines.
        /// </summary>
        public int RecordedLines { get; private set; }

        /// <inheritdoc/>
        public void RecordChatLine(Guid workspaceId) => this.RecordedLines++;

        /// <inheritdoc/>
        public ValueTask<int> EvaluateDueTimersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<int> EvaluateWorkspaceTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask MarkTimerSentFromCommandAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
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
    /// In-memory <see cref="IKeywordRepository"/> test double.
    /// </summary>
    private sealed class InMemoryKeywordRepository : IKeywordRepository
    {
        /// <summary>
        /// Stored keywords keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceKeyword> _keywords = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceKeyword>> GetKeywordsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceKeyword>>([.. this._keywords.Values.Where(k => k.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword?> GetByIdAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._keywords.TryGetValue(keywordId, out WorkspaceKeyword? kw) && kw.WorkspaceId == workspaceId
                ? kw
                : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword> UpsertAsync(WorkspaceKeyword keyword, CancellationToken cancellationToken = default)
        {
            if (keyword.Id == Guid.Empty)
            {
                keyword.Id = Guid.CreateVersion7();
            }

            this._keywords[keyword.Id] = keyword;
            return ValueTask.FromResult(keyword);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> stub for initializing <see cref="CommandsPlugin"/> in DI tests.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IConfiguration Configuration { get; } = new ConfigurationBuilder().Build();

        /// <inheritdoc/>
        public static Microsoft.Extensions.Logging.ILogger Logger => NullLogger.Instance;

        /// <inheritdoc/>
        public IEventBus EventBus => this.Services.GetRequiredService<IEventBus>();

        public ILoggerFactory LoggerFactory => throw new NotImplementedException();
    }
}
