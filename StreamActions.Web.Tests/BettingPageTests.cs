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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Betting;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Hubs;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="Betting"/>, <see cref="DataTableGrid{TItem}.MobileCardTemplate"/>,
/// <see cref="EngagementHub"/>, and <see cref="EngagementHubEventBridge"/>.
/// </summary>
public sealed class BettingPageTests
{
    #region Betting

    /// <summary>
    /// Verifies that <see cref="Betting"/> gates creation and mutation controls on <c>ui.betting.manage</c>
    /// while permitting read-only viewing when only <c>ui.betting.view</c> is granted, and denies access when neither is granted.
    /// </summary>
    [Fact]
    [Trait("Member", "Betting")]
    public async Task Betting_PermissionGating_EnforcesViewAndManagePermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        using (TestBettingHarness deniedHarness = new(allowView: false, allowManage: false))
        {
            IRenderedComponent<Betting> denied = deniedHarness.Context.Render<Betting>();
            _ = denied.Find("[data-betting-unauthorized='true']").Should().NotBeNull();
            _ = denied.FindAll("[data-betting-open-section='true']").Should().BeEmpty();
        }

        using TestBettingHarness viewOnlyHarness = new(allowView: true, allowManage: false);
        WorkspaceBettingPool pool = await viewOnlyHarness.BettingService.OpenPoolAsync(
            new BettingPoolCreateRequest(viewOnlyHarness.WorkspaceId, "View Only Bet", [new("Yes"), new("No")]),
            ct);

        IRenderedComponent<Betting> viewOnly = viewOnlyHarness.Context.Render<Betting>();
        _ = viewOnly.Find("[data-betting-pools-section='true']").TextContent.Should().Contain("View Only Bet");
        _ = viewOnly.FindAll("[data-betting-open-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-betting-lock='{pool.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-betting-cancel-refund='{pool.Id}']").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies the full <see cref="Betting"/> page workflow in bUnit: Open Pool with touch-friendly (>= 44x44px) buttons,
    /// <see cref="DataTableGrid{TItem}.MobileCardTemplate"/> for pools and wagers, live per-option win-to-bet payout ratios,
    /// Lock, Resolve Winner, and 1-click Cancel &amp; Auto-Refund All Bets.
    /// </summary>
    [Fact]
    [Trait("Member", "Betting")]
    public async Task Betting_FullLifecycleRatiosMobileCardsAndCancelRefund_WorksEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestBettingHarness harness = new(allowView: true, allowManage: true);
        _ = harness.ProfileStore.SeedViewer(harness.WorkspaceId, "twitch", "u1", "BettorOne", points: 1000);
        _ = harness.ProfileStore.SeedViewer(harness.WorkspaceId, "twitch", "u2", "BettorTwo", points: 1000);

        IRenderedComponent<Betting> component = harness.Context.Render<Betting>();

        AngleSharp.Dom.IElement openButton = component.Find("[data-betting-open-submit='true']");
        _ = openButton.ClassList.Should().Contain("sa-touch-target");
        _ = component.FindAll("[style]").Should().BeEmpty();

        // Open Pool #1 (Parimutuel) via UI.
        await component.ChangeElementAsync("[data-betting-title='true']", "Speedrun PB?");
        await component.ChangeElementAsync("[data-betting-option-label='0']", "PB");
        await component.ChangeElementAsync("[data-betting-option-label='1']", "Reset");
        await component.ClickElementAsync("[data-betting-open-submit='true']");

        IReadOnlyList<WorkspaceBettingPool> pools = await harness.BettingService.ListPoolsAsync(harness.WorkspaceId, cancellationToken: ct);
        WorkspaceBettingPool pool1 = pools.Should().ContainSingle(static p => p.Title == "Speedrun PB?").Subject;
        _ = component.Find($"[data-mobile-betting-pool-card='{pool1.Id}']").TextContent.Should().Contain("Speedrun PB?");

        // Place wagers -> verify MobileCardTemplate for wagers and live win-to-bet payout ratios.
        BettingPlaceBetResult bet1 = await harness.BettingService.PlaceBetAsync(
            new BettingPlaceBetRequest(harness.WorkspaceId, "1", "100", "twitch", "u1", "BettorOne", pool1.Id),
            ct);
        BettingPlaceBetResult bet2 = await harness.BettingService.PlaceBetAsync(
            new BettingPlaceBetRequest(harness.WorkspaceId, "2", "300", "twitch", "u2", "BettorTwo", pool1.Id),
            ct);
        _ = bet1.Succeeded.Should().BeTrue();
        _ = bet2.Succeeded.Should().BeTrue();

        component.WaitForState(
            () => component.FindAll($"[data-mobile-betting-wager-card='{bet1.Wager!.Id}']").Count == 1
                && component.FindAll($"[data-mobile-betting-wager-card='{bet2.Wager!.Id}']").Count == 1,
            BunitInteractionExtensions.DefaultWaitTimeout);
        string ratiosText = component.Find($"[data-betting-pool-ratios='{pool1.Id}']").TextContent;
        _ = ratiosText.Should().Contain("4x").And.Contain("1.33x");

        // Verify 1-click Cancel & Auto-Refund All Bets button has .sa-touch-target and refunds points.
        AngleSharp.Dom.IElement cancelRefundBtn = component.Find($"[data-betting-cancel-refund='{pool1.Id}']");
        _ = cancelRefundBtn.ClassList.Should().Contain("sa-touch-target");
        _ = component.FindAll("[style]").Should().BeEmpty();
        await component.ClickElementAsync($"[data-betting-cancel-refund='{pool1.Id}']");

        _ = component.Find($"[data-betting-pool-status='{pool1.Id}']").TextContent.Should().Be("Canceled");
        _ = (await harness.ProfileStore.GetProfileAsync(harness.WorkspaceId, "twitch", "u1", ct))!.Points.Should().Be(1000);
        _ = (await harness.ProfileStore.GetProfileAsync(harness.WorkspaceId, "twitch", "u2", ct))!.Points.Should().Be(1000);

        // Open Pool #2 -> Bet -> Lock -> Resolve Winner via UI.
        await component.ChangeElementAsync("[data-betting-title='true']", "Boss Attempt");
        await component.ChangeElementAsync("[data-betting-option-label='0']", "Clear");
        await component.ChangeElementAsync("[data-betting-option-label='1']", "Wipe");
        await component.ClickElementAsync("[data-betting-open-submit='true']");

        IReadOnlyList<WorkspaceBettingPool> afterPool2 = await harness.BettingService.ListPoolsAsync(harness.WorkspaceId, cancellationToken: ct);
        WorkspaceBettingPool pool2 = afterPool2.Single(p => p.Title == "Boss Attempt");

        BettingPlaceBetResult bet3 = await harness.BettingService.PlaceBetAsync(
            new BettingPlaceBetRequest(harness.WorkspaceId, "1", "200", "twitch", "u1", "BettorOne", pool2.Id),
            ct);
        BettingPlaceBetResult bet4 = await harness.BettingService.PlaceBetAsync(
            new BettingPlaceBetRequest(harness.WorkspaceId, "2", "200", "twitch", "u2", "BettorTwo", pool2.Id),
            ct);
        _ = bet3.Succeeded.Should().BeTrue();
        _ = bet4.Succeeded.Should().BeTrue();

        component.WaitForState(
            () => component.FindAll($"[data-mobile-betting-wager-card='{bet3.Wager!.Id}']").Count == 1
                && component.FindAll($"[data-mobile-betting-wager-card='{bet4.Wager!.Id}']").Count == 1,
            BunitInteractionExtensions.DefaultWaitTimeout);
        await component.ClickElementAsync($"[data-betting-lock='{pool2.Id}']");
        _ = component.Find($"[data-betting-pool-status='{pool2.Id}']").TextContent.Should().Be("Locked");

        WorkspaceBettingOption clearOption = pool2.Options.First(static o => o.OptionNumber == 1);
        await component.ClickElementAsync($"[data-betting-resolve='{pool2.Id}:{clearOption.Id}']");
        _ = component.Find($"[data-betting-pool-status='{pool2.Id}']").TextContent.Should().Be("Resolved");
        _ = (await harness.ProfileStore.GetProfileAsync(harness.WorkspaceId, "twitch", "u1", ct))!.Points.Should().Be(1200);
    }

    #endregion

    #region EngagementHubEventBridge

    /// <summary>
    /// Verifies that <see cref="EngagementHubEventBridge"/> forwards <see cref="BettingPoolUpdatedEvent"/>
    /// as camelCase JSON to <see cref="IEngagementClient.OnBettingPoolUpdatedAsync"/> for the target workspace group.
    /// </summary>
    [Fact]
    [Trait("Member", "EngagementHubEventBridge")]
    public async Task EngagementHubEventBridge_WhenBettingPoolUpdatedPublished_BroadcastsCamelCaseJsonToWorkspaceGroup()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid poolId = Guid.NewGuid();
        Guid optId = Guid.NewGuid();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TrackingEngagementHubContext hubContext = new();
        using EngagementHubEventBridge bridge = new(eventBus, hubContext);

        TaskCompletionSource<(string GroupName, string EventJson)> updatedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.ClientsAdapter.SetCallback((groupName, json) => _ = updatedTcs.TrySetResult((groupName, json)));

        await bridge.StartAsync(ct);
        try
        {
            DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
            await eventBus.PublishAsync(new BettingPoolUpdatedEvent(
                workspaceId,
                poolId,
                "BetPlaced",
                BettingPoolStatus.Open,
                BettingPayoutMode.Parimutuel,
                "SignalR Betting",
                "signalr-betting",
                TotalPoolPoints: 500,
                TotalWagers: 3,
                WinningOptionId: null,
                Options: [new BettingOptionSummary(optId, 1, "Win", 2.0m, 500, 3, 1.0m, 100.0)],
                OccurredAtUtc: now), ct);

            (string groupName, string eventJson) = await updatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = groupName.Should().Be(EngagementHub.WorkspaceGroupName(workspaceId));

            using JsonDocument doc = JsonDocument.Parse(eventJson);
            _ = doc.RootElement.GetProperty("poolId").GetGuid().Should().Be(poolId);
            _ = doc.RootElement.GetProperty("eventType").GetString().Should().Be("BetPlaced");
            _ = doc.RootElement.GetProperty("totalPoolPoints").GetInt64().Should().Be(500);
            _ = doc.RootElement.GetProperty("totalWagers").GetInt32().Should().Be(3);
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Betting"/>.
    /// </summary>
    private sealed class TestBettingHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestBettingHarness"/> class.
        /// </summary>
        public TestBettingHarness(bool allowView, bool allowManage)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Betting Channel",
                PrimaryPlatformId = "twitch",
            };

            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.BettingStore = new InMemoryBettingStore();
            this.ProfileStore = new InMemoryViewerProfileStore();
            this.BettingService = new BettingService(this.BettingStore, this.ProfileStore, eventBus: this.EventBus, timeProvider: this.TimeProvider);

            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<IBettingService>(this.BettingService);
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(allowView, allowManage));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(this.Workspace, IsOwner: false, [])));
        }

        /// <summary>
        /// Gets the workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; }

        /// <summary>
        /// Gets the workspace entity.
        /// </summary>
        public Workspace Workspace { get; }

        /// <summary>
        /// Gets the bUnit context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider { get; }

        /// <summary>
        /// Gets the in-memory event bus.
        /// </summary>
        public InMemoryEventBus EventBus { get; }

        /// <summary>
        /// Gets the in-memory betting store.
        /// </summary>
        public InMemoryBettingStore BettingStore { get; }

        /// <summary>
        /// Gets the in-memory viewer profile store.
        /// </summary>
        public InMemoryViewerProfileStore ProfileStore { get; }

        /// <summary>
        /// Gets the betting service.
        /// </summary>
        public BettingService BettingService { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// In-memory <see cref="IBettingStore"/> for bUnit tests.
    /// </summary>
    private sealed class InMemoryBettingStore : IBettingStore
    {
        /// <summary>
        /// Synchronization lock protecting concurrent reads from event bus refreshes and test writes.
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        /// Stored pools keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceBettingPool> _pools = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetByIdAsync(Guid workspaceId, Guid poolId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._pools.TryGetValue(poolId, out WorkspaceBettingPool? p) && p.WorkspaceId == workspaceId ? ClonePool(p) : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._pools.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase)) is { } match ? ClonePool(match) : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._pools.Values
                    .Where(p => p.WorkspaceId == workspaceId && p.Status is BettingPoolStatus.Open or BettingPoolStatus.Locked)
                    .OrderBy(static p => p.Status)
                    .ThenByDescending(static p => p.CreatedAtUtc)
                    .FirstOrDefault() is { } match ? ClonePool(match) : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([.. this._pools.Values
                    .Where(p => p.WorkspaceId == workspaceId && (includeClosed || p.Status is BettingPoolStatus.Open or BettingPoolStatus.Locked))
                    .OrderBy(static p => p.Status)
                    .ThenByDescending(static p => p.CreatedAtUtc)
                    .Select(ClonePool)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<string>>([.. this._pools.Values.Where(p => p.WorkspaceId == workspaceId).Select(static p => p.Slug)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool> UpsertPoolAsync(WorkspaceBettingPool pool, bool replaceOptions = false, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspaceBettingPool copy = ClonePool(pool);
                this._pools[copy.Id] = copy;
                return ValueTask.FromResult(ClonePool(copy));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingWager> AddWagerAsync(WorkspaceBettingWager wager, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspaceBettingWager copy = CloneWager(wager);
                this._pools[wager.PoolId].Wagers.Add(copy);
                return ValueTask.FromResult(CloneWager(copy));
            }
        }

        /// <inheritdoc/>
        public ValueTask UpdateWagersAsync(IReadOnlyList<WorkspaceBettingWager> wagers, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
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
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> GetOpenPoolsWithDueLocksAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> DeletePoolAsync(Guid workspaceId, Guid poolId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._pools.Remove(poolId));
            }
        }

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
    /// In-memory <see cref="IViewerProfileStore"/> for bUnit tests.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tests normalize keys in lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Synchronization lock protecting concurrent viewer profile reads and updates.
        /// </summary>
        private readonly Lock _gate = new();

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
            lock (this._gate)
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
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));
            }
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return !this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid profileId)
                    || !this._profiles.TryGetValue(profileId, out WorkspaceViewerProfile? profile)
                        ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                        : ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(profile.Id, workspaceId, platformId, platformUserId, profile.LastKnownLogin, profile.LastKnownDisplayName, profile.Points, 0L, 0L, profile.UpdatedAtUtc));
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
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
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                Guid profileId = this._identityMap[(workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())];
                WorkspaceViewerProfile profile = this._profiles[profileId];
                profile.Points += delta;
                return ValueTask.FromResult(new ViewerLoyaltyProfile(profile.Id, workspaceId, platformId, platformUserId, profile.LastKnownLogin, profile.LastKnownDisplayName, profile.Points, 0L, 0L, profile.UpdatedAtUtc));
            }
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
    /// Stub workspace session context exposing a single active workspace.
    /// </summary>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => workspace;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];

        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub permission service returning configured view/manage outcomes.
    /// </summary>
    private sealed class StubPermissionService(bool allowView, bool allowManage) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool allowed = permissionKey switch
            {
                BettingPlugin.UiBettingManagePermissionKey => allowManage,
                BettingPlugin.UiBettingViewPermissionKey => allowView,
                _ => false,
            };

            return ValueTask.FromResult(allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed in test.")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied in test."));
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(permissionKey switch
            {
                BettingPlugin.UiBettingManagePermissionKey => allowManage,
                BettingPlugin.UiBettingViewPermissionKey => allowView,
                _ => false,
            });

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Tracking <see cref="IGroupManager"/> stub.
    /// </summary>
    private sealed class TrackingGroupManager : IGroupManager
    {
        /// <inheritdoc/>
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>
    /// Tracking <see cref="IHubContext{THub, T}"/> stub for <see cref="EngagementHub"/>.
    /// </summary>
    private sealed class TrackingEngagementHubContext : IHubContext<EngagementHub, IEngagementClient>
    {
        /// <summary>
        /// Gets the tracking client proxy adapter.
        /// </summary>
        public TrackingHubClients ClientsAdapter { get; } = new();

        /// <inheritdoc/>
        public IHubClients<IEngagementClient> Clients => this.ClientsAdapter;

        /// <inheritdoc/>
        public IGroupManager Groups { get; } = new TrackingGroupManager();
    }

    /// <summary>
    /// Tracking <see cref="IHubClients{T}"/> stub for <see cref="IEngagementClient"/>.
    /// </summary>
    private sealed class TrackingHubClients : IHubClients<IEngagementClient>
    {
        /// <summary>
        /// Optional callback invoked when a group receives a notification.
        /// </summary>
        private Action<string, string>? _callback;

        /// <summary>
        /// Sets the callback invoked when a group receives a notification.
        /// </summary>
        public void SetCallback(Action<string, string> callback) => this._callback = callback;

        /// <inheritdoc/>
        public IEngagementClient All => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Client(string connectionId) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Group(string groupName) => new RecordingEngagementClient(json => this._callback?.Invoke(groupName, json));

        /// <inheritdoc/>
        public IEngagementClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this.Group(groupName);

        /// <inheritdoc/>
        public IEngagementClient Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient User(string userId) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    /// <summary>
    /// Recording client proxy implementation of <see cref="IEngagementClient"/>.
    /// </summary>
    private sealed class RecordingEngagementClient(Action<string> onNotified) : IEngagementClient
    {
        /// <inheritdoc/>
        public Task OnViewerQueueUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnPollUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnSongQueueUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleWinnerChatMessageAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnBettingPoolUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }
    }
}

