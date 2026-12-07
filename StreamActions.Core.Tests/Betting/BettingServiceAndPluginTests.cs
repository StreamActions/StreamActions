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
using StreamActions.Core.Betting;
using StreamActions.Core.Configuration;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Localization;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Betting;

/// <summary>
/// Comprehensive unit tests for <see cref="BettingService"/>, <see cref="BettingAutoLockParticipant"/>,
/// <see cref="BetCommandHandler"/>, and <see cref="BettingPlugin"/>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit Test Case Naming")]
public sealed class BettingServiceAndPluginTests
{
    #region OpenPoolAsync

    /// <summary>
    /// Verifies that <see cref="BettingService.OpenPoolAsync"/> generates unique slugs, assigns 1-based option numbers,
    /// sets <see cref="WorkspaceBettingPool.LocksAtUtc"/>, and publishes <see cref="BettingPoolUpdatedEvent"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "OpenPoolAsync")]
    public async Task OpenPoolAsync_WithValidOptionsAndLockDuration_CreatesPoolAndPublishesEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryBettingStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        TaskCompletionSource<BettingPoolUpdatedEvent> eventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<BettingPoolUpdatedEvent>((evt, cancellationToken) =>
        {
            _ = eventTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        BettingService service = new(store, eventBus: eventBus, timeProvider: fakeTime);

        WorkspaceBettingPool pool1 = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Match Winner",
            [new("Team Red"), new("Team Blue")],
            MinBetPoints: 10,
            MaxBetPoints: 500,
            LockDurationSeconds: 90), ct);

        WorkspaceBettingPool pool2 = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Match Winner",
            [new("Yes"), new("No")]), ct);

        _ = pool1.Status.Should().Be(BettingPoolStatus.Open);
        _ = pool1.Slug.Should().Be("match-winner");
        _ = pool2.Slug.Should().Be("match-winner-2");
        _ = pool1.LocksAtUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(90));
        _ = pool1.Options.Select(static o => o.OptionNumber).Should().Equal(1, 2);

        BettingPoolUpdatedEvent published = await eventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = published.PoolId.Should().Be(pool1.Id);
        _ = published.EventType.Should().Be("Opened");
        _ = published.Options.Should().HaveCount(2);
    }

    #endregion

    #region PlaceBetAsync

    /// <summary>
    /// Verifies that <see cref="BettingService.PlaceBetAsync"/> supports integer, <c>all</c>, <c>half</c>, and <c>25%</c>
    /// amount expressions, matches by option number priority or exact case-insensitive label, enforces min/max limits,
    /// Open status, single wager per canonical <see cref="WorkspaceViewerProfile"/> across linked platforms,
    /// and atomic point deduction.
    /// </summary>
    [Fact]
    [Trait("Member", "PlaceBetAsync")]
    public async Task PlaceBetAsync_SupportsAllHalfPercentageLimitsAndCanonicalSingleWager()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryBettingStore store = new();
        InMemoryViewerProfileStore profileStore = new();
        InMemoryViewerIdentityService identityService = new(profileStore);

        Guid aliceId = profileStore.SeedViewer(workspaceId, "twitch", "u_alice", "Alice", points: 1000);
        profileStore.LinkIdentity(workspaceId, aliceId, "discord", "d_alice", "AliceDiscord");
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u_bob", "Bob", points: 400);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u_carol", "Carol", points: 200);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u_dave", "Dave", points: 800);

        BettingService service = new(store, profileStore, identityService, timeProvider: fakeTime);

        // Option 1 is labeled "2" to verify option number priority over label matching.
        WorkspaceBettingPool pool = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Numeric Priority Pool",
            [new("2"), new("Win")],
            MinBetPoints: 20,
            MaxBetPoints: 500), ct);

        // 1. "25%" of 1000 = 250; OptionInput "1" selects Option #1 (labeled "2").
        BettingPlaceBetResult aliceBet = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "1", "25%", "twitch", "u_alice", "Alice", PoolId: pool.Id),
            ct);
        _ = aliceBet.Succeeded.Should().BeTrue();
        _ = aliceBet.AmountPoints.Should().Be(250);
        _ = aliceBet.Option!.OptionNumber.Should().Be(1);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_alice", ct))!.Points.Should().Be(750);

        // Linked Discord identity for Alice cannot place a second wager on the same pool.
        BettingPlaceBetResult aliceDup = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "win", "50", "discord", "d_alice", "AliceDiscord", PoolId: pool.Id),
            ct);
        _ = aliceDup.Succeeded.Should().BeFalse();
        _ = aliceDup.FailureReason.Should().Be("already_bet");

        // 2. "half" of 400 = 200; case-insensitive label "WIN" selects Option #2.
        BettingPlaceBetResult bobBet = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "WIN", "half", "twitch", "u_bob", "Bob", PoolId: pool.Id),
            ct);
        _ = bobBet.Succeeded.Should().BeTrue();
        _ = bobBet.AmountPoints.Should().Be(200);
        _ = bobBet.Option!.OptionNumber.Should().Be(2);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_bob", ct))!.Points.Should().Be(200);

        // 3. "all" of 200 = 200.
        BettingPlaceBetResult carolBet = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "2", "all", "twitch", "u_carol", "Carol", PoolId: pool.Id),
            ct);
        _ = carolBet.Succeeded.Should().BeTrue();
        _ = carolBet.AmountPoints.Should().Be(200);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_carol", ct))!.Points.Should().Be(0);

        // 4. Below min (< 20) and above max (> 500) are rejected without deducting points.
        BettingPlaceBetResult tooLow = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "1", "10", "twitch", "u_dave", "Dave", PoolId: pool.Id),
            ct);
        _ = tooLow.Succeeded.Should().BeFalse();
        _ = tooLow.FailureReason.Should().Be("bet_below_minimum");

        BettingPlaceBetResult tooHigh = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "1", "all", "twitch", "u_dave", "Dave", PoolId: pool.Id),
            ct);
        _ = tooHigh.Succeeded.Should().BeFalse();
        _ = tooHigh.FailureReason.Should().Be("bet_above_maximum");
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u_dave", ct))!.Points.Should().Be(800);

        // 5. Locked pool rejects new bets.
        _ = await service.LockPoolAsync(workspaceId, pool.Id, ct);
        BettingPlaceBetResult afterLock = await service.PlaceBetAsync(
            new BettingPlaceBetRequest(workspaceId, "1", "100", "twitch", "u_dave", "Dave", PoolId: pool.Id),
            ct);
        _ = afterLock.Succeeded.Should().BeFalse();
        _ = afterLock.FailureReason.Should().Be("pool_not_open");
    }

    #endregion

    #region ResolvePoolAsync

    /// <summary>
    /// Verifies <see cref="BettingService.ResolvePoolAsync"/> parimutuel proportional payouts,
    /// <see cref="BettingService.GetPoolSummaryAsync"/> win-to-bet payout ratios, and atomic winner crediting.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolvePoolAsync")]
    public async Task ResolvePoolAsync_ParimutuelMode_ComputesRatiosAndPaysWinnersProportionally()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryBettingStore store = new();
        InMemoryViewerProfileStore profileStore = new();

        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Winner1", points: 100);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u2", "Winner2", points: 200);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u3", "Loser1", points: 700);

        BettingService service = new(store, profileStore);
        WorkspaceBettingPool pool = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Parimutuel Pool",
            [new("Team A"), new("Team B")],
            PayoutMode: BettingPayoutMode.Parimutuel,
            MinBetPoints: 10), ct);

        _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "1", "100", "twitch", "u1", "Winner1", pool.Id), ct);
        _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "1", "200", "twitch", "u2", "Winner2", pool.Id), ct);
        _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "2", "700", "twitch", "u3", "Loser1", pool.Id), ct);

        BettingPoolSummary? summary = await service.GetPoolSummaryAsync(workspaceId, pool.Id, ct);
        _ = summary.Should().NotBeNull();
        _ = summary!.TotalPoolPoints.Should().Be(1000);
        _ = summary.Options[0].WinToBetRatio.Should().Be(3.33m); // 1000 / 300
        _ = summary.Options[1].WinToBetRatio.Should().Be(1.43m); // 1000 / 700

        WorkspaceBettingOption option1 = pool.Options.First(static o => o.OptionNumber == 1);
        BettingResolveResult resolve = await service.ResolvePoolAsync(workspaceId, pool.Id, option1.Id, ct);

        _ = resolve.Succeeded.Should().BeTrue();
        _ = resolve.WinnerCount.Should().Be(2);
        // u1: floor(100 * 1000 / 300) = 333; u2: floor(200 * 1000 / 300) = 666 -> total 999
        _ = resolve.TotalPaidOutPoints.Should().Be(999);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(333);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u2", ct))!.Points.Should().Be(666);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u3", ct))!.Points.Should().Be(0);
    }

    /// <summary>
    /// Verifies <see cref="BettingService.ResolvePoolAsync"/> fixed-odds multiplier payouts and summary ratios.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolvePoolAsync")]
    public async Task ResolvePoolAsync_FixedOddsMode_MultipliesWinningWagersByConfiguredMultiplier()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryBettingStore store = new();
        InMemoryViewerProfileStore profileStore = new();

        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Bettor1", points: 500);
        BettingService service = new(store, profileStore);

        WorkspaceBettingPool pool = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Fixed Odds Pool",
            [new("Underdog", 3.5m), new("Favorite", 1.25m)],
            PayoutMode: BettingPayoutMode.FixedOdds,
            MinBetPoints: 10), ct);

        _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "Underdog", "100", "twitch", "u1", "Bettor1", pool.Id), ct);

        BettingPoolSummary? summary = await service.GetPoolSummaryAsync(workspaceId, pool.Id, ct);
        _ = summary!.Options[0].WinToBetRatio.Should().Be(3.5m);
        _ = summary.Options[1].WinToBetRatio.Should().Be(1.25m);

        WorkspaceBettingOption underdog = pool.Options.First(static o => o.OptionNumber == 1);
        BettingResolveResult resolved = await service.ResolvePoolAsync(workspaceId, pool.Id, underdog.Id, ct);

        _ = resolved.Succeeded.Should().BeTrue();
        _ = resolved.TotalPaidOutPoints.Should().Be(350);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(750);
    }

    #endregion

    #region CancelAndRefundPoolAsync

    /// <summary>
    /// Verifies that <see cref="BettingService.CancelAndRefundPoolAsync"/> atomically refunds all unrefunded wagers,
    /// marks them refunded, transitions the pool to <see cref="BettingPoolStatus.Canceled"/>, and prevents double refunds.
    /// </summary>
    [Fact]
    [Trait("Member", "CancelAndRefundPoolAsync")]
    public async Task CancelAndRefundPoolAsync_RefundsAllUnrefundedWagersAndMarksCanceled()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryBettingStore store = new();
        InMemoryViewerProfileStore profileStore = new();

        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Bettor1", points: 500);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u2", "Bettor2", points: 300);

        BettingService service = new(store, profileStore);
        WorkspaceBettingPool pool = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Cancelable Pool",
            [new("Opt 1"), new("Opt 2")]), ct);

        _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "1", "200", "twitch", "u1", "Bettor1", pool.Id), ct);
        _ = await service.PlaceBetAsync(new BettingPlaceBetRequest(workspaceId, "2", "150", "twitch", "u2", "Bettor2", pool.Id), ct);

        BettingCancelResult cancel = await service.CancelAndRefundPoolAsync(workspaceId, pool.Id, ct);
        _ = cancel.Pool.Status.Should().Be(BettingPoolStatus.Canceled);
        _ = cancel.RefundedCount.Should().Be(2);
        _ = cancel.TotalPointsRefunded.Should().Be(350);
        _ = cancel.Pool.Wagers.Should().OnlyContain(static w => w.IsRefunded);

        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(500);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u2", ct))!.Points.Should().Be(300);

        Func<Task> doubleCancel = async () => _ = await service.CancelAndRefundPoolAsync(workspaceId, pool.Id, ct).ConfigureAwait(false);
        _ = await doubleCancel.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion

    #region BettingAutoLockParticipant

    /// <summary>
    /// Verifies that <see cref="BettingAutoLockParticipant"/> locks open betting pools whose
    /// <see cref="WorkspaceBettingPool.LocksAtUtc"/> deadline has elapsed via <see cref="EngagementTimerWorkerHostedService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BettingAutoLockParticipant")]
    public async Task BettingAutoLockParticipant_WhenLockDeadlineElapsed_LocksPoolAndDispatchesAnnouncement()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryBettingStore store = new();
        BettingService service = new(store, timeProvider: fakeTime);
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
        BettingAutoLockParticipant participant = new(store, service, announcer);
        using EngagementTimerWorkerHostedService worker = new([participant], fakeTime);

        WorkspaceBettingPool pool = await service.OpenPoolAsync(new BettingPoolCreateRequest(
            workspaceId,
            "Timed Lock Pool",
            [new("A"), new("B")],
            LockDurationSeconds: 60), ct);

        _ = (await worker.RunTickAsync(ct)).Should().Be(0);
        _ = (await store.GetByIdAsync(workspaceId, pool.Id, includeDetails: false, ct))!.Status.Should().Be(BettingPoolStatus.Open);

        fakeTime.Advance(TimeSpan.FromSeconds(60));
        _ = (await worker.RunTickAsync(ct)).Should().Be(1);

        WorkspaceBettingPool? locked = await store.GetByIdAsync(workspaceId, pool.Id, includeDetails: false, ct);
        _ = locked!.Status.Should().Be(BettingPoolStatus.Locked);
        _ = locked.LocksAtUtc.Should().BeNull();
        _ = outbound.Messages.Should().ContainSingle(static m => m.Message.Contains("locked", StringComparison.OrdinalIgnoreCase));
    }

    #endregion

    #region BettingPlugin

    /// <summary>
    /// Verifies <see cref="BettingPlugin"/>, <see cref="BetCommandHandler"/> (<c>!bet open|status|lock|win|cancel</c>,
    /// <c>!bet &lt;option&gt; &lt;amount|all|half|25%&gt;</c>), and cycle-free DI resolution in <see cref="ServiceCollectionExtensions"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BettingPlugin")]
    public async Task BettingPlugin_CommandsLocalizationAndCycleFreeDi_WorkEndToEnd()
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
        IEnumerable<IEngagementAutoCloseParticipant> timerParticipants = provider.GetServices<IEngagementAutoCloseParticipant>();

        _ = registry.ResolveByCommandId("bot.bet").Should().NotBeNull();
        _ = pluginManager.Plugins.Should().Contain(static p => p.Id == "core.betting");
        _ = timerParticipants.Should().Contain(static p => p is BettingAutoLockParticipant);

        // Functional command tests with real en-US betting.json localizer.
        InMemoryBettingStore store = new();
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u_viewer", "ViewerOne", points: 400);
        BettingService service = new(store, profileStore);

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheProvider = cacheServices.BuildServiceProvider();
        StreamActionsLocalizer localizer = new(
            cacheProvider.GetRequiredService<HybridCache>(),
            Options.Create(new LocalizationOptions { LocalesDirectory = Path.Combine(AppContext.BaseDirectory, "locales") }),
            NullLogger<StreamActionsLocalizer>.Instance);

        BetCommandHandler handler = new(service, scopeFactory: null, permissionService: null, localizer: localizer);
        PlatformUserIdentity broadcaster = new("twitch", "b1", "Broadcaster", PlatformUserDesignations.Broadcaster);
        PlatformUserIdentity viewer = new("twitch", "u_viewer", "ViewerOne", PlatformUserDesignations.None);

        // Non-manager cannot run !bet open.
        BuiltInCommandContext deniedCtx = CreateCommandContext(workspaceId, viewer, "bet", ["open", "Title", "|", "A", "|", "B"], localizer);
        await handler.ExecuteAsync(deniedCtx, ct);
        _ = deniedCtx.Result?.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Broadcaster opens pool via !bet open.
        BuiltInCommandContext openCtx = CreateCommandContext(workspaceId, broadcaster, "bet", ["open", "Final", "Boss", "|", "Win", "|", "Lose"], localizer);
        await handler.ExecuteAsync(openCtx, ct);
        _ = openCtx.SentResponses.Should().ContainSingle(static r => r.Contains("is now open", StringComparison.Ordinal));

        // Viewer bets half (200) on option 1.
        BuiltInCommandContext betCtx = CreateCommandContext(workspaceId, viewer, "bet", ["1", "half"], localizer);
        await handler.ExecuteAsync(betCtx, ct);
        _ = betCtx.SentResponses.Should().ContainSingle(static r => r.Contains("bet 200 points on #1 Win", StringComparison.Ordinal));

        // Viewer checks !bet status.
        BuiltInCommandContext statusCtx = CreateCommandContext(workspaceId, viewer, "bet", [], localizer);
        await handler.ExecuteAsync(statusCtx, ct);
        _ = statusCtx.SentResponses.Should().ContainSingle(static r => r.Contains("Final Boss", StringComparison.Ordinal));

        // Broadcaster locks and resolves winner.
        BuiltInCommandContext lockCtx = CreateCommandContext(workspaceId, broadcaster, "bet", ["lock"], localizer);
        await handler.ExecuteAsync(lockCtx, ct);
        _ = lockCtx.SentResponses.Should().ContainSingle(static r => r.Contains("is now locked", StringComparison.Ordinal));

        BuiltInCommandContext winCtx = CreateCommandContext(workspaceId, broadcaster, "bet", ["win", "Win"], localizer);
        await handler.ExecuteAsync(winCtx, ct);
        _ = winCtx.SentResponses.Should().ContainSingle(static r => r.Contains("Winner: #1 Win", StringComparison.Ordinal));
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> for testing <see cref="BetCommandHandler"/>.
    /// </summary>
    private static BuiltInCommandContext CreateCommandContext(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string trigger,
        IReadOnlyList<string> args,
        IStreamActionsLocalizer localizer) =>
        new(
            new StubChatInvocation(workspaceId, actor, trigger, args),
            "bot.bet",
            trigger,
            isSubCommandInvocation: false,
            args,
            string.Join(' ', args),
            actorIdentity: actor,
            localizer: localizer);

    /// <summary>
    /// In-memory <see cref="IBettingStore"/> for unit tests.
    /// </summary>
    private sealed class InMemoryBettingStore : IBettingStore
    {
        /// <summary>
        /// Stored betting pools keyed by pool identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceBettingPool> _pools = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetByIdAsync(Guid workspaceId, Guid poolId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.TryGetValue(poolId, out WorkspaceBettingPool? p) && p.WorkspaceId == workspaceId ? ClonePool(p) : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase)) is { } match ? ClonePool(match) : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.Values
                .Where(p => p.WorkspaceId == workspaceId && p.Status is BettingPoolStatus.Open or BettingPoolStatus.Locked)
                .OrderBy(static p => p.Status)
                .ThenByDescending(static p => p.CreatedAtUtc)
                .FirstOrDefault() is { } match ? ClonePool(match) : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([.. this._pools.Values
                .Where(p => p.WorkspaceId == workspaceId && (includeClosed || p.Status is BettingPoolStatus.Open or BettingPoolStatus.Locked))
                .OrderBy(static p => p.Status)
                .ThenByDescending(static p => p.CreatedAtUtc)
                .Select(ClonePool)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._pools.Values.Where(p => p.WorkspaceId == workspaceId).Select(static p => p.Slug)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool> UpsertPoolAsync(WorkspaceBettingPool pool, bool replaceOptions = false, CancellationToken cancellationToken = default)
        {
            WorkspaceBettingPool copy = ClonePool(pool);
            this._pools[copy.Id] = copy;
            return ValueTask.FromResult(ClonePool(copy));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingWager> AddWagerAsync(WorkspaceBettingWager wager, CancellationToken cancellationToken = default)
        {
            WorkspaceBettingPool pool = this._pools[wager.PoolId];
            WorkspaceBettingWager copy = CloneWager(wager);
            pool.Wagers.Add(copy);
            return ValueTask.FromResult(CloneWager(copy));
        }

        /// <inheritdoc/>
        public ValueTask UpdateWagersAsync(IReadOnlyList<WorkspaceBettingWager> wagers, CancellationToken cancellationToken = default)
        {
            foreach (WorkspaceBettingWager updated in wagers)
            {
                if (this._pools.TryGetValue(updated.PoolId, out WorkspaceBettingPool? pool))
                {
                    WorkspaceBettingWager? existing = pool.Wagers.FirstOrDefault(w => w.Id == updated.Id);
                    if (existing is not null)
                    {
                        existing.PayoutPoints = updated.PayoutPoints;
                        existing.IsRefunded = updated.IsRefunded;
                        existing.UpdatedAtUtc = updated.UpdatedAtUtc;
                    }
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> GetOpenPoolsWithDueLocksAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([.. this._pools.Values
                .Where(p => p.Status == BettingPoolStatus.Open && p.LocksAtUtc.HasValue && p.LocksAtUtc.Value <= utcNow)
                .Select(ClonePool)]);

        /// <inheritdoc/>
        public ValueTask<bool> DeletePoolAsync(Guid workspaceId, Guid poolId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._pools.TryGetValue(poolId, out WorkspaceBettingPool? p) && p.WorkspaceId == workspaceId && this._pools.Remove(poolId));

        /// <summary>
        /// Clones a pool snapshot.
        /// </summary>
        private static WorkspaceBettingPool ClonePool(WorkspaceBettingPool p)
        {
            WorkspaceBettingPool copy = new()
            {
                Id = p.Id,
                WorkspaceId = p.WorkspaceId,
                Title = p.Title,
                Slug = p.Slug,
                Status = p.Status,
                PayoutMode = p.PayoutMode,
                MinBetPoints = p.MinBetPoints,
                MaxBetPoints = p.MaxBetPoints,
                LockDurationSeconds = p.LockDurationSeconds,
                LocksAtUtc = p.LocksAtUtc,
                WinningOptionId = p.WinningOptionId,
                CreatedAtUtc = p.CreatedAtUtc,
                UpdatedAtUtc = p.UpdatedAtUtc,
                LockedAtUtc = p.LockedAtUtc,
                ResolvedAtUtc = p.ResolvedAtUtc,
            };
            foreach (WorkspaceBettingOption o in p.Options.OrderBy(static x => x.OptionNumber))
            {
                copy.Options.Add(new WorkspaceBettingOption
                {
                    Id = o.Id,
                    WorkspaceId = o.WorkspaceId,
                    PoolId = o.PoolId,
                    OptionNumber = o.OptionNumber,
                    Label = o.Label,
                    NormalizedLabel = o.NormalizedLabel,
                    FixedOddsMultiplier = o.FixedOddsMultiplier,
                });
            }

            foreach (WorkspaceBettingWager w in p.Wagers)
            {
                copy.Wagers.Add(CloneWager(w));
            }

            return copy;
        }

        /// <summary>
        /// Clones a wager snapshot.
        /// </summary>
        private static WorkspaceBettingWager CloneWager(WorkspaceBettingWager w) => new()
        {
            Id = w.Id,
            WorkspaceId = w.WorkspaceId,
            PoolId = w.PoolId,
            OptionId = w.OptionId,
            ViewerProfileId = w.ViewerProfileId,
            PlatformId = w.PlatformId,
            PlatformUserId = w.PlatformUserId,
            DisplayName = w.DisplayName,
            AmountPoints = w.AmountPoints,
            PayoutPoints = w.PayoutPoints,
            IsRefunded = w.IsRefunded,
            PlacedAtUtc = w.PlacedAtUtc,
            UpdatedAtUtc = w.UpdatedAtUtc,
        };
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> supporting linked identities and point operations.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tests normalize keys in lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Profiles keyed by canonical identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Platform identity index mapping to canonical profile identifier.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), Guid> _identityMap = [];

        /// <summary>
        /// Seeds a viewer profile with an initial points balance.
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
        /// Links a secondary platform identity to an existing canonical profile.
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
    /// Stub <see cref="ICommandInvocation"/> for command handler testing.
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

