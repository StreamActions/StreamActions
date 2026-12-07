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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Localization;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Minigames;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Minigames;

/// <summary>
/// Comprehensive unit tests for <see cref="MinigameService"/>, <see cref="AdventureAutoResolveParticipant"/>,
/// <see cref="CryptoMinigameRandomSource"/>, <see cref="MinigamesPlugin"/>, and all five minigame command handlers.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit Test Case Naming")]
public sealed class MinigameServiceAndPluginTests
{
    #region PlayRollAsync

    /// <summary>
    /// Verifies <see cref="MinigameService.PlayRollAsync"/> dice bounds, doubles bonus payout,
    /// cost deduction, and <see cref="FakeTimeProvider"/>-driven per-viewer cooldown enforcement.
    /// </summary>
    [Fact]
    [Trait("Member", "PlayRollAsync")]
    public async Task PlayRollAsync_WhenDoublesAndCooldown_AwardsBonusAndEnforcesFakeTimeCooldown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryMinigameSettingsStore settingsStore = new(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            RollCooldownSeconds = 30,
            RollCostPoints = 10,
            RollMaxSides = 6,
            RollDoublesBonusPoints = 50,
        });
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Roller", points: 100);
        SequenceRandomSource random = new([4, 4, 2, 5]);

        MinigameService service = new(settingsStore, profileStore, randomSource: random, timeProvider: fakeTime);

        MinigameRollResult first = await service.PlayRollAsync(workspaceId, "twitch", "u1", "Roller", ct);
        _ = first.Succeeded.Should().BeTrue();
        _ = first.IsDoubles.Should().BeTrue();
        _ = first.Die1.Should().Be(4);
        _ = first.Die2.Should().Be(4);
        _ = first.PayoutPoints.Should().Be(50);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(140); // 100 - 10 + 50

        // Immediate retry hits 30s cooldown.
        MinigameRollResult blocked = await service.PlayRollAsync(workspaceId, "twitch", "u1", "Roller", ct);
        _ = blocked.Succeeded.Should().BeFalse();
        _ = blocked.FailureReason.Should().Be("cooldown_active");
        _ = blocked.CooldownRemainingSeconds.Should().Be(30);

        // Advance past cooldown -> non-doubles roll.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        MinigameRollResult second = await service.PlayRollAsync(workspaceId, "twitch", "u1", "Roller", ct);
        _ = second.Succeeded.Should().BeTrue();
        _ = second.IsDoubles.Should().BeFalse();
        _ = second.PayoutPoints.Should().Be(0);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(130);
    }

    #endregion

    #region PlaySlotAsync

    /// <summary>
    /// Verifies <see cref="MinigameService.PlaySlotAsync"/> jackpot (3-of-a-kind), pair (2-of-a-kind),
    /// miss payouts, and per-viewer cooldowns.
    /// </summary>
    [Fact]
    [Trait("Member", "PlaySlotAsync")]
    public async Task PlaySlotAsync_JackpotPairAndMiss_CalculatesMultiplierPayoutsAndCooldown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryMinigameSettingsStore settingsStore = new(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            SlotCooldownSeconds = 20,
            SlotCostPoints = 10,
            SlotJackpotMultiplier = 10,
            SlotPairMultiplier = 2,
        });
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Spinner", points: 100);

        SequenceRandomSource random = new([5, 5, 5, 1, 1, 2, 0, 1, 2]);
        MinigameService service = new(settingsStore, profileStore, randomSource: random, timeProvider: fakeTime);

        // 1. Jackpot: 100 - 10 + 100 = 190
        MinigameSlotResult jackpot = await service.PlaySlotAsync(workspaceId, "twitch", "u1", "Spinner", ct);
        _ = jackpot.Succeeded.Should().BeTrue();
        _ = jackpot.IsJackpot.Should().BeTrue();
        _ = jackpot.IsPair.Should().BeFalse();
        _ = jackpot.PayoutPoints.Should().Be(100);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(190);

        // Cooldown active.
        _ = (await service.PlaySlotAsync(workspaceId, "twitch", "u1", "Spinner", ct)).FailureReason.Should().Be("cooldown_active");

        // 2. Pair: 190 - 10 + 20 = 200
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        MinigameSlotResult pair = await service.PlaySlotAsync(workspaceId, "twitch", "u1", "Spinner", ct);
        _ = pair.Succeeded.Should().BeTrue();
        _ = pair.IsJackpot.Should().BeFalse();
        _ = pair.IsPair.Should().BeTrue();
        _ = pair.PayoutPoints.Should().Be(20);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(200);

        // 3. Miss: 200 - 10 = 190
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        MinigameSlotResult miss = await service.PlaySlotAsync(workspaceId, "twitch", "u1", "Spinner", ct);
        _ = miss.Succeeded.Should().BeTrue();
        _ = miss.IsJackpot.Should().BeFalse();
        _ = miss.IsPair.Should().BeFalse();
        _ = miss.PayoutPoints.Should().Be(0);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(190);
    }

    #endregion

    #region PlayRouletteAsync

    /// <summary>
    /// Verifies <see cref="MinigameService.PlayRouletteAsync"/> survival rewards vs elimination
    /// across <c>RouletteChambers</c> and cooldown tracking.
    /// </summary>
    [Fact]
    [Trait("Member", "PlayRouletteAsync")]
    public async Task PlayRouletteAsync_SurvivalAndElimination_CreditsOnlyOnSurvival()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryMinigameSettingsStore settingsStore = new(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            RouletteCooldownSeconds = 60,
            RouletteChambers = 6,
            RouletteSurvivalRewardPoints = 25,
        });
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Player", points: 10);

        // Chamber 3 -> survive; chamber 0 -> eliminated.
        SequenceRandomSource random = new([3, 0]);
        MinigameService service = new(settingsStore, profileStore, randomSource: random, timeProvider: fakeTime);

        MinigameRouletteResult survived = await service.PlayRouletteAsync(workspaceId, "twitch", "u1", "Player", ct);
        _ = survived.Succeeded.Should().BeTrue();
        _ = survived.Eliminated.Should().BeFalse();
        _ = survived.RewardPoints.Should().Be(25);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(35);

        fakeTime.Advance(TimeSpan.FromSeconds(60));
        MinigameRouletteResult eliminated = await service.PlayRouletteAsync(workspaceId, "twitch", "u1", "Player", ct);
        _ = eliminated.Succeeded.Should().BeTrue();
        _ = eliminated.Eliminated.Should().BeTrue();
        _ = eliminated.RewardPoints.Should().Be(0);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(35);
    }

    #endregion

    #region PlayEightBallAsync

    /// <summary>
    /// Verifies <see cref="MinigameService.PlayEightBallAsync"/> reads localized 8-Ball responses from
    /// <see cref="IStreamActionsLocalizer"/> (<c>minigames.json</c> + workspace overrides) and enforces cooldowns.
    /// </summary>
    [Fact]
    [Trait("Member", "PlayEightBallAsync")]
    public async Task PlayEightBallAsync_UsesLocalizedResponsesAndEnforcesCooldown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kvStore = new();
        kvStore.SetString(workspaceId, "i18n", "minigames", "responses.eightBall.1", "Custom localized oracle says YES!");

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheProvider = cacheServices.BuildServiceProvider();
        StreamActionsLocalizer localizer = new(
            cacheProvider.GetRequiredService<HybridCache>(),
            Options.Create(new LocalizationOptions { LocalesDirectory = Path.Combine(AppContext.BaseDirectory, "locales") }),
            NullLogger<StreamActionsLocalizer>.Instance,
            keyValueStore: kvStore);

        SequenceRandomSource random = new([0]);
        MinigameService service = new(
            localizer: localizer,
            randomSource: random,
            timeProvider: fakeTime);

        MinigameEightBallResult missingQ = await service.PlayEightBallAsync(workspaceId, "twitch", "u1", "Asker", "   ", ct);
        _ = missingQ.Succeeded.Should().BeFalse();
        _ = missingQ.FailureReason.Should().Be("missing_question");

        MinigameEightBallResult reply = await service.PlayEightBallAsync(workspaceId, "twitch", "u1", "Asker", "Will we win?", ct);
        _ = reply.Succeeded.Should().BeTrue();
        _ = reply.Answer.Should().Be("Custom localized oracle says YES!");

        MinigameEightBallResult onCooldown = await service.PlayEightBallAsync(workspaceId, "twitch", "u1", "Asker", "Again?", ct);
        _ = onCooldown.Succeeded.Should().BeFalse();
        _ = onCooldown.FailureReason.Should().Be("cooldown_active");
    }

    #endregion

    #region Adventure

    /// <summary>
    /// Verifies multiplayer <c>!adventure</c> join window, canonical cross-platform dedup, atomic point deduction,
    /// <see cref="AdventureAutoResolveParticipant"/> timer resolution with localized story templates,
    /// chat announcement via <see cref="IEngagementAnnouncementDispatcher"/>, and workspace adventure cooldown.
    /// </summary>
    [Fact]
    [Trait("Member", "Adventure")]
    public async Task Adventure_MultiplayerJoinDedupLocalizedStoryAnnouncementAndCooldown_WorkEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryMinigameSettingsStore settingsStore = new(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            AdventureJoinWindowSeconds = 60,
            AdventureCooldownSeconds = 180,
            AdventureMinBetPoints = 10,
            AdventureMaxBetPoints = 1000,
            AdventureWinChancePercent = 55,
            AdventurePayoutMultiplier = 2.0m,
        });
        InMemoryViewerProfileStore profileStore = new();
        InMemoryViewerIdentityService identityService = new(profileStore);

        Guid aliceId = profileStore.SeedViewer(workspaceId, "twitch", "u_alice", "Alice", points: 500);
        profileStore.LinkIdentity(workspaceId, aliceId, "discord", "d_alice", "AliceDiscord");
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u_bob", "Bob", points: 300);

        InMemoryWorkspaceKeyValueStore kvStore = new();
        kvStore.SetString(workspaceId, "i18n", "minigames", "responses.adventure.win.1", "CUSTOM WIN: {1} won {2} pts ({3} heroes)!");

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheProvider = cacheServices.BuildServiceProvider();
        StreamActionsLocalizer localizer = new(
            cacheProvider.GetRequiredService<HybridCache>(),
            Options.Create(new LocalizationOptions { LocalesDirectory = Path.Combine(AppContext.BaseDirectory, "locales") }),
            NullLogger<StreamActionsLocalizer>.Instance,
            keyValueStore: kvStore);

        InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Platforms[workspaceId] =
        [
            new WorkspacePlatform
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = "twitch",
                PlatformChannelId = "chan-1",
                Role = PlatformRole.Primary,
            },
        ];
        RecordingOutboundDispatcher outbound = new();
        EngagementAnnouncementDispatcher announcer = new(outbound, workspaceStore);

        // Roll 10 (< 55 => win), story index 0 => adventure.win.1 (custom override).
        SequenceRandomSource random = new([10, 0]);
        MinigameService service = new(settingsStore, profileStore, identityService, localizer, announcer, random, fakeTime);
        AdventureAutoResolveParticipant participant = new(service);
        using EngagementTimerWorkerHostedService worker = new([participant], fakeTime);

        // Alice starts lobby with 100 points.
        MinigameAdventureJoinResult join1 = await service.JoinOrStartAdventureAsync(workspaceId, "twitch", "u_alice", "Alice", 100, ct);
        _ = join1.Succeeded.Should().BeTrue();
        _ = join1.StartedNewLobby.Should().BeTrue();
        _ = join1.ParticipantCount.Should().Be(1);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_alice", ct))!.Points.Should().Be(400);

        // Alice cannot double-join via linked Discord account.
        MinigameAdventureJoinResult dupJoin = await service.JoinOrStartAdventureAsync(workspaceId, "discord", "d_alice", "AliceDiscord", 50, ct);
        _ = dupJoin.Succeeded.Should().BeFalse();
        _ = dupJoin.FailureReason.Should().Be("already_joined");

        // Bob joins lobby with 200 points.
        MinigameAdventureJoinResult join2 = await service.JoinOrStartAdventureAsync(workspaceId, "twitch", "u_bob", "Bob", 200, ct);
        _ = join2.Succeeded.Should().BeTrue();
        _ = join2.StartedNewLobby.Should().BeFalse();
        _ = join2.ParticipantCount.Should().Be(2);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_bob", ct))!.Points.Should().Be(100);

        // Not due yet at +30s.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await worker.RunTickAsync(ct)).Should().Be(0);

        // Due at +60s -> resolves!
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await worker.RunTickAsync(ct)).Should().Be(1);

        // Alice: 400 + 200 = 600; Bob: 100 + 400 = 500.
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_alice", ct))!.Points.Should().Be(600);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_bob", ct))!.Points.Should().Be(500);
        _ = outbound.Messages.Should().ContainSingle(static m => m.Message == "CUSTOM WIN: Alice, Bob won 600 pts (2 heroes)!");

        // Workspace adventure cooldown active for 180s.
        MinigameAdventureJoinResult cooldownBlocked = await service.JoinOrStartAdventureAsync(workspaceId, "twitch", "u_alice", "Alice", 50, ct);
        _ = cooldownBlocked.Succeeded.Should().BeFalse();
        _ = cooldownBlocked.FailureReason.Should().Be("cooldown_active");
        _ = cooldownBlocked.CooldownRemainingSeconds.Should().Be(180);

        // After 180s, a new adventure can start.
        fakeTime.Advance(TimeSpan.FromSeconds(180));
        MinigameAdventureJoinResult restarted = await service.JoinOrStartAdventureAsync(workspaceId, "twitch", "u_alice", "Alice", 50, ct);
        _ = restarted.Succeeded.Should().BeTrue();
        _ = restarted.StartedNewLobby.Should().BeTrue();
    }

    /// <summary>
    /// Verifies <see cref="CryptoMinigameRandomSource"/> produces values strictly within the requested bounds.
    /// </summary>
    [Fact]
    [Trait("Member", "CryptoMinigameRandomSource")]
    public void CryptoMinigameRandomSource_ReturnsInRangeValues()
    {
        for (int i = 0; i < 50; i++)
        {
            int val = CryptoMinigameRandomSource.Instance.NextInt(1, 7);
            _ = val.Should().BeInRange(1, 6);
        }
    }

    #endregion

    #region MinigamesPlugin

    /// <summary>
    /// Verifies <see cref="MinigamesPlugin"/> registration, all five command handlers (<c>!roll</c>, <c>!slot</c>,
    /// <c>!roulette</c>, <c>!8ball</c>, <c>!adventure</c>), and cycle-free DI resolution.
    /// </summary>
    [Fact]
    [Trait("Member", "MinigamesPlugin")]
    public async Task MinigamesPlugin_CommandHandlersAndCycleFreeDi_WorkEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(config);

        using ServiceProvider provider = services.BuildServiceProvider();
        IBuiltInCommandRegistry registry = provider.GetRequiredService<IBuiltInCommandRegistry>();
        IPluginManager pluginManager = provider.GetRequiredService<IPluginManager>();

        _ = pluginManager.Plugins.Should().Contain(static p => p.Id == "core.minigames");
        _ = registry.ResolveByCommandId("bot.roll").Should().NotBeNull();
        _ = registry.ResolveByCommandId("bot.slot").Should().NotBeNull();
        _ = registry.ResolveByCommandId("bot.roulette").Should().NotBeNull();
        _ = registry.ResolveByCommandId("bot.8ball").Should().NotBeNull();
        _ = registry.ResolveByCommandId("bot.adventure").Should().NotBeNull();
        _ = provider.GetServices<IEngagementAutoCloseParticipant>().Should().Contain(static p => p is AdventureAutoResolveParticipant);

        InMemoryMinigameSettingsStore settingsStore = new(new WorkspaceMinigameSettings { WorkspaceId = workspaceId });
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Gamer", points: 500);

        SequenceRandomSource random = new([3, 3, 2, 2, 2, 1, 0, 0]);
        MinigameService service = new(settingsStore, profileStore, randomSource: random);
        PlatformUserIdentity actor = new("twitch", "u1", "Gamer", PlatformUserDesignations.None);

        BuiltInCommandContext rollCtx = CreateCommandContext(workspaceId, actor, "bot.roll", "roll", []);
        BuiltInCommandContext slotCtx = CreateCommandContext(workspaceId, actor, "bot.slot", "slot", []);
        BuiltInCommandContext rouletteCtx = CreateCommandContext(workspaceId, actor, "bot.roulette", "roulette", []);
        BuiltInCommandContext eightBallCtx = CreateCommandContext(workspaceId, actor, "bot.8ball", "8ball", ["Will", "I", "win?"]);
        BuiltInCommandContext adventureCtx = CreateCommandContext(workspaceId, actor, "bot.adventure", "adventure", ["100"]);

        await new RollCommandHandler(service).ExecuteAsync(rollCtx, ct);
        await new SlotCommandHandler(service).ExecuteAsync(slotCtx, ct);
        await new RouletteCommandHandler(service).ExecuteAsync(rouletteCtx, ct);
        await new EightBallCommandHandler(service).ExecuteAsync(eightBallCtx, ct);
        await new AdventureCommandHandler(service).ExecuteAsync(adventureCtx, ct);

        _ = rollCtx.SentResponses.Should().ContainSingle(static s => s.Contains("DOUBLES!", StringComparison.Ordinal));
        _ = slotCtx.SentResponses.Should().ContainSingle(static s => s.Contains("JACKPOT!", StringComparison.Ordinal));
        _ = rouletteCtx.SentResponses.Should().ContainSingle(static s => s.Contains("survived roulette", StringComparison.Ordinal));
        _ = eightBallCtx.SentResponses.Should().ContainSingle(static s => s.Contains("Magic 8-Ball says:", StringComparison.Ordinal));
        _ = adventureCtx.SentResponses.Should().ContainSingle(static s => s.Contains("started a multiplayer adventure", StringComparison.Ordinal));
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for minigame command handler tests.
    /// </summary>
    private static BuiltInCommandContext CreateCommandContext(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string commandId,
        string trigger,
        IReadOnlyList<string> args) =>
        new(
            new StubChatInvocation(workspaceId, actor, trigger, args),
            commandId,
            trigger,
            isSubCommandInvocation: false,
            args,
            string.Join(' ', args),
            actorIdentity: actor);

    /// <summary>
    /// Deterministic sequence <see cref="IMinigameRandomSource"/> for unit tests.
    /// </summary>
    private sealed class SequenceRandomSource(IReadOnlyList<int> values) : IMinigameRandomSource
    {
        /// <summary>
        /// Current read index.
        /// </summary>
        private int _index;

        /// <inheritdoc/>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            int raw = values[this._index % values.Count];
            this._index++;
            return Math.Clamp(raw, minInclusive, maxExclusive - 1);
        }
    }

    /// <summary>
    /// In-memory <see cref="IMinigameSettingsStore"/>.
    /// </summary>
    private sealed class InMemoryMinigameSettingsStore(WorkspaceMinigameSettings? initial = null) : IMinigameSettingsStore
    {
        /// <summary>
        /// Stored settings per workspace.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceMinigameSettings> _items = initial is not null
            ? new Dictionary<Guid, WorkspaceMinigameSettings> { [initial.WorkspaceId] = initial }
            : [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceMinigameSettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceMinigameSettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.GetValueOrDefault(workspaceId) ?? new WorkspaceMinigameSettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<WorkspaceMinigameSettings> UpsertAsync(WorkspaceMinigameSettings settings, CancellationToken cancellationToken = default)
        {
            this._items[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceKeyValueStore"/> supporting localization overrides.
    /// </summary>
    private sealed class InMemoryWorkspaceKeyValueStore : IWorkspaceKeyValueStore
    {
        /// <summary>
        /// Stored string entries.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string Table, string Section, string Key), string> _strings = [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this._strings.TryGetValue((workspaceId, table, section, variable), out string? val) ? val : defaultValue);

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0L, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0f, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0d, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            this._strings[(workspaceId, table, section, variable)] = value?.ToString() ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <summary>
        /// Synchronous helper for seeding string overrides.
        /// </summary>
        public void SetString(Guid workspaceId, string table, string section, string key, string value) =>
            this._strings[(workspaceId, table, section, key)] = value;

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1L, CancellationToken ct = default) =>
            ValueTask.FromResult(delta);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
            ValueTask.FromResult(this._strings.Remove((workspaceId, table, section, variable)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._strings.Keys.Where(k => k.WorkspaceId == workspaceId && k.Table == table && k.Section == section).Select(static k => k.Key)]);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tests normalize keys in lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Profiles keyed by canonical ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity lookup map.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), Guid> _identityMap = [];

        /// <summary>
        /// Seeds a viewer profile.
        /// </summary>
        public Guid SeedViewer(Guid workspaceId, string platformId, string userId, string displayName, long points)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            Guid profileId = Guid.CreateVersion7();
            WorkspaceViewerProfile profile = new()
            {
                Id = profileId,
                WorkspaceId = workspaceId,
                LastKnownLogin = displayName.ToLowerInvariant(),
                LastKnownDisplayName = displayName,
                Points = points,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            profile.Identities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileId,
                PlatformId = normP,
                PlatformUserId = normU,
                DisplayName = displayName,
                IsPrimary = true,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });
            this._profiles[profileId] = profile;
            this._identityMap[(workspaceId, normP, normU)] = profileId;
            return profileId;
        }

        /// <summary>
        /// Links a secondary identity to an existing profile.
        /// </summary>
        public void LinkIdentity(Guid workspaceId, Guid profileId, string platformId, string userId, string displayName)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            this._profiles[profileId].Identities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileId,
                PlatformId = normP,
                PlatformUserId = normU,
                DisplayName = displayName,
                IsPrimary = false,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });
            this._identityMap[(workspaceId, normP, normU)] = profileId;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            !this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid profileId)
            || !this._profiles.TryGetValue(profileId, out WorkspaceViewerProfile? profile)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(profile.Id, workspaceId, platformId, platformUserId, profile.LastKnownLogin, profile.LastKnownDisplayName, profile.Points, 0L, 0L, profile.UpdatedAtUtc));

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (cost == 0L)
            {
                return ValueTask.FromResult(true);
            }

            if (!this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid profileId)
                || !this._profiles.TryGetValue(profileId, out WorkspaceViewerProfile? profile)
                || profile.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            profile.Points -= cost;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid profileId = this._identityMap[(workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())];
            WorkspaceViewerProfile profile = this._profiles[profileId];
            profile.Points += delta;
            return ValueTask.FromResult(new ViewerLoyaltyProfile(profile.Id, workspaceId, platformId, platformUserId, profile.LastKnownLogin, profile.LastKnownDisplayName, profile.Points, 0L, 0L, profile.UpdatedAtUtc));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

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

    /// <summary>
    /// In-memory <see cref="IViewerIdentityService"/> delegating to <see cref="InMemoryViewerProfileStore"/>.
    /// </summary>
    private sealed class InMemoryViewerIdentityService(InMemoryViewerProfileStore profileStore) : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            profileStore.GetIdentitiesAsync(workspaceId, viewerProfileId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            profileStore.ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken);
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceStore"/> supplying attached platforms.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the platforms dictionary keyed by workspace ID.
        /// </summary>
        public Dictionary<Guid, List<WorkspacePlatform>> Platforms { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>(this.Platforms.GetValueOrDefault(workspaceId) ?? []);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> capturing enqueued messages.
    /// </summary>
    private sealed class RecordingOutboundDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets the captured outbound messages.
        /// </summary>
        public List<OutboundChatMessage> Messages { get; } = [];

        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="ICommandInvocation"/>.
    /// </summary>
    private sealed class StubChatInvocation(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string trigger,
        IReadOnlyList<string> args) : ICommandInvocation
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId => actor.PlatformId;

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubChatUser(actor.PlatformId, actor.PlatformUserId, actor.Username, actor.Designations);

        /// <inheritdoc/>
        public string RawText => $"!{trigger} {this.RawArguments}".Trim();

        /// <inheritdoc/>
        public string MessageId => "msg-1";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UtcNow;

        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => trigger;

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments { get; } = args;

        /// <inheritdoc/>
        public string RawArguments => string.Join(' ', this.Arguments);

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Metadata { get; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Stub <see cref="IChatUser"/>.
    /// </summary>
    private sealed class StubChatUser(
        string platformId,
        string userId,
        string displayName,
        PlatformUserDesignations designations) : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string PlatformUserId { get; } = userId;

        /// <inheritdoc/>
        public string Username { get; } = displayName;

        /// <inheritdoc/>
        public string DisplayName { get; } = displayName;

        /// <inheritdoc/>
        public PlatformUserDesignations Designations { get; } = designations;
    }
}

