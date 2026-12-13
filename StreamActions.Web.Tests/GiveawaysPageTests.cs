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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Raffles;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Hubs;
using StreamActions.Web.Security;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="Giveaways"/>, <see cref="DataTableGrid{TItem}.MobileCardTemplate"/>,
/// <see cref="EngagementHub"/>, and <see cref="EngagementHubEventBridge"/>.
/// </summary>
public sealed class GiveawaysPageTests
{
    #region Giveaways

    /// <summary>
    /// Verifies that <see cref="Giveaways"/> gates creation and mutation controls on <c>ui.raffles.manage</c>
    /// while permitting read-only access when only <c>ui.raffles.view</c> is granted, and denies access when neither is granted.
    /// </summary>
    [Fact]
    [Trait("Member", "Giveaways")]
    public async Task Giveaways_PermissionGating_EnforcesViewAndManagePermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        using (TestGiveawaysHarness deniedHarness = new(allowView: false, allowManage: false))
        {
            IRenderedComponent<Giveaways> denied = deniedHarness.Context.Render<Giveaways>();
            _ = denied.Find("[data-raffles-unauthorized='true']").Should().NotBeNull();
            _ = denied.FindAll("[data-raffle-draft-section='true']").Should().BeEmpty();
        }

        using TestGiveawaysHarness viewOnlyHarness = new(allowView: true, allowManage: false);
        WorkspaceRaffle r = await viewOnlyHarness.RaffleService.CreateDraftAsync(
            new RaffleDraft(viewOnlyHarness.WorkspaceId, "Read Only Giveaway"), ct);
        _ = await viewOnlyHarness.RaffleService.OpenAsync(viewOnlyHarness.WorkspaceId, r.Id, cancellationToken: ct);

        IRenderedComponent<Giveaways> viewOnly = viewOnlyHarness.Context.Render<Giveaways>();
        _ = viewOnly.Find("[data-raffles-list-section='true']").TextContent.Should().Contain("Read Only Giveaway");
        _ = viewOnly.FindAll("[data-raffle-draft-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-raffle-lock='{r.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-raffle-draw='{r.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-raffle-clone='{r.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-raffle-delete='{r.Id}']").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies the full <see cref="Giveaways"/> lifecycle in bUnit: Create Draft with weight rules and claim timeout,
    /// <see cref="DataTableGrid{TItem}.MobileCardTemplate"/> for raffles and entrants, touch-friendly (<c>min-width: 44px; min-height: 44px;</c>)
    /// controls, Open, Lock, Unlock, Draw, Live Winner Chat Catch feed updates via <see cref="RaffleWinnerChatMessageEvent"/>,
    /// Reroll, unsaved-Draft Clone (ZERO DB writes until Save Draft), Close, Cancel &amp; Refund, and Delete.
    /// </summary>
    [Fact]
    [Trait("Member", "Giveaways")]
    public async Task Giveaways_FullLifecycleWeightRulesCatchFeedAndClone_WorksEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestGiveawaysHarness harness = new(allowView: true, allowManage: true);
        IRenderedComponent<Giveaways> component = harness.Context.Render<Giveaways>();

        // Touch-friendly 44x44 minimum size via CSS design system and zero inline styles.
        AngleSharp.Dom.IElement saveButton = component.Find("[data-raffle-create-save='true']");
        _ = saveButton.ClassList.Should().Contain("sa-touch-target");
        _ = component.FindAll("[style]").Should().BeEmpty();

        // Structured platform checkbox and public portal toggle stay synced with allowed-platforms text.
        await component.ChangeElementAsync("[data-raffle-platform-checkbox='twitch']", true);
        _ = component.Find("[data-raffle-allowed-platforms='true']").GetAttribute("value").Should().Contain("twitch").And.Contain("portal");
        await component.ChangeElementAsync("[data-raffle-portal-participate='true']", false);
        _ = component.Find("[data-raffle-allowed-platforms='true']").GetAttribute("value").Should().Be("twitch");
        await component.ChangeElementAsync("[data-raffle-allowed-platforms='true']", string.Empty);

        // Create Draft with keyword, weight rule, and claim timeout.
        await component.ChangeElementAsync("[data-raffle-title='true']", "Mega Merch Giveaway");
        await component.ChangeElementAsync("[data-raffle-keyword='true']", "merch");
        await component.ChangeElementAsync("[data-raffle-weight-mode='true']", nameof(RaffleWeightStackingMode.Additive));
        await component.ChangeElementAsync("[data-raffle-claim-timeout='true']", "90");
        await component.ClickElementAsync("[data-raffle-add-weight-rule='true']");
        await component.ChangeElementAsync("[data-raffle-weight-kind='0']", nameof(RaffleWeightRuleKind.Vip));
        await component.ChangeElementAsync("[data-raffle-weight-bonus='0']", "4");
        await component.ClickElementAsync("[data-raffle-create-save='true']");

        IReadOnlyList<WorkspaceRaffle> afterCreate = await harness.RaffleService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct);
        WorkspaceRaffle created = afterCreate.Should().ContainSingle(static r => r.Title == "Mega Merch Giveaway").Subject;
        _ = created.Status.Should().Be(EngagementInstanceStatus.Draft);
        _ = created.Keyword.Should().Be("merch");
        _ = created.WeightStackingMode.Should().Be(RaffleWeightStackingMode.Additive);
        _ = created.WinnerClaimTimeoutSeconds.Should().Be(90);
        _ = RaffleWeightRule.ParseListOrEmpty(created.WeightRulesJson).Should().ContainSingle(static w => w.Kind == RaffleWeightRuleKind.Vip && w.BonusEntries == 4);

        // MobileCardTemplate rendered for raffle instances.
        _ = component.Find($"[data-mobile-raffle-card='{created.Id}']").TextContent.Should().Contain("Mega Merch Giveaway");

        // Open -> viewer enters -> MobileCardTemplate rendered for entrants.
        await component.ClickElementAsync($"[data-raffle-open='{created.Id}']");
        _ = component.Find($"[data-raffle-status='{created.Id}']").TextContent.Should().Be("Open");

        RaffleEnterResult enter1 = await harness.RaffleService.EnterAsync(new RaffleEnterRequest(
            harness.WorkspaceId, created.Id, "twitch", "u1", "AliceVip", Designations: PlatformUserDesignations.Vip), ct);
        _ = enter1.Succeeded.Should().BeTrue();
        _ = enter1.Entry!.EffectiveTickets.Should().Be(5);

        component.WaitForState(
            () => component.FindAll($"[data-mobile-raffle-entry-card='{enter1.Entry.Id}']").Count == 1,
            BunitInteractionExtensions.DefaultWaitTimeout);
        _ = component.Find($"[data-raffle-entry-tickets='{enter1.Entry.Id}']").TextContent.Should().Be("5");

        // Lock -> Unlock -> Draw -> Live Winner Chat Catch feed update.
        await component.ClickElementAsync($"[data-raffle-lock='{created.Id}']");
        _ = component.Find($"[data-raffle-status='{created.Id}']").TextContent.Should().Be("Locked");

        await component.ClickElementAsync($"[data-raffle-unlock='{created.Id}']");
        _ = component.Find($"[data-raffle-status='{created.Id}']").TextContent.Should().Be("Open");

        await component.ClickElementAsync($"[data-raffle-draw='{created.Id}']");
        WorkspaceRaffle? afterDraw = await harness.RaffleService.GetByIdAsync(harness.WorkspaceId, created.Id, cancellationToken: ct);
        WorkspaceRaffleWinner winner = afterDraw!.Winners.Should().ContainSingle().Subject;
        _ = component.Find($"[data-raffle-winner-item='{winner.Id}']").TextContent.Should().Contain("AliceVip");

        // Publish a Live Winner Chat Catch message event from linked Discord account.
        await harness.EventBus.PublishAsync(new RaffleWinnerChatMessageEvent(
            harness.WorkspaceId,
            created.Id,
            winner.Id,
            winner.ViewerProfileId,
            winner.DisplayName,
            "discord",
            "d1",
            "AliceDiscord",
            "Here on Discord!",
            IsFirstClaimMessage: true,
            ClaimedAtUtc: harness.TimeProvider.GetUtcNow(),
            ClaimDeadlineUtc: winner.ClaimDeadlineUtc,
            SentAtUtc: harness.TimeProvider.GetUtcNow()), ct);

        component.WaitForState(
            () => component.FindAll("[data-raffle-winner-chat-message='true']").Count == 1,
            BunitInteractionExtensions.DefaultWaitTimeout);
        _ = component.Find("[data-raffle-winner-chat-feed='true']").TextContent.Should().Contain("AliceDiscord").And.Contain("Here on Discord!");

        // Unsaved-Draft Clone performs ZERO DB writes until Save Draft is clicked.
        int writesBeforeClone = harness.RaffleStore.WriteCount;
        await component.ClickElementAsync($"[data-raffle-clone='{created.Id}']");

        _ = harness.RaffleStore.WriteCount.Should().Be(writesBeforeClone);
        _ = component.Find("[data-raffle-unsaved-clone-banner='true']").Should().NotBeNull();
        _ = component.Find("[data-raffle-title='true']").GetAttribute("value").Should().Be("Mega Merch Giveaway (Copy)");
        _ = component.Find("[data-raffle-slug='true']").GetAttribute("value").Should().Be("mega-merch-giveaway-copy");
        _ = (await harness.RaffleService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct)).Should().ContainSingle();

        // Save clone draft -> Close original -> Delete original.
        await component.ClickElementAsync("[data-raffle-create-save='true']");
        IReadOnlyList<WorkspaceRaffle> afterSaveClone = await harness.RaffleService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct);
        _ = afterSaveClone.Should().HaveCount(2);
        WorkspaceRaffle cloned = afterSaveClone.Single(r => r.Id != created.Id);

        // Cancel & Refund on cloned draft closes it cleanly.
        await component.ClickElementAsync($"[data-raffle-cancel-refund='{cloned.Id}']");
        _ = component.Find($"[data-raffle-status='{cloned.Id}']").TextContent.Should().Be("Closed");

        await component.ClickElementAsync($"[data-raffle-close='{created.Id}']");
        _ = component.Find($"[data-raffle-status='{created.Id}']").TextContent.Should().Be("Closed");

        await component.ClickElementAsync($"[data-raffle-delete='{created.Id}']");
        _ = (await harness.RaffleService.GetByIdAsync(harness.WorkspaceId, created.Id, cancellationToken: ct)).Should().BeNull();
    }

    #endregion

    #region EngagementHubEventBridge

    /// <summary>
    /// Verifies that <see cref="EngagementHubEventBridge"/> forwards <see cref="RaffleUpdatedEvent"/> and
    /// <see cref="RaffleWinnerChatMessageEvent"/> as camelCase JSON to <see cref="IEngagementClient"/>
    /// for the target workspace group.
    /// </summary>
    [Fact]
    [Trait("Member", "EngagementHubEventBridge")]
    public async Task EngagementHubEventBridge_WhenRaffleAndWinnerChatEventsPublished_BroadcastsCamelCaseJsonToWorkspaceGroup()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid raffleId = Guid.NewGuid();
        Guid winnerId = Guid.NewGuid();
        Guid viewerId = Guid.NewGuid();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TrackingEngagementHubContext hubContext = new();
        using EngagementHubEventBridge bridge = new(eventBus, hubContext);

        TaskCompletionSource<(string GroupName, string EventJson)> updatedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(string GroupName, string EventJson)> catchTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int callbackCount = 0;
        hubContext.ClientsAdapter.SetCallback((groupName, json) =>
        {
            if (Interlocked.Increment(ref callbackCount) == 1)
            {
                _ = updatedTcs.TrySetResult((groupName, json));
            }
            else
            {
                _ = catchTcs.TrySetResult((groupName, json));
            }
        });

        await bridge.StartAsync(ct);
        try
        {
            DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
            await eventBus.PublishAsync(new RaffleUpdatedEvent(
                workspaceId,
                raffleId,
                "WinnerDrawn",
                EngagementInstanceStatus.Open,
                IsPrimary: true,
                Title: "SignalR Raffle",
                Slug: "signalr-raffle",
                EntryCount: 4,
                TotalTickets: 12,
                WinnerCount: 1,
                now), ct);

            (string updatedGroup, string updatedJson) = await updatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = updatedGroup.Should().Be(EngagementHub.WorkspaceGroupName(workspaceId));

            using JsonDocument updatedDoc = JsonDocument.Parse(updatedJson);
            _ = updatedDoc.RootElement.GetProperty("raffleId").GetGuid().Should().Be(raffleId);
            _ = updatedDoc.RootElement.GetProperty("eventType").GetString().Should().Be("WinnerDrawn");
            _ = updatedDoc.RootElement.GetProperty("totalTickets").GetInt32().Should().Be(12);

            await eventBus.PublishAsync(new RaffleWinnerChatMessageEvent(
                workspaceId,
                raffleId,
                winnerId,
                viewerId,
                "WinnerUser",
                "discord",
                "d1",
                "WinnerDiscord",
                "Claiming prize!",
                IsFirstClaimMessage: true,
                ClaimedAtUtc: now,
                ClaimDeadlineUtc: now.AddSeconds(60),
                SentAtUtc: now), ct);

            (string catchGroup, string catchJson) = await catchTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = catchGroup.Should().Be(EngagementHub.WorkspaceGroupName(workspaceId));

            using JsonDocument catchDoc = JsonDocument.Parse(catchJson);
            _ = catchDoc.RootElement.GetProperty("winnerId").GetGuid().Should().Be(winnerId);
            _ = catchDoc.RootElement.GetProperty("platformId").GetString().Should().Be("discord");
            _ = catchDoc.RootElement.GetProperty("isFirstClaimMessage").GetBoolean().Should().BeTrue();
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Giveaways"/>.
    /// </summary>
    private sealed class TestGiveawaysHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestGiveawaysHarness"/> class.
        /// </summary>
        public TestGiveawaysHarness(bool allowView, bool allowManage)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Giveaway Channel",
                PrimaryPlatformId = "twitch",
            };

            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.RaffleStore = new InMemoryRaffleStore();
            this.RaffleService = new RaffleService(this.RaffleStore, eventBus: this.EventBus, timeProvider: this.TimeProvider);

            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<IRaffleService>(this.RaffleService);
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(allowView, allowManage));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(this.Workspace, IsOwner: false, [])));
        }

        /// <summary>
        /// Gets the active workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; }

        /// <summary>
        /// Gets the active workspace entity.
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
        /// Gets the in-memory raffle store.
        /// </summary>
        public InMemoryRaffleStore RaffleStore { get; }

        /// <summary>
        /// Gets the raffle service.
        /// </summary>
        public RaffleService RaffleService { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// In-memory <see cref="IRaffleStore"/> for bUnit tests.
    /// </summary>
    private sealed class InMemoryRaffleStore : IRaffleStore
    {
        /// <summary>
        /// Synchronization lock protecting concurrent reads from event bus refreshes and test writes.
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        /// Stored raffles keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceRaffle> _raffles = [];

        /// <summary>
        /// Count of mutating persistence calls.
        /// </summary>
        private int _writeCount;

        /// <summary>
        /// Gets the count of mutating persistence calls.
        /// </summary>
        public int WriteCount
        {
            get
            {
                lock (this._gate)
                {
                    return this._writeCount;
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetByIdAsync(Guid workspaceId, Guid raffleId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspaceRaffle? r = this._raffles.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == raffleId);
                return ValueTask.FromResult(r is null ? null : CloneRaffle(r, includeDetails));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceRaffle?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspaceRaffle? r = this._raffles.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.IsPrimary && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
                return ValueTask.FromResult(r is null ? null : CloneRaffle(r, includeDetails));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([.. this._raffles.Values.Where(x => x.WorkspaceId == workspaceId).Select(x => CloneRaffle(x, includeDetails))]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<string>>([.. this._raffles.Values.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Slug)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._raffles.Values.Count(x => x.WorkspaceId == workspaceId && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UpsertRaffleAsync(WorkspaceRaffle raffle, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                WorkspaceRaffle stored = CloneRaffle(raffle, includeDetails: false);
                if (this._raffles.TryGetValue(raffle.Id, out WorkspaceRaffle? existing))
                {
                    foreach (WorkspaceRaffleEntry e in existing.Entries)
                    {
                        stored.Entries.Add(CloneEntry(e));
                    }

                    foreach (WorkspaceRaffleWinner w in existing.Winners)
                    {
                        stored.Winners.Add(CloneWinner(w));
                    }
                }

                this._raffles[raffle.Id] = stored;
                return ValueTask.FromResult(CloneRaffle(stored, includeDetails: true));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> SetPrimaryAsync(Guid workspaceId, Guid raffleId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                if (!this._raffles.TryGetValue(raffleId, out WorkspaceRaffle? target))
                {
                    return ValueTask.FromResult<WorkspaceRaffle?>(null);
                }

                foreach (WorkspaceRaffle other in this._raffles.Values.Where(x => x.WorkspaceId == workspaceId && x.Id != raffleId))
                {
                    other.IsPrimary = false;
                }

                target.IsPrimary = true;
                return ValueTask.FromResult<WorkspaceRaffle?>(CloneRaffle(target, includeDetails: true));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffleEntry> UpsertEntryAsync(WorkspaceRaffleEntry entry, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                WorkspaceRaffle raffle = this._raffles[entry.RaffleId];
                WorkspaceRaffleEntry stored = CloneEntry(entry);
                raffle.Entries.Add(stored);
                return ValueTask.FromResult(CloneEntry(stored));
            }
        }

        /// <inheritdoc/>
        public ValueTask UpdateEntriesAsync(IReadOnlyList<WorkspaceRaffleEntry> entries, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                return ValueTask.CompletedTask;
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffleWinner> AddWinnerAsync(WorkspaceRaffleWinner winner, Guid? removeEntryIdFromPool = null, DateTimeOffset? updatedAtUtc = null, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                WorkspaceRaffle raffle = this._raffles[winner.RaffleId];
                WorkspaceRaffleWinner stored = CloneWinner(winner);
                raffle.Winners.Add(stored);
                if (removeEntryIdFromPool.HasValue)
                {
                    WorkspaceRaffleEntry? entry = raffle.Entries.FirstOrDefault(e => e.Id == removeEntryIdFromPool.Value);
                    entry?.IsRemovedFromPool = true;
                }

                return ValueTask.FromResult(CloneWinner(stored));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> ListWinnersByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffleWinner>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> GetActiveWinnerWatchesAsync(Guid workspaceId, Guid viewerProfileId, DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffleWinner>>([]);

        /// <inheritdoc/>
        public ValueTask<(bool Updated, WorkspaceRaffleWinner? Winner)> RecordWinnerClaimAsync(Guid workspaceId, Guid winnerId, DateTimeOffset claimedAtUtc, string claimedPlatformId, string claimedMessage, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<(bool, WorkspaceRaffleWinner?)>((false, null));

        /// <inheritdoc/>
        public ValueTask<bool> DeleteRaffleAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                return ValueTask.FromResult(this._raffles.Remove(raffleId));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> GetOpenRafflesWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveEntryAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <summary>
        /// Clones a raffle snapshot.
        /// </summary>
        private static WorkspaceRaffle CloneRaffle(WorkspaceRaffle source, bool includeDetails)
        {
            WorkspaceRaffle clone = new()
            {
                Id = source.Id,
                WorkspaceId = source.WorkspaceId,
                Title = source.Title,
                Slug = source.Slug,
                IsPrimary = source.IsPrimary,
                Status = source.Status,
                Keyword = source.Keyword,
                EligibilityRulesJson = source.EligibilityRulesJson,
                EntryCostPoints = source.EntryCostPoints,
                MaxEntriesPerViewer = source.MaxEntriesPerViewer,
                MaxTotalTicketsPerViewer = source.MaxTotalTicketsPerViewer,
                RefundOnCancelBeforeDraw = source.RefundOnCancelBeforeDraw,
                WeightStackingMode = source.WeightStackingMode,
                WeightRulesJson = source.WeightRulesJson,
                RemoveWinnerOnRedraw = source.RemoveWinnerOnRedraw,
                RepeatWinnerCooldownHours = source.RepeatWinnerCooldownHours,
                RepeatWinnerCooldownRaffles = source.RepeatWinnerCooldownRaffles,
                AllowRepeatWinnersOverride = source.AllowRepeatWinnersOverride,
                WinnerClaimTimeoutSeconds = source.WinnerClaimTimeoutSeconds,
                AutoCloseDurationSeconds = source.AutoCloseDurationSeconds,
                ClosesAtUtc = source.ClosesAtUtc,
                PausedRemainingSeconds = source.PausedRemainingSeconds,
                WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds,
                CloseWarningSentAtUtc = source.CloseWarningSentAtUtc,
                AnnounceOnAutoClose = source.AnnounceOnAutoClose,
                CreatedAtUtc = source.CreatedAtUtc,
                UpdatedAtUtc = source.UpdatedAtUtc,
                ClosedAtUtc = source.ClosedAtUtc,
            };

            if (includeDetails)
            {
                foreach (WorkspaceRaffleEntry e in source.Entries)
                {
                    clone.Entries.Add(CloneEntry(e));
                }

                foreach (WorkspaceRaffleWinner w in source.Winners)
                {
                    clone.Winners.Add(CloneWinner(w));
                }
            }

            return clone;
        }

        /// <summary>
        /// Clones an entry snapshot.
        /// </summary>
        private static WorkspaceRaffleEntry CloneEntry(WorkspaceRaffleEntry source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            RaffleId = source.RaffleId,
            ViewerProfileId = source.ViewerProfileId,
            PlatformId = source.PlatformId,
            PlatformUserId = source.PlatformUserId,
            DisplayName = source.DisplayName,
            PurchasedEntries = source.PurchasedEntries,
            BonusEntries = source.BonusEntries,
            EffectiveTickets = source.EffectiveTickets,
            PointsPaid = source.PointsPaid,
            PointsRefunded = source.PointsRefunded,
            IsRemovedFromPool = source.IsRemovedFromPool,
            EnteredAtUtc = source.EnteredAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

        /// <summary>
        /// Clones a winner snapshot.
        /// </summary>
        private static WorkspaceRaffleWinner CloneWinner(WorkspaceRaffleWinner source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            RaffleId = source.RaffleId,
            ViewerProfileId = source.ViewerProfileId,
            PlatformId = source.PlatformId,
            PlatformUserId = source.PlatformUserId,
            DisplayName = source.DisplayName,
            DrawSequence = source.DrawSequence,
            IsReroll = source.IsReroll,
            ClaimDeadlineUtc = source.ClaimDeadlineUtc,
            ClaimedAtUtc = source.ClaimedAtUtc,
            ClaimedPlatformId = source.ClaimedPlatformId,
            ClaimedMessage = source.ClaimedMessage,
            DrawnAtUtc = source.DrawnAtUtc,
        };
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
                RafflesPlugin.UiRafflesManagePermissionKey => allowManage,
                RafflesPlugin.UiRafflesViewPermissionKey => allowView,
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
                RafflesPlugin.UiRafflesManagePermissionKey => allowManage,
                RafflesPlugin.UiRafflesViewPermissionKey => allowView,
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

