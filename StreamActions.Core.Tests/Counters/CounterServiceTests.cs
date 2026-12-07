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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Localization;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Tests.Commands;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Counters;

/// <summary>
/// Unit tests for <see cref="CounterService"/> and <see cref="CommandDispatcher"/> counter/loyalty dependency wiring.
/// </summary>
public sealed class CounterServiceTests
{
    #region ScopeAndTotals

    [Fact]
    [Trait("Member", "GetTotalAsync")]
    public async Task CounterServiceHandlesGlobalAndPerGameScopesAndGetTotalAggregation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        EventBusCounterStore store = new(eventBus, fakeTime);
        StubGameStatusProvider statusProvider = new("Elden Ring");
        CounterService service = new(store, statusProvider);

        _ = await service.IncrementAsync(workspaceId, "Deaths", delta: 3, CounterScopeMode.PerGame, gameCategory: null, ct);
        statusProvider.CurrentGame = "Hollow Knight";
        _ = await service.IncrementAsync(workspaceId, "Deaths", delta: 5, CounterScopeMode.PerGame, gameCategory: null, ct);

        _ = (await service.GetAsync(workspaceId, "deaths", CounterScopeMode.PerGame, "Elden Ring", ct))!.CurrentValue.Should().Be(3L);
        _ = (await service.GetAsync(workspaceId, "deaths", CounterScopeMode.PerGame, "Hollow Knight", ct))!.CurrentValue.Should().Be(5L);
        _ = (await service.GetTotalAsync(workspaceId, "deaths", ct)).Should().Be(8L);

        _ = await service.SetAsync(workspaceId, "wins", 12, CounterScopeMode.Global, cancellationToken: ct);
        _ = (await service.GetTotalAsync(workspaceId, "wins", ct)).Should().Be(12L);
        _ = (await service.GetTotalAsync(workspaceId, "missing", ct)).Should().Be(0L);

        _ = (await service.ResetAsync(workspaceId, "wins", CounterScopeMode.Global, cancellationToken: ct)).CurrentValue.Should().Be(0L);
        _ = (await service.DecrementAsync(workspaceId, "deaths", 2, CounterScopeMode.PerGame, "Hollow Knight", ct)).CurrentValue.Should().Be(3L);
        _ = (await service.DeleteAsync(workspaceId, "wins", CounterScopeMode.Global, cancellationToken: ct)).Should().BeTrue();
        _ = (await service.GetAllAsync(workspaceId, ct)).Should().HaveCount(2);
    }

    #endregion

    #region CounterUpdatedEvent

    [Fact]
    [Trait("Member", "IncrementAsync")]
    public async Task CounterServicePublishesCounterUpdatedEventViaStore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        List<CounterUpdatedEvent> events = [];
        TaskCompletionSource twoEventsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<CounterUpdatedEvent>((evt, cancellationToken) =>
        {
            events.Add(evt);
            if (events.Count >= 2)
            {
                _ = twoEventsTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        EventBusCounterStore store = new(eventBus, fakeTime);
        CounterService service = new(store);

        _ = await service.IncrementAsync(workspaceId, "hype", 2, CounterScopeMode.Global, cancellationToken: ct);
        _ = await service.SetAsync(workspaceId, "hype", 10, CounterScopeMode.Global, cancellationToken: ct);

        await twoEventsTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = events[0].PreviousValue.Should().BeNull();
        _ = events[0].CurrentValue.Should().Be(2L);
        _ = events[1].PreviousValue.Should().Be(2L);
        _ = events[1].CurrentValue.Should().Be(10L);
    }

    #endregion

    #region ExecuteCommandBehaviorAsync

    [Fact]
    [Trait("Member", "ExecuteCommandBehaviorAsync")]
    public async Task ExecuteCommandBehaviorAsyncParameterizedEnforcesPermissionsAndLocalizedPrefixes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        EventBusCounterStore store = new(eventBus, fakeTime);
        IStreamActionsLocalizer localizer = CreateRealEnUsLocalizer();
        CounterService service = new(store, localizer: localizer);

        _ = await service.SetAsync(workspaceId, "deaths", 10, CounterScopeMode.Global, cancellationToken: ct);

        CounterCommandExecutionResult unprivileged = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: ["+"],
                CanMutate: false),
            ct);
        _ = unprivileged.Kind.Should().Be(CounterMutationKind.Read);
        _ = unprivileged.CurrentValue.Should().Be(10L);
        _ = unprivileged.FormattedOutput.Should().Be("10");

        CounterCommandExecutionResult inc = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: ["+"],
                CanMutate: true),
            ct);
        _ = inc.Kind.Should().Be(CounterMutationKind.Incremented);
        _ = inc.FormattedOutput.Should().Be("[Increased] 11");

        CounterCommandExecutionResult dec = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: ["-"],
                CanMutate: true),
            ct);
        _ = dec.Kind.Should().Be(CounterMutationKind.Decremented);
        _ = dec.FormattedOutput.Should().Be("[Decreased] 10");

        CounterCommandExecutionResult set = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: ["42"],
                CanMutate: true),
            ct);
        _ = set.Kind.Should().Be(CounterMutationKind.Set);
        _ = set.FormattedOutput.Should().Be("[Set] 42");

        CounterCommandExecutionResult noPrefix = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: ["+"],
                CanMutate: true,
                SuppressPrefix: true),
            ct);
        _ = noPrefix.FormattedOutput.Should().Be("43");
    }

    /// <summary>
    /// Verifies that signed <c>+N</c> and <c>-N</c> arguments adjust parameterized counters and respect <c>SuppressPrefix</c>.
    /// </summary>
    /// <param name="arg">The command argument passed to the counter.</param>
    /// <param name="suppressPrefix">Whether localized prefixes should be suppressed.</param>
    /// <param name="expectedValue">The expected resulting counter value.</param>
    /// <param name="expectedKind">The expected counter mutation kind.</param>
    /// <param name="expectedOutput">The expected formatted command output.</param>
    [Theory]
    [InlineData("+2", false, 12L, CounterMutationKind.Incremented, "[Increased] 12")]
    [InlineData("+15", true, 25L, CounterMutationKind.Incremented, "25")]
    [InlineData("-3", false, 7L, CounterMutationKind.Decremented, "[Decreased] 7")]
    [InlineData("-5", true, 5L, CounterMutationKind.Decremented, "5")]
    [Trait("Member", "ExecuteCommandBehaviorAsync")]
    public async Task ExecuteCommandBehaviorAsyncWhenParameterizedSignedDeltaGivenAdjustsCounterAndFormatsOutput(
        string arg,
        bool suppressPrefix,
        long expectedValue,
        CounterMutationKind expectedKind,
        string expectedOutput)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        EventBusCounterStore store = new(eventBus, fakeTime);
        IStreamActionsLocalizer localizer = CreateRealEnUsLocalizer();
        CounterService service = new(store, localizer: localizer);

        _ = await service.SetAsync(workspaceId, "deaths", 10, CounterScopeMode.Global, cancellationToken: ct);

        CounterCommandExecutionResult result = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: [arg],
                CanMutate: true,
                SuppressPrefix: suppressPrefix),
            ct);

        _ = result.Kind.Should().Be(expectedKind);
        _ = result.CurrentValue.Should().Be(expectedValue);
        _ = result.FormattedOutput.Should().Be(expectedOutput);
        _ = (await service.GetAsync(workspaceId, "deaths", CounterScopeMode.Global, cancellationToken: ct))!
            .CurrentValue.Should().Be(expectedValue);
    }

    /// <summary>
    /// Verifies that unprivileged callers and invalid or zero-delta arguments fall back to reading without mutating.
    /// </summary>
    /// <param name="arg">The command argument passed to the counter.</param>
    /// <param name="canMutate">Whether the caller is permitted to mutate the counter.</param>
    [Theory]
    [InlineData("+2", false)]
    [InlineData("-3", false)]
    [InlineData("+0", true)]
    [InlineData("-0", true)]
    [InlineData("++2", true)]
    [InlineData("+-2", true)]
    [InlineData("+abc", true)]
    [InlineData("-abc", true)]
    [InlineData("+ 2", true)]
    [InlineData("--2", true)]
    [Trait("Member", "ExecuteCommandBehaviorAsync")]
    public async Task ExecuteCommandBehaviorAsyncWhenParameterizedDeltaUnprivilegedOrInvalidReadsWithoutMutating(
        string arg,
        bool canMutate)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        EventBusCounterStore store = new(eventBus, fakeTime);
        IStreamActionsLocalizer localizer = CreateRealEnUsLocalizer();
        CounterService service = new(store, localizer: localizer);

        _ = await service.SetAsync(workspaceId, "deaths", 10, CounterScopeMode.Global, cancellationToken: ct);

        CounterCommandExecutionResult result = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "deaths",
                CounterScopeMode.Global,
                CounterUsageBehavior.Parameterized,
                Arguments: [arg],
                CanMutate: canMutate),
            ct);

        _ = result.Kind.Should().Be(CounterMutationKind.Read);
        _ = result.CurrentValue.Should().Be(10L);
        _ = result.FormattedOutput.Should().Be("10");
        _ = (await service.GetAsync(workspaceId, "deaths", CounterScopeMode.Global, cancellationToken: ct))!
            .CurrentValue.Should().Be(10L);
    }

    [Theory]
    [InlineData(CounterUsageBehavior.ReadOnly, new string[0], 5L, CounterMutationKind.Read, "5")]
    [InlineData(CounterUsageBehavior.None, new string[0], 5L, CounterMutationKind.Read, "5")]
    [InlineData(CounterUsageBehavior.IncrementOnUse, new string[0], 6L, CounterMutationKind.Incremented, "6")]
    [InlineData(CounterUsageBehavior.DecrementOnUse, new string[0], 4L, CounterMutationKind.Decremented, "4")]
    [InlineData(CounterUsageBehavior.ResetToZero, new string[0], 0L, CounterMutationKind.Reset, "0")]
    [InlineData(CounterUsageBehavior.SetFromArg1, new[] { "77" }, 77L, CounterMutationKind.Set, "77")]
    [InlineData(CounterUsageBehavior.SetFromArg1, new[] { "invalid" }, 5L, CounterMutationKind.Read, "5")]
    [Trait("Member", "ExecuteCommandBehaviorAsync")]
    public async Task ExecuteCommandBehaviorAsyncAllNonParameterizedModesBehaveAsExpected(
        CounterUsageBehavior behavior,
        string[] args,
        long expectedValue,
        CounterMutationKind expectedKind,
        string expectedOutput)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        EventBusCounterStore store = new(eventBus, fakeTime);
        CounterService service = new(store);

        _ = await service.SetAsync(workspaceId, "wins", 5, CounterScopeMode.Global, cancellationToken: ct);

        CounterCommandExecutionResult result = await service.ExecuteCommandBehaviorAsync(
            new CounterCommandExecutionRequest(
                workspaceId,
                "wins",
                CounterScopeMode.Global,
                behavior,
                Arguments: args,
                CanMutate: true),
            ct);

        _ = result.CurrentValue.Should().Be(expectedValue);
        _ = result.Kind.Should().Be(expectedKind);
        _ = result.FormattedOutput.Should().Be(expectedOutput);
    }

    #endregion

    #region CommandDispatcherWiring

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task CommandDispatcherWiresBoundCounterScopeModeLoyaltyRankProviderAndSettingsProvider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        ServiceCollection services = new();
        FakeLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            CurrencySingularName = "coin",
            CurrencyPluralName = "coins",
            XpBaseRequirement = 100.0,
            XpGrowthFactor = 1.5,
            RankTiersJson = JsonSerializer.Serialize(new LoyaltyRankTier[] { new(1, "Champion") }),
        });

        FakeLoyaltyProfileStore profileStore = new();
        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "viewer-1",
            "alice",
            "Alice",
            150,
            0,
            120,
            DateTimeOffset.UtcNow));

        ViewerProfileService viewerProfileService = new(profileStore, settingsStore);
        _ = services.AddSingleton<ILoyaltySettingsProvider>(new LoyaltySettingsProvider(settingsStore));
        _ = services.AddSingleton<ILoyaltyRankProvider>(new LoyaltyRankProvider(viewerProfileService, settingsStore, profileStore));
        ServiceProvider sp = services.BuildServiceProvider();

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        rig.StreamStatusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true, gameCategory: "Celeste");
        using CommandDispatcher dispatcher = new(
            rig.BuiltInRegistry,
            rig.AstCache,
            rig.CooldownTracker,
            rig.TagRegistry,
            rig.PermissionService,
            rig.TimeProvider,
            NullLogger<CommandDispatcher>.Instance,
            rig.CommandRepository,
            rig.CounterStore,
            rig.LoyaltyStore,
            rig.WorkspaceStore,
            rig.KeyValueStore,
            rig.StreamStatusProvider,
            rig.OutboundDispatcher,
            rig.Localizer,
            serviceProvider: sp);

        // Seed a Global "deaths" counter with 99 so we prove BoundCounterScopeMode=PerGame isolates from Global!
        _ = await rig.CounterStore.SetAsync(workspaceId, "deaths", 99, CounterScopeMode.Global, string.Empty, ct);

        await rig.CommandRepository.UpsertAsync(
            new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Trigger = "death",
                BoundCounterName = "deaths",
                BoundCounterScopeMode = CounterScopeMode.PerGame,
                CounterUsageBehavior = CounterUsageBehavior.IncrementOnUse,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("{count} | {sender_rank} | {pointname}")]).ToJson(),
                IsEnabled = true,
            },
            ct);

        CommandDispatchResult result = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("death", userId: "viewer-1", username: "alice", displayName: "Alice"),
            ct);

        _ = result.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Should().ContainSingle();
        _ = rig.OutboundDispatcher.Messages[0].Message.Should().Be("1 | Champion Alice | coins");

        WorkspaceCounterInfo? perGameCounter = await rig.CounterStore.GetAsync(workspaceId, "deaths", CounterScopeMode.PerGame, "Celeste", ct);
        _ = perGameCounter.Should().NotBeNull();
        _ = perGameCounter!.CurrentValue.Should().Be(1L);
    }

    #endregion

    /// <summary>
    /// Creates a real <see cref="StreamActionsLocalizer"/> configured with <c>en-US</c> core resources.
    /// </summary>
    private static StreamActionsLocalizer CreateRealEnUsLocalizer()
    {
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        ServiceProvider provider = services.BuildServiceProvider();
        HybridCache cache = provider.GetRequiredService<HybridCache>();
        string localesPath = Path.Combine(AppContext.BaseDirectory, "locales");
        return new StreamActionsLocalizer(
            cache,
            Options.Create(new LocalizationOptions { LocalesDirectory = localesPath, DefaultCulture = "en-US" }),
            NullLogger<StreamActionsLocalizer>.Instance);
    }

    /// <summary>
    /// In-memory <see cref="ICounterStore"/> test double publishing <see cref="CounterUpdatedEvent"/> to <see cref="IEventBus"/>.
    /// </summary>
    private sealed class EventBusCounterStore(IEventBus eventBus, TimeProvider timeProvider) : ICounterStore
    {
        /// <summary>
        /// Counters keyed by normalized <c>(WorkspaceId, CounterName, ScopeMode, GameCategory)</c>.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Name, CounterScopeMode Scope, string Game), WorkspaceCounterInfo> _counters = new();

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._counters.GetValueOrDefault(NormalizeKey(workspaceId, counterName, scopeMode, gameCategory)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([.. this._counters.Values.Where(x => x.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public async ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = NormalizeKey(workspaceId, counterName, scopeMode, gameCategory);
            DateTimeOffset now = timeProvider.GetUtcNow();
            long? previous = this._counters.TryGetValue(key, out WorkspaceCounterInfo? existing) ? existing.CurrentValue : null;
            WorkspaceCounterInfo updated = new(existing?.Id ?? Guid.CreateVersion7(), workspaceId, key.Item2, scopeMode, key.Item4, (previous ?? 0L) + delta, now);
            this._counters[key] = updated;
            await eventBus.PublishAsync(new CounterUpdatedEvent(workspaceId, key.Item2, scopeMode, key.Item4, previous, updated.CurrentValue, now), cancellationToken).ConfigureAwait(false);
            return updated;
        }

        /// <inheritdoc/>
        public async ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = NormalizeKey(workspaceId, counterName, scopeMode, gameCategory);
            DateTimeOffset now = timeProvider.GetUtcNow();
            long? previous = this._counters.TryGetValue(key, out WorkspaceCounterInfo? existing) ? existing.CurrentValue : null;
            WorkspaceCounterInfo updated = new(existing?.Id ?? Guid.CreateVersion7(), workspaceId, key.Item2, scopeMode, key.Item4, value, now);
            this._counters[key] = updated;
            await eventBus.PublishAsync(new CounterUpdatedEvent(workspaceId, key.Item2, scopeMode, key.Item4, previous, updated.CurrentValue, now), cancellationToken).ConfigureAwait(false);
            return updated;
        }

        /// <inheritdoc/>
        public async ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = NormalizeKey(workspaceId, counterName, scopeMode, gameCategory);
            if (!this._counters.TryRemove(key, out WorkspaceCounterInfo? removed))
            {
                return false;
            }

            await eventBus.PublishAsync(new CounterUpdatedEvent(workspaceId, key.Item2, scopeMode, key.Item4, removed.CurrentValue, null, timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// Normalizes counter storage keys.
        /// </summary>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes counter names to lowercase invariant.")]
        private static (Guid, string, CounterScopeMode, string) NormalizeKey(Guid workspaceId, string counterName, CounterScopeMode scopeMode, string gameCategory) =>
            (workspaceId, counterName.Trim().ToLowerInvariant(), scopeMode, scopeMode == CounterScopeMode.PerGame ? gameCategory.Trim() : string.Empty);
    }

    /// <summary>
    /// Stub <see cref="IStreamStatusProvider"/> returning a configurable active game category.
    /// </summary>
    private sealed class StubGameStatusProvider(string? currentGame) : IStreamStatusProvider
    {
        /// <summary>
        /// Gets or sets the current active game category.
        /// </summary>
        public string? CurrentGame { get; set; } = currentGame;

        /// <inheritdoc/>
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.CurrentGame);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["twitch"]);
    }

    /// <summary>
    /// Minimal <see cref="ILoyaltySettingsStore"/> test double.
    /// </summary>
    private sealed class FakeLoyaltySettingsStore : ILoyaltySettingsStore
    {
        /// <summary>
        /// Stored settings by workspace identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltySettings> _settings = [];

        /// <summary>
        /// Inserts settings directly for test setup.
        /// </summary>
        public void UpsertDirect(WorkspaceLoyaltySettings settings) => this._settings[settings.WorkspaceId] = settings;

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceLoyaltySettings? s) ? s : new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Keys]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// Minimal <see cref="IViewerProfileStore"/> test double for rank lookup.
    /// </summary>
    private sealed class FakeLoyaltyProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Stored profiles keyed by <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid, string, string), ViewerLoyaltyProfile> _profiles = [];

        /// <summary>
        /// Seeds a profile for lookup.
        /// </summary>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes keys to lowercase invariant.")]
        public void SeedProfile(ViewerLoyaltyProfile profile) =>
            this._profiles[(profile.WorkspaceId, profile.PlatformId.Trim().ToLowerInvariant(), profile.PlatformUserId.Trim().ToLowerInvariant())] = profile;

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault((workspaceId, platformId, platformUserId)));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.LastKnownLogin, login, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
