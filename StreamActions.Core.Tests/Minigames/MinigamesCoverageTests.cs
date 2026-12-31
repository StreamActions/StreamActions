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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Minigames;
using StreamActions.Core.Permissions;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Minigames;

/// <summary>
/// Additional unit tests covering failure replies, command handler edge cases, plugin lifecycle,
/// auto-resolve guards, disabled states, and loyalty fallbacks in <c>StreamActions.Core.Minigames</c>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class MinigamesCoverageTests
{
    #region MinigameCommandHelper

    /// <summary>
    /// Verifies <see cref="MinigameCommandHelper.SendFailureReplyAsync"/> formats every known failure code
    /// and applies custom localization templates when available.
    /// </summary>
    [Theory]
    [Trait("Member", "SendFailureReplyAsync")]
    [InlineData("minigames_disabled", "currently disabled")]
    [InlineData("cooldown_active", "wait 12s")]
    [InlineData("insufficient_points", "not have enough loyalty points")]
    [InlineData("already_joined", "already joined")]
    [InlineData("bet_below_minimum", "below the minimum")]
    [InlineData("bet_above_maximum", "exceeds the maximum")]
    [InlineData(null, "error")]
    [InlineData("custom_code", "custom_code")]
    public async Task SendFailureReplyAsync_ForAllReasons_SendsExpectedReply(string? reason, string expectedSubstring)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        BuiltInCommandContext ctx = CreateContext(Guid.CreateVersion7(), "bot.roll", "roll", []);

        await MinigameCommandHelper.SendFailureReplyAsync(ctx, explicitLocalizer: null, reason, cooldownRemainingSeconds: 12, ct);

        _ = ctx.SentResponses.Should().ContainSingle().Which.Should().Contain(expectedSubstring);
    }

    #endregion

    #region CommandHandlers

    /// <summary>
    /// Verifies all five minigame command handlers handle unavailable services, usage prompts,
    /// non-jackpot/miss/eliminated/non-doubles/joined outcomes, username fallbacks, and localization.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task MinigameCommandHandlers_ExecuteAsync_CoverUnavailableUsageOutcomesAndFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        StubLocalizer customLoc = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["minigamesUnavailable"] = "OFFLINE {sender}",
        });

        BuiltInCommandContext rollUnavail = CreateContext(workspaceId, "bot.roll", "roll", []);
        await new RollCommandHandler(localizer: customLoc).ExecuteAsync(rollUnavail, ct);
        _ = rollUnavail.SentResponses.Should().ContainSingle().Which.Should().Be("OFFLINE Alice");

        BuiltInCommandContext slotUnavail = CreateContext(workspaceId, "bot.slot", "slot", []);
        await new SlotCommandHandler(localizer: new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal))).ExecuteAsync(slotUnavail, ct);
        _ = slotUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        BuiltInCommandContext rouletteUnavail = CreateContext(workspaceId, "bot.roulette", "roulette", []);
        await new RouletteCommandHandler().ExecuteAsync(rouletteUnavail, ct);
        _ = rouletteUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        BuiltInCommandContext eightBallUnavail = CreateContext(workspaceId, "bot.8ball", "8ball", ["q?"]);
        await new EightBallCommandHandler().ExecuteAsync(eightBallUnavail, ct);
        _ = eightBallUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        BuiltInCommandContext adventureUnavail = CreateContext(workspaceId, "bot.adventure", "adventure", ["10"]);
        await new AdventureCommandHandler().ExecuteAsync(adventureUnavail, ct);
        _ = adventureUnavail.SentResponses.Should().ContainSingle().Which.Should().Contain("unavailable");

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        InMemoryMinigameSettingsStore settings = new(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            RollCostPoints = 0,
            SlotCostPoints = 0,
            RollCooldownSeconds = 60,
            SlotCooldownSeconds = 60,
            RouletteCooldownSeconds = 60,
            EightBallCooldownSeconds = 60,
            AdventureMinBetPoints = 10,
        });
        InMemoryViewerProfileStore profiles = new();
        _ = profiles.SeedViewer(workspaceId, "twitch", "u1", "Alice", points: 100);
        _ = profiles.SeedViewer(workspaceId, "twitch", "u2", "Bob", points: 100);

        // Roll: 1, 2 (non-doubles). Slot pair: 0, 0, 1. Slot miss: 0, 1, 2. Roulette eliminated: 0. 8ball: 0.
        SequenceRandomSource random = new([1, 2, 0, 0, 1, 0, 1, 2, 0, 0]);
        MinigameService service = new(settings, profiles, randomSource: random, timeProvider: fakeTime);
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IMinigameService>(service);
        using ServiceProvider sp = sc.BuildServiceProvider();

        RollCommandHandler roll = new();
        SlotCommandHandler slot = new();
        RouletteCommandHandler roulette = new();
        EightBallCommandHandler eightBall = new();
        AdventureCommandHandler adventure = new();

        BuiltInCommandContext rollCtx = CreateContext(workspaceId, "bot.roll", "roll", [], userId: "", services: sp);
        await roll.ExecuteAsync(rollCtx, ct);
        _ = rollCtx.SentResponses.Should().ContainSingle().Which.Should().NotContain("DOUBLES");

        BuiltInCommandContext rollCooldown = CreateContext(workspaceId, "bot.roll", "roll", [], userId: "", services: sp);
        await roll.ExecuteAsync(rollCooldown, ct);
        _ = rollCooldown.SentResponses.Should().ContainSingle().Which.Should().Contain("wait");

        BuiltInCommandContext slotPair = CreateContext(workspaceId, "bot.slot", "slot", [], services: sp);
        await slot.ExecuteAsync(slotPair, ct);
        _ = slotPair.SentResponses.Should().ContainSingle().Which.Should().Contain("Pair!");

        BuiltInCommandContext slotCooldown = CreateContext(workspaceId, "bot.slot", "slot", [], services: sp);
        await slot.ExecuteAsync(slotCooldown, ct);
        _ = slotCooldown.SentResponses.Should().ContainSingle().Which.Should().Contain("wait");

        BuiltInCommandContext slotMiss = CreateContext(workspaceId, "bot.slot", "slot", [], userId: "u2", displayName: "Bob", services: sp);
        await slot.ExecuteAsync(slotMiss, ct);
        _ = slotMiss.SentResponses.Should().ContainSingle().Which.Should().Contain("Better luck");

        BuiltInCommandContext rouletteElim = CreateContext(workspaceId, "bot.roulette", "roulette", [], services: sp);
        await roulette.ExecuteAsync(rouletteElim, ct);
        _ = rouletteElim.SentResponses.Should().ContainSingle().Which.Should().Contain("BANG!");

        BuiltInCommandContext rouletteCooldown = CreateContext(workspaceId, "bot.roulette", "roulette", [], services: sp);
        await roulette.ExecuteAsync(rouletteCooldown, ct);
        _ = rouletteCooldown.SentResponses.Should().ContainSingle().Which.Should().Contain("wait");

        BuiltInCommandContext ebUsage = CreateContext(workspaceId, "bot.8ball", "8ball", [], rawArgs: "   ", services: sp);
        await eightBall.ExecuteAsync(ebUsage, ct);
        _ = ebUsage.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext ebFromArgs = CreateContext(workspaceId, "bot.8ball", "8ball", ["Will", "it", "rain?"], rawArgs: "   ", services: sp);
        await eightBall.ExecuteAsync(ebFromArgs, ct);
        _ = ebFromArgs.SentResponses.Should().ContainSingle().Which.Should().Contain("Magic 8-Ball says:");

        BuiltInCommandContext ebCooldown = CreateContext(workspaceId, "bot.8ball", "8ball", ["Again?"], services: sp);
        await eightBall.ExecuteAsync(ebCooldown, ct);
        _ = ebCooldown.SentResponses.Should().ContainSingle().Which.Should().Contain("wait");

        BuiltInCommandContext advUsage = CreateContext(workspaceId, "bot.adventure", "adventure", ["nope"], services: sp);
        await adventure.ExecuteAsync(advUsage, ct);
        _ = advUsage.SentResponses.Should().ContainSingle().Which.Should().Contain("usage:");

        BuiltInCommandContext advStart = CreateContext(workspaceId, "bot.adventure", "adventure", ["20"], services: sp);
        await adventure.ExecuteAsync(advStart, ct);
        _ = advStart.SentResponses.Should().ContainSingle().Which.Should().Contain("started");

        BuiltInCommandContext advDup = CreateContext(workspaceId, "bot.adventure", "adventure", ["20"], services: sp);
        await adventure.ExecuteAsync(advDup, ct);
        _ = advDup.SentResponses.Should().ContainSingle().Which.Should().Contain("already joined");

        BuiltInCommandContext advJoin = CreateContext(workspaceId, "bot.adventure", "adventure", ["20"], userId: "u2", displayName: "Bob", services: sp);
        await adventure.ExecuteAsync(advJoin, ct);
        _ = advJoin.SentResponses.Should().ContainSingle().Which.Should().Contain("joined the adventure");
    }

    #endregion

    #region MinigamesPluginAndParticipant

    /// <summary>
    /// Verifies <see cref="AdventureAutoResolveParticipant.ProcessTimersAsync"/> returns <c>0</c> without a service
    /// and <see cref="MinigamesPlugin"/> handles empty containers, duplicate initialization, and shutdown.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task MinigamesPluginAndParticipant_HandleNullServiceAndIdempotentInit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _ = (await new AdventureAutoResolveParticipant().ProcessTimersAsync(DateTimeOffset.UtcNow, ct)).Should().Be(0);

        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        MinigamesPlugin plugin = new();
        await plugin.InitializeAsync(new StubPluginContext(emptySp), ct);

        BuiltInCommandRegistry cmdReg = new([]);
        PermissionRegistry permReg = new();
        ServiceCollection sc = new();
        _ = sc.AddSingleton<IBuiltInCommandRegistry>(cmdReg);
        _ = sc.AddSingleton<IPermissionRegistry>(permReg);
        _ = sc.AddSingleton<RollCommandHandler>();
        _ = sc.AddSingleton<SlotCommandHandler>();
        _ = sc.AddSingleton<RouletteCommandHandler>();
        _ = sc.AddSingleton<EightBallCommandHandler>();
        _ = sc.AddSingleton<AdventureCommandHandler>();
        using ServiceProvider sp = sc.BuildServiceProvider();

        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        await plugin.ShutdownAsync(ct);

        _ = plugin.Name.Should().Be("Minigames");
        _ = plugin.Version.Should().Be(new Version(1, 0, 0));
        _ = cmdReg.ResolveByCommandId("bot.roll").Should().NotBeNull();
    }

    #endregion

    #region MinigameService

    /// <summary>
    /// Verifies <see cref="MinigameService"/> covers validation errors, disabled minigames, missing loyalty stores,
    /// insufficient points, wager bounds, zero cooldown removal, defeat stories, and linked identity resolution.
    /// </summary>
    [Fact]
    [Trait("Member", "JoinOrStartAdventureAsync")]
    public async Task MinigameService_DisabledErrorsLossAndIdentityFallbacks_WorkAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        // Disabled state across all 5 games.
        MinigameService disabledSvc = new(new InMemoryMinigameSettingsStore(new WorkspaceMinigameSettings { WorkspaceId = workspaceId, IsEnabled = false }), timeProvider: fakeTime);
        _ = (await disabledSvc.PlayRollAsync(workspaceId, "twitch", "u1", "A", ct)).FailureReason.Should().Be("minigames_disabled");
        _ = (await disabledSvc.PlaySlotAsync(workspaceId, "twitch", "u1", "A", ct)).FailureReason.Should().Be("minigames_disabled");
        _ = (await disabledSvc.PlayRouletteAsync(workspaceId, "twitch", "u1", "A", ct)).FailureReason.Should().Be("minigames_disabled");
        _ = (await disabledSvc.PlayEightBallAsync(workspaceId, "twitch", "u1", "A", "Q?", ct)).FailureReason.Should().Be("minigames_disabled");
        _ = (await disabledSvc.JoinOrStartAdventureAsync(workspaceId, "twitch", "u1", "A", 10, ct)).FailureReason.Should().Be("minigames_disabled");

        // Argument validation and missing loyalty store.
        MinigameService noLoyalty = new(new InMemoryMinigameSettingsStore(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            RollCostPoints = 10,
            SlotCostPoints = 10,
            AdventureMinBetPoints = 5,
            AdventureMaxBetPoints = 100,
        }), timeProvider: fakeTime);
        Func<Task> emptyWs = async () => _ = await noLoyalty.PlayRollAsync(Guid.Empty, "twitch", "u1", "A", ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>();
        _ = (await noLoyalty.PlayRollAsync(workspaceId, "twitch", "u1", "A", ct)).FailureReason.Should().Be("loyalty_store_unavailable");
        _ = (await noLoyalty.PlaySlotAsync(workspaceId, "twitch", "u1", "A", ct)).FailureReason.Should().Be("loyalty_store_unavailable");
        _ = (await noLoyalty.JoinOrStartAdventureAsync(workspaceId, "twitch", "u1", "A", 1, ct)).FailureReason.Should().Be("bet_below_minimum");
        _ = (await noLoyalty.JoinOrStartAdventureAsync(workspaceId, "twitch", "u1", "A", 500, ct)).FailureReason.Should().Be("bet_above_maximum");
        _ = (await noLoyalty.JoinOrStartAdventureAsync(workspaceId, "twitch", "u1", "A", 50, ct)).FailureReason.Should().Be("loyalty_store_unavailable");

        // Insufficient points and linked identity loyalty resolution (primary vs first fallback vs empty).
        InMemoryViewerProfileStore profiles = new();
        Guid linkedId = profiles.SeedViewer(workspaceId, "twitch", "tw1", "Linked", points: 100);
        profiles.LinkIdentity(workspaceId, linkedId, "discord", "dc1", "LinkedDC");
        _ = profiles.SeedViewer(workspaceId, "twitch", "broke", "Broke", points: 0);

        InMemoryMinigameSettingsStore cfgStore = new(new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            RollCostPoints = 10,
            SlotCostPoints = 10,
            RollCooldownSeconds = 0,
            RouletteSurvivalRewardPoints = 5,
            AdventureJoinWindowSeconds = 10,
            AdventureCooldownSeconds = 0,
            AdventureWinChancePercent = 0,
            AdventureMinBetPoints = 5,
            AdventureMaxBetPoints = 100,
        });
        MinigameService svc = new(cfgStore, profiles, new NullIdentityService(), new StubLocalizer(new Dictionary<string, string>(StringComparer.Ordinal)), randomSource: new SequenceRandomSource([99, 0, 1]), timeProvider: fakeTime);

        _ = (await svc.PlayRollAsync(workspaceId, "twitch", "broke", "Broke", ct)).FailureReason.Should().Be("insufficient_points");
        _ = (await svc.PlaySlotAsync(workspaceId, "twitch", "broke", "Broke", ct)).FailureReason.Should().Be("insufficient_points");
        _ = (await svc.JoinOrStartAdventureAsync(workspaceId, "twitch", "broke", "Broke", 10, ct)).FailureReason.Should().Be("insufficient_points");

        _ = (await svc.PlayRollAsync(workspaceId, "discord", "dc1", "LinkedDC", ct)).Succeeded.Should().BeTrue();
        _ = (await svc.PlaySlotAsync(workspaceId, "discord", "dc1", "LinkedDC", ct)).Succeeded.Should().BeTrue();
        _ = (await svc.PlayRouletteAsync(workspaceId, "discord", "dc1", "LinkedDC", ct)).Succeeded.Should().BeTrue();
        _ = (await svc.JoinOrStartAdventureAsync(workspaceId, "discord", "dc1", " ", 10, ct)).Succeeded.Should().BeTrue();

        fakeTime.Advance(TimeSpan.FromSeconds(10));
        IReadOnlyList<MinigameAdventureResolutionResult> outcomes = await svc.ResolveDueAdventuresAsync(fakeTime.GetUtcNow(), ct);
        _ = outcomes.Should().ContainSingle().Which.PartySucceeded.Should().BeFalse();

        // Empty identities fallback.
        MinigameService emptyIdSvc = new(cfgStore, new EmptyIdentityProfileStore(), timeProvider: fakeTime);
        _ = (await emptyIdSvc.PlayRollAsync(workspaceId, "twitch", "ghost", "Ghost", ct)).Succeeded.Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for minigame command handler tests.
    /// </summary>
    private static BuiltInCommandContext CreateContext(
        Guid workspaceId,
        string commandId,
        string trigger,
        IReadOnlyList<string> args,
        string? rawArgs = null,
        string userId = "u1",
        string displayName = "Alice",
        IServiceProvider? services = null)
    {
        ChatCommand cmd = CommandTestHarness.CreateChatCommand(
            trigger,
            arguments: args,
            rawArguments: rawArgs,
            userId: userId,
            username: displayName.ToUpperInvariant(),
            displayName: displayName,
            workspaceId: workspaceId);
        PlatformUserIdentity actor = new("twitch", userId, displayName, PlatformUserDesignations.None);
        return new BuiltInCommandContext(cmd, commandId, trigger, false, args, rawArgs ?? cmd.RawArguments, actor, services: services);
    }

    /// <summary>
    /// Deterministic sequence <see cref="IMinigameRandomSource"/>.
    /// </summary>
    private sealed class SequenceRandomSource(IReadOnlyList<int> values) : IMinigameRandomSource
    {
        /// <summary>
        /// Current sequence index.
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
    /// Stub localizer returning configured response templates.
    /// </summary>
    private sealed class StubLocalizer(IReadOnlyDictionary<string, string> templates) : IStreamActionsLocalizer
    {
        /// <summary>
        /// Configured template dictionary.
        /// </summary>
        private readonly IReadOnlyDictionary<string, string> _templates = templates;

        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : key);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._templates.TryGetValue(key, out string? value) ? value : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc/>
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="IPluginContext"/> exposing a service provider.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// In-memory <see cref="IMinigameSettingsStore"/>.
    /// </summary>
    private sealed class InMemoryMinigameSettingsStore(WorkspaceMinigameSettings initial) : IMinigameSettingsStore
    {
        /// <summary>
        /// Stored settings per workspace.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceMinigameSettings> _items = new() { [initial.WorkspaceId] = initial };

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
    /// Identity service always returning null to exercise profile store fallback.
    /// </summary>
    private sealed class NullIdentityService : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Profile store returning an empty identity list and accepting spends.
    /// </summary>
    private sealed class EmptyIdentityProfileStore : IViewerProfileStore
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(Guid.CreateVersion7());
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);
        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => ValueTask.FromResult(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, delta, 0L, 0L, DateTimeOffset.UtcNow));
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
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
    /// In-memory <see cref="IViewerProfileStore"/> supporting linked identities.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Canonical profiles keyed by profile ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity map keyed by workspace, platform, and user ID.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), Guid> _identities = [];

        /// <summary>
        /// Seeds a viewer profile.
        /// </summary>
        public Guid SeedViewer(Guid workspaceId, string platformId, string userId, string displayName, long points)
        {
            Guid profileId = Guid.CreateVersion7();
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            WorkspaceViewerProfile profile = new()
            {
                Id = profileId,
                WorkspaceId = workspaceId,
                LastKnownLogin = normU,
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
            this._identities[(workspaceId, normP, normU)] = profileId;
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
            this._identities[(workspaceId, normP, normU)] = profileId;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));
        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (cost == 0L)
            {
                return ValueTask.FromResult(true);
            }

            if (!this._identities.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id)
                || !this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                || p.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            p.Points -= cost;
            return ValueTask.FromResult(true);
        }
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._identities[(workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())];
            WorkspaceViewerProfile p = this._profiles[id];
            p.Points += delta;
            return ValueTask.FromResult(new ViewerLoyaltyProfile(p.Id, workspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, 0L, 0L, p.UpdatedAtUtc));
        }
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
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
}
