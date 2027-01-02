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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages.Portal;
using StreamActions.Web.Portal;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit component tests for <see cref="PublicQueue"/>, <see cref="PublicGiveaway"/>,
/// <see cref="PublicStore"/>, and <see cref="PublicProfile"/>.
/// </summary>
public sealed class PublicViewerPortalInteractiveAndProfileTests
{
    #region PublicQueue

    /// <summary>
    /// Verifies that <see cref="PublicQueue"/> displays active multi-instance queues with Primary highlighting,
    /// waiting entries in <see cref="Components.DataTableGrid{TItem}"/>, viewer position, interactive Join/Leave
    /// with <c>IsNonChatChannel: true</c>, live <see cref="ViewerQueueUpdatedEvent"/> updates, 429 rate limiting,
    /// and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicQueue")]
    public async Task PublicQueue_MultiInstancePrimaryPositionJoinLeaveLiveEventAndRateLimit_WorksEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");
        ViewerSessionCookiePayload viewer = CreateViewer(workspace.Id, "twitch", "tw-200", "bob", "Bob");

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: viewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-200")]));
        StubViewerQueueService queueService = new(eventBus);
        StubRateLimiter rateLimiter = new();

        WorkspaceViewerQueue primaryQueue = queueService.SeedQueue(
            workspace.Id,
            "Subscriber Games",
            EngagementInstanceStatus.Open,
            isPrimary: true,
            entryCostPoints: 50,
            maxSize: 10,
            eligibilityRulesJson: new EngagementEligibilityRules(AllowEveryone: false, RequireFollower: true).ToJson(),
            initialWaitingDisplayNames: ["Alice"]);

        WorkspaceViewerQueue lockedQueue = queueService.SeedQueue(
            workspace.Id,
            "Tournament Lobby",
            EngagementInstanceStatus.Locked,
            isPrimary: false);

        WorkspaceViewerQueue closedQueue = queueService.SeedQueue(
            workspace.Id,
            "Finished Queue",
            EngagementInstanceStatus.Closed,
            isPrimary: false);

        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IViewerQueueService>(queueService);
        _ = ctx.Services.AddSingleton<IViewerPortalRateLimiter>(rateLimiter);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/queue");
        IRenderedComponent<PublicQueue> cut = ctx.Render<PublicQueue>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        // Active queues shown, Primary badge highlighted, Closed excluded.
        _ = cut.Find($"[data-portal-queue-primary='{primaryQueue.Id}']").TextContent.Trim().Should().Be("Primary");
        _ = cut.Find($"[data-portal-queue-status='{primaryQueue.Id}']").TextContent.Trim().Should().Be("Open");
        _ = cut.Find($"[data-portal-queue-cost='{primaryQueue.Id}']").TextContent.Should().Contain("50");
        _ = cut.Find($"[data-portal-queue-eligibility='{primaryQueue.Id}']").TextContent.Should().Contain("Followers");
        _ = cut.Find($"[data-portal-queue-status='{lockedQueue.Id}']").TextContent.Trim().Should().Be("Locked");
        _ = cut.FindAll($"[data-portal-queue-card='{closedQueue.Id}']").Should().BeEmpty();
        _ = cut.FindAll($"[data-queue-join-submit='{lockedQueue.Id}']").Should().BeEmpty();

        // Touch target check and zero inline styles.
        IElement joinBtn = cut.Find($"[data-queue-join-submit='{primaryQueue.Id}']");
        _ = joinBtn.ClassList.Should().Contain("sa-touch-target");
        _ = cut.FindAll("[style]").Should().BeEmpty();

        // Join queue with optional note.
        await cut.ChangeElementAsync($"[data-queue-note='{primaryQueue.Id}']", "Bob#1234");
        await cut.ClickElementAsync($"[data-queue-join-submit='{primaryQueue.Id}']");

        _ = queueService.JoinRequests.Should().ContainSingle(r =>
            r.QueueId == primaryQueue.Id
            && r.IsNonChatChannel
            && r.Note == "Bob#1234");
        _ = cut.Find($"[data-portal-queue-viewer-position='{primaryQueue.Id}']").TextContent.Should().Contain("#2");
        _ = cut.Find($"[data-queue-leave-submit='{primaryQueue.Id}']").ClassList.Should().Contain("sa-touch-target");

        // Live ViewerQueueUpdatedEvent updates the waiting list.
        queueService.AddExternalEntrant(primaryQueue.Id, "twitch", "tw-999", "Charlie", "Charlie#99");
        await eventBus.PublishAsync(
            new ViewerQueueUpdatedEvent(workspace.Id, primaryQueue.Id, "Joined", EngagementInstanceStatus.Open, DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(() => _ = cut.Find($"[data-portal-queue-card='{primaryQueue.Id}']").TextContent.Should().Contain("Charlie"), BunitInteractionExtensions.DefaultWaitTimeout);

        // Rate limiter blocks Leave with 429 inline alert without calling LeaveAsync.
        rateLimiter.DenyNext(TimeSpan.FromSeconds(12));
        await cut.ClickElementAsync($"[data-queue-leave-submit='{primaryQueue.Id}']");
        _ = queueService.LeaveCount.Should().Be(0);
        _ = cut.Find($"[data-queue-rate-limit='{primaryQueue.Id}']").TextContent.Should().Contain("429");

        // Allowed Leave removes viewer from queue.
        await cut.ClickElementAsync($"[data-queue-leave-submit='{primaryQueue.Id}']");
        _ = queueService.LeaveCount.Should().Be(1);
        _ = cut.FindAll($"[data-portal-queue-viewer-position='{primaryQueue.Id}']").Should().BeEmpty();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that simulcast <c>AllowedPlatformIds</c> on a queue renders the platform badge, disables Join,
    /// and shows an inline prompt linking to <c>/c/{slug}/profile</c> and <c>flow=link</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicQueue")]
    public void PublicQueue_SimulcastAllowedPlatforms_ShowsBadgeDisablesJoinAndPromptsProfileLink()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");
        ViewerSessionCookiePayload kickViewer = CreateViewer(workspace.Id, "kick", "kick-7", "kickuser", "KickUser");

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: kickViewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, kickViewer.ViewerProfileId, "kick", "kick-7")],
            availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick")]));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubViewerQueueService queueService = new(eventBus);

        WorkspaceViewerQueue twitchQueue = queueService.SeedQueue(
            workspace.Id,
            "Twitch Co-Op",
            EngagementInstanceStatus.Open,
            eligibilityRulesJson: "{\"allowedPlatformIds\":[\"twitch\"]}");

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IViewerQueueService>(queueService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/queue");
        IRenderedComponent<PublicQueue> cut = ctx.Render<PublicQueue>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        _ = cut.Find($"[data-queue-platform-badge='{twitchQueue.Id}']").TextContent.Trim().Should().Be("Twitch Only");
        _ = cut.Find($"[data-queue-join-submit='{twitchQueue.Id}']").HasAttribute("disabled").Should().BeTrue();
        _ = cut.Find($"[data-queue-eligibility-prompt='{twitchQueue.Id}']").TextContent.Should().Contain("/c/demo/profile");
        _ = cut.Find($"[data-queue-link-profile='{twitchQueue.Id}']").GetAttribute("href").Should().Be("/c/demo/profile");
        _ = cut.Find("[data-queue-link-platform='twitch']").GetAttribute("href").Should().StartWith("/c/demo/auth/twitch/login?flow=link");
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicGiveaway

    /// <summary>
    /// Verifies that <see cref="PublicGiveaway"/> lists active and recently closed raffles with Primary badge,
    /// entry cost, max entries, viewer ticket counts, winners grid, quantity-enabled Enter, live
    /// <see cref="RaffleUpdatedEvent"/> updates, 429 rate limiting, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicGiveaway")]
    public async Task PublicGiveaway_MultiInstancePrimaryTicketsWinnersEnterLiveEventAndRateLimit_WorksEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");
        ViewerSessionCookiePayload viewer = CreateViewer(workspace.Id, "twitch", "tw-201", "alice", "Alice");

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: viewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-201")]));
        StubRaffleService raffleService = new(eventBus);
        StubRateLimiter rateLimiter = new();

        WorkspaceRaffle activeRaffle = raffleService.SeedRaffle(
            workspace.Id,
            "Steam Gift Card",
            EngagementInstanceStatus.Open,
            isPrimary: true,
            entryCostPoints: 25,
            maxEntriesPerViewer: 3);

        WorkspaceRaffle closedRaffle = raffleService.SeedRaffle(
            workspace.Id,
            "Past Merch Drop",
            EngagementInstanceStatus.Closed,
            isPrimary: false,
            winnerDisplayName: "WinnerUser");

        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IRaffleService>(raffleService);
        _ = ctx.Services.AddSingleton<IViewerPortalRateLimiter>(rateLimiter);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/giveaway");
        IRenderedComponent<PublicGiveaway> cut = ctx.Render<PublicGiveaway>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        // Primary, status, cost, max entries, and closed winner rendered.
        _ = cut.Find($"[data-portal-raffle-primary='{activeRaffle.Id}']").TextContent.Trim().Should().Be("Primary");
        _ = cut.Find($"[data-portal-raffle-status='{activeRaffle.Id}']").TextContent.Trim().Should().Be("Open");
        _ = cut.Find($"[data-portal-raffle-cost='{activeRaffle.Id}']").TextContent.Should().Contain("25");
        _ = cut.Find($"[data-portal-raffle-max-entries='{activeRaffle.Id}']").TextContent.Should().Contain("3");
        _ = cut.Find($"[data-portal-raffle-card='{closedRaffle.Id}']").TextContent.Should().Contain("WinnerUser");
        _ = cut.Find($"[data-raffle-enter-submit='{activeRaffle.Id}']").ClassList.Should().Contain("sa-touch-target");
        _ = cut.FindAll("[style]").Should().BeEmpty();

        // Enter 2 tickets.
        await cut.ChangeElementAsync($"[data-raffle-quantity='{activeRaffle.Id}']", "2");
        await cut.ClickElementAsync($"[data-raffle-enter-submit='{activeRaffle.Id}']");

        _ = raffleService.EnterRequests.Should().ContainSingle(r =>
            r.RaffleId == activeRaffle.Id
            && r.RequestedEntries == 2
            && r.IsNonChatChannel);
        _ = cut.Find($"[data-portal-raffle-viewer-tickets='{activeRaffle.Id}']").TextContent.Should().Contain("2");

        // Live RaffleUpdatedEvent updates winner list.
        raffleService.AddWinner(activeRaffle.Id, "Alice");
        await eventBus.PublishAsync(
            new RaffleUpdatedEvent(workspace.Id, activeRaffle.Id, "WinnerDrawn", EngagementInstanceStatus.Open, true, activeRaffle.Title, activeRaffle.Slug, 1, 2, 1, DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(() =>
        {
            _ = cut.Find($"[data-portal-raffle-card='{activeRaffle.Id}']").TextContent.Should().Contain("Winner");
            _ = cut.FindAll($"[data-portal-raffle-card='{activeRaffle.Id}'] [data-portal-raffle-winner-row]").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Rate limiter blocks with 429 inline alert.
        rateLimiter.DenyNext(TimeSpan.FromSeconds(10));
        await cut.ClickElementAsync($"[data-raffle-enter-submit='{activeRaffle.Id}']");
        _ = raffleService.EnterRequests.Should().HaveCount(1);
        _ = cut.Find($"[data-raffle-rate-limit='{activeRaffle.Id}']").TextContent.Should().Contain("429");
    }

    /// <summary>
    /// Verifies that simulcast <c>AllowedPlatformIds</c> on a giveaway renders the platform badge, disables Enter,
    /// and shows an inline prompt linking to <c>/c/{slug}/profile</c> and <c>flow=link</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicGiveaway")]
    public void PublicGiveaway_SimulcastAllowedPlatforms_ShowsBadgeDisablesEnterAndPromptsProfileLink()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");
        ViewerSessionCookiePayload kickViewer = CreateViewer(workspace.Id, "kick", "kick-8", "kickuser", "KickUser");

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: kickViewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, kickViewer.ViewerProfileId, "kick", "kick-8")],
            availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick")]));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubRaffleService raffleService = new(eventBus);

        WorkspaceRaffle twitchRaffle = raffleService.SeedRaffle(
            workspace.Id,
            "Twitch Sub Giveaway",
            EngagementInstanceStatus.Open,
            eligibilityRulesJson: "{\"allowedPlatformIds\":[\"twitch\"]}");

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IRaffleService>(raffleService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/giveaway");
        IRenderedComponent<PublicGiveaway> cut = ctx.Render<PublicGiveaway>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        _ = cut.Find($"[data-raffle-platform-badge='{twitchRaffle.Id}']").TextContent.Trim().Should().Be("Twitch Only");
        _ = cut.Find($"[data-raffle-enter-submit='{twitchRaffle.Id}']").HasAttribute("disabled").Should().BeTrue();
        _ = cut.Find($"[data-raffle-eligibility-prompt='{twitchRaffle.Id}']").TextContent.Should().Contain("/c/demo/profile");
        _ = cut.Find($"[data-raffle-link-profile='{twitchRaffle.Id}']").GetAttribute("href").Should().Be("/c/demo/profile");
        _ = cut.Find("[data-raffle-link-platform='twitch']").GetAttribute("href").Should().StartWith("/c/demo/auth/twitch/login?flow=link");
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicStore

    /// <summary>
    /// Verifies that <see cref="PublicStore"/> shows only enabled store items with metadata and <c>!redeem</c> hints,
    /// hides Redeem buttons for anonymous visitors, and emits zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicStore")]
    public void PublicStore_AnonymousVisitor_ShowsEnabledItemsOnlyAndHidesRedeemButtons()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");
        StubPortalService portalService = new(CreatePortalContext(workspace, PortalAccessStatus.AllowedReadOnly));

        WorkspaceLoyaltyStoreItem enabledItem = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            Slug = "airhorn",
            Title = "Airhorn Alert",
            Description = "Plays an airhorn on stream",
            ItemType = LoyaltyStoreItemType.SoundboardAlert,
            CostPoints = 100,
            GlobalCooldownSeconds = 30,
            UserCooldownSeconds = 120,
            IsEnabled = true,
        };

        WorkspaceLoyaltyStoreItem disabledItem = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            Slug = "hidden-item",
            Title = "Disabled Reward",
            Description = "Should not appear",
            ItemType = LoyaltyStoreItemType.CustomRoutine,
            CostPoints = 999,
            IsEnabled = false,
        };

        StubLoyaltyStoreService storeService = new([enabledItem, disabledItem], []);

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<ILoyaltyStoreService>(storeService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/store");
        IRenderedComponent<PublicStore> cut = ctx.Render<PublicStore>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        IElement row = cut.Find($"[data-portal-store-row='{enabledItem.Id}']");
        _ = row.TextContent.Should().Contain("Airhorn Alert")
            .And.Contain("Soundboard Alert")
            .And.Contain("100")
            .And.Contain("!redeem airhorn");
        _ = cut.Find($"[data-portal-store-card='{enabledItem.Id}']").Should().NotBeNull();
        _ = cut.FindAll($"[data-portal-store-row='{disabledItem.Id}']").Should().BeEmpty();
        _ = cut.FindAll("[data-store-redeem]").Should().BeEmpty();
        _ = cut.FindAll("[data-portal-store-balance]").Should().BeEmpty();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="PublicStore"/> displays the signed-in viewer's canonical loyalty balance,
    /// performs 1-tap redemptions via <see cref="ILoyaltyStoreService.RedeemAsync"/>, and enforces
    /// <see cref="IViewerPortalRateLimiter"/> 429 responses.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicStore")]
    public async Task PublicStore_SignedInViewer_DisplaysCanonicalBalanceRedeemsInOneTapAndEnforcesRateLimit()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");
        ViewerSessionCookiePayload viewer = CreateViewer(workspace.Id, "twitch", "tw-300", "alice", "Alice");

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: viewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-300")]));

        WorkspaceLoyaltyStoreItem reward = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            Slug = "tts",
            Title = "Text to Speech",
            Description = "Speak on stream",
            ItemType = LoyaltyStoreItemType.TtsMessage,
            CostPoints = 150,
            IsEnabled = true,
        };

        WorkspaceViewerProfile canonical = new()
        {
            Id = viewer.ViewerProfileId,
            WorkspaceId = workspace.Id,
            LastKnownLogin = "alice",
            LastKnownDisplayName = "Alice",
            Points = 500,
        };

        StubViewerProfileStore profileStore = new(canonical);
        StubLoyaltyStoreService storeService = new([reward], [], profileStore);
        StubRateLimiter rateLimiter = new();

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IViewerProfileStore>(profileStore);
        _ = ctx.Services.AddSingleton<ILoyaltyStoreService>(storeService);
        _ = ctx.Services.AddSingleton<IViewerPortalRateLimiter>(rateLimiter);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/store");
        IRenderedComponent<PublicStore> cut = ctx.Render<PublicStore>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        _ = cut.Find("[data-portal-store-balance='true']").TextContent.Should().Contain("500");
        IElement redeemBtn = cut.Find($"[data-store-redeem='{reward.Id}']");
        _ = redeemBtn.ClassList.Should().Contain("sa-touch-target");

        // 1-tap redeem.
        await cut.ClickElementAsync($"[data-store-redeem='{reward.Id}']");
        _ = storeService.RedeemRequests.Should().ContainSingle(r => r.ItemSlug == "tts");
        _ = cut.Find("[data-portal-store-balance='true']").TextContent.Should().Contain("350");
        _ = cut.Find("[data-portal-store-status='true']").TextContent.Should().Contain("Text to Speech");

        // Rate-limited second tap -> 429 inline alert, RedeemAsync not called again.
        rateLimiter.DenyNext(TimeSpan.FromSeconds(20));
        await cut.ClickElementAsync($"[data-store-redeem='{reward.Id}']");
        _ = storeService.RedeemRequests.Should().HaveCount(1);
        _ = cut.Find("[data-portal-store-rate-limit='true']").TextContent.Should().Contain("429");
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicProfile

    /// <summary>
    /// Verifies that anonymous visitors to <see cref="PublicProfile"/> are shown the
    /// <see cref="PortalAccessStatus.RequireViewerLogin"/> prompt with platform <c>flow=login</c> buttons.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicProfile")]
    public void PublicProfile_AnonymousVisitor_DisplaysRequireViewerLoginWithOAuthFlowLoginButtons()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");
        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedReadOnly,
            allowViewerLogin: true,
            availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick")]));

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/profile");

        IRenderedComponent<PublicProfile> cut = ctx.Render<PublicProfile>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        _ = cut.Find("[data-portal-gate='require-login']").Should().NotBeNull();
        IElement twitchBtn = cut.Find("[data-portal-gate-signin='twitch']");
        _ = twitchBtn.ClassList.Should().Contain("sa-touch-target");
        _ = twitchBtn.GetAttribute("href").Should().StartWith("/c/demo/auth/twitch/login?flow=login");
        _ = cut.Find("[data-portal-gate-signin='kick']").GetAttribute("href").Should().StartWith("/c/demo/auth/kick/login?flow=login");
        _ = cut.FindAll("[data-portal-profile-balance-section='true']").Should().BeEmpty();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies <see cref="PublicProfile"/> link callback banners, linked identities table/cards, <c>flow=link</c>
    /// Connect links, active-entry/cooldown Disconnect errors, last-platform guard, canonical balance, and
    /// viewer-scoped redemption history.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicProfile")]
    public async Task PublicProfile_LinkedIdentitiesConnectLinksLastPlatformGuardErrorsAndRedemptions_WorkEndToEnd()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");
        ViewerSessionCookiePayload viewer = CreateViewer(workspace.Id, "twitch", "tw-500", "alice", "Alice");

        WorkspaceViewerIdentity twitchId = CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-500", isPrimary: true);
        WorkspaceViewerIdentity kickId = CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "kick", "kick-500", isPrimary: false);

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: viewer,
            linkedIdentities: [twitchId, kickId],
            availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick"), new("youtube", "YouTube")]));

        WorkspaceViewerProfile canonical = new()
        {
            Id = viewer.ViewerProfileId,
            WorkspaceId = workspace.Id,
            LastKnownLogin = "alice",
            LastKnownDisplayName = "Alice",
            Points = 1200,
            WatchTimeSeconds = 5400,
            ChatXp = 750,
        };

        StubViewerProfileStore profileStore = new(canonical);
        StubViewerIdentityService identityService = new([twitchId, kickId])
        {
            NextUnlinkFailure = "Viewer is currently participating in an active engagement."
        };

        WorkspaceLoyaltyRedemption ownRedemption = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            StoreItemId = Guid.NewGuid(),
            ItemSlug = "hydrate",
            ItemTitle = "Hydrate Check",
            PlatformId = "kick",
            PlatformUserId = "kick-500",
            CostPoints = 100,
            Status = LoyaltyRedemptionStatus.Fulfilled,
            RedeemedAtUtc = new DateTimeOffset(2026, 6, 1, 16, 0, 0, TimeSpan.Zero),
        };

        WorkspaceLoyaltyRedemption otherRedemption = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            StoreItemId = Guid.NewGuid(),
            ItemSlug = "other",
            ItemTitle = "Someone Elses Reward",
            PlatformId = "twitch",
            PlatformUserId = "tw-999",
            CostPoints = 50,
            Status = LoyaltyRedemptionStatus.Fulfilled,
            RedeemedAtUtc = new DateTimeOffset(2026, 6, 1, 15, 0, 0, TimeSpan.Zero),
        };

        StubLoyaltyStoreService storeService = new([], [ownRedemption, otherRedemption], profileStore);

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IViewerProfileStore>(profileStore);
        _ = ctx.Services.AddSingleton<IViewerIdentityService>(identityService);
        _ = ctx.Services.AddSingleton<ILoyaltyStoreService>(storeService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/profile?linkStatus=linked&linkError=link_failed");
        IRenderedComponent<PublicProfile> cut = ctx.Render<PublicProfile>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        // Callback banners & canonical balance.
        _ = cut.Find("[data-portal-profile-link-status='true']").Should().NotBeNull();
        _ = cut.Find("[data-portal-profile-link-error='true']").Should().NotBeNull();
        _ = cut.Find("[data-portal-profile-points='true']").TextContent.Should().Contain("1,200");
        _ = cut.Find("[data-portal-profile-watchtime='true']").TextContent.Should().Contain("1h 30m");
        _ = cut.Find("[data-portal-profile-xp='true']").TextContent.Should().Contain("750 XP");

        // Linked identities + Connect YouTube link (not already linked) + Primary badge + unlink notice.
        _ = cut.Find("[data-profile-identity-primary='twitch']").TextContent.Trim().Should().Be("Primary");
        _ = cut.Find("[data-profile-unlink-notice='true']").TextContent.Should().Contain("0 points");
        IElement connectYt = cut.Find("[data-profile-connect='youtube']");
        _ = connectYt.ClassList.Should().Contain("sa-touch-target");
        _ = connectYt.GetAttribute("href").Should().Be("/c/demo/auth/youtube/login?flow=link&returnUrl=%2Fc%2Fdemo%2Fprofile");
        _ = cut.FindAll("[data-profile-connect='twitch']").Should().BeEmpty();

        // Viewer-filtered redemption history excludes other viewers.
        _ = cut.Find($"[data-portal-redemption-row='{ownRedemption.Id}']").TextContent.Should().Contain("Hydrate Check");
        _ = cut.FindAll($"[data-portal-redemption-row='{otherRedemption.Id}']").Should().BeEmpty();

        // Active-entry rejection surfaces cleanly on Disconnect.
        await cut.ClickElementAsync("[data-profile-disconnect='kick:kick-500']");
        _ = cut.Find("[data-profile-unlink-error='true']").TextContent.Should().Contain("active engagement");

        // Successful Disconnect removes Kick -> last remaining platform button is disabled (last-platform guard).
        identityService.NextUnlinkFailure = null;
        await cut.ClickElementAsync("[data-profile-disconnect='kick:kick-500']");
        _ = cut.Find("[data-profile-unlink-status='true']").TextContent.Should().Contain("0 points");
        _ = cut.Find("[data-profile-disconnect='twitch:tw-500']").HasAttribute("disabled").Should().BeTrue();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies cross-platform point transfers (<c>isPortalTransfer: true</c>), 429 rate limiting,
    /// and the privacy guard when <c>ui.public.leaderboards.view</c> is disabled (exact-handle mode
    /// with <c>autocomplete="off"</c>, <c>data-exact-handle-only="true"</c>, and non-enumerating errors).
    /// </summary>
    [Fact]
    [Trait("Member", "PublicProfile")]
    public async Task PublicProfile_CrossPlatformTransfersAndLeaderboardDisabledPrivacyGuard_WorkEndToEnd()
    {
        // 1. Leaderboards enabled: cross-platform Twitch -> Kick transfer succeeds with isPortalTransfer: true.
        using (BunitContext ctx = new())
        {
            Workspace workspace = CreateWorkspace("demo");
            ViewerSessionCookiePayload viewer = CreateViewer(workspace.Id, "twitch", "tw-1", "alice", "Alice");
            WorkspaceViewerIdentity twitchId = CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-1", isPrimary: true);

            StubPortalService portalService = new(CreatePortalContext(
                workspace,
                PortalAccessStatus.AllowedInteractive,
                canInteract: true,
                allowViewerActions: true,
                viewer: viewer,
                linkedIdentities: [twitchId],
                enabledPages: [new("leaderboards", "Leaderboards", "/c/demo/leaderboards", BuiltInPermissionKeys.UiPublicLeaderboardsView)],
                availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick")]));

            WorkspaceViewerProfile canonical = new()
            {
                Id = viewer.ViewerProfileId,
                WorkspaceId = workspace.Id,
                LastKnownLogin = "alice",
                LastKnownDisplayName = "Alice",
                Points = 500,
            };

            ViewerLoyaltyProfile kickRecipient = new(
                Guid.NewGuid(),
                workspace.Id,
                "kick",
                "kick-99",
                "kickfriend",
                "KickFriend",
                100,
                0,
                0,
                DateTimeOffset.UtcNow);

            StubViewerProfileStore profileStore = new(canonical, [kickRecipient]);
            StubLoyaltyPointsService pointsService = new(profileStore);
            StubLoyaltySettingsStore settingsStore = new(new WorkspaceLoyaltySettings
            {
                WorkspaceId = workspace.Id,
                AllowPointTransfers = true,
                AllowPortalPointTransfers = true,
                MinPointTransferAmount = 5,
                MaxPointTransferAmount = 200,
            });
            StubTransferPermissionService permissionService = new(allowTransfer: true);
            StubRateLimiter rateLimiter = new();

            _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
            _ = ctx.Services.AddSingleton<IViewerProfileStore>(profileStore);
            _ = ctx.Services.AddSingleton<ILoyaltyPointsService>(pointsService);
            _ = ctx.Services.AddSingleton<ILoyaltySettingsStore>(settingsStore);
            _ = ctx.Services.AddSingleton<IPermissionService>(permissionService);
            _ = ctx.Services.AddSingleton<IViewerPortalRateLimiter>(rateLimiter);

            ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/profile");
            IRenderedComponent<PublicProfile> cut = ctx.Render<PublicProfile>(p => p.Add(x => x.WorkspaceSlug, "demo"));

            IElement handleInput = cut.Find("[data-transfer-handle='true']");
            _ = handleInput.HasAttribute("data-exact-handle-only").Should().BeFalse();
            _ = cut.Find("[data-transfer-submit='true']").ClassList.Should().Contain("sa-touch-target");

            await cut.ChangeElementAsync("[data-transfer-platform='true']", "kick");
            await cut.ChangeElementAsync("[data-transfer-handle='true']", "kickfriend");
            await cut.ChangeElementAsync("[data-transfer-amount='true']", "50");
            await cut.InvokeAsync(() => cut.Find("[data-portal-profile-transfer-form='true']").SubmitAsync());

            _ = pointsService.LastPortalTransfer.Should().NotBeNull();
            _ = pointsService.LastPortalTransfer.Value.IsPortalTransfer.Should().BeTrue();
            _ = pointsService.LastPortalTransfer.Value.ToPlatformId.Should().Be("kick");
            _ = pointsService.LastPortalTransfer.Value.ToPlatformUserId.Should().Be("kick-99");
            _ = pointsService.LastPortalTransfer.Value.Amount.Should().Be(50);
            _ = cut.Find("[data-profile-transfer-status='true']").TextContent.Should().Contain("KickFriend");
            _ = cut.Find("[data-portal-profile-points='true']").TextContent.Should().Contain("450");

            // Rate limiter triggers 429 inline alert without calling TransferPointsAsync again.
            rateLimiter.DenyNext(TimeSpan.FromSeconds(30));
            await cut.ChangeElementAsync("[data-transfer-handle='true']", "kickfriend");
            await cut.ChangeElementAsync("[data-transfer-amount='true']", "10");
            await cut.InvokeAsync(() => cut.Find("[data-portal-profile-transfer-form='true']").SubmitAsync());
            _ = pointsService.TransferCallCount.Should().Be(1);
            _ = cut.Find("[data-profile-transfer-rate-limit='true']").TextContent.Should().Contain("429");
            _ = cut.FindAll("[style]").Should().BeEmpty();
        }

        // 2. Leaderboards disabled: exact-handle privacy guard & non-enumerating errors.
        using (BunitContext ctx = new())
        {
            Workspace workspace = CreateWorkspace("demo");
            ViewerSessionCookiePayload viewer = CreateViewer(workspace.Id, "twitch", "tw-1", "alice", "Alice");
            WorkspaceViewerIdentity twitchId = CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-1", isPrimary: true);

            StubPortalService portalService = new(CreatePortalContext(
                workspace,
                PortalAccessStatus.AllowedInteractive,
                canInteract: true,
                allowViewerActions: true,
                viewer: viewer,
                linkedIdentities: [twitchId],
                enabledPages: []));

            WorkspaceViewerProfile canonical = new()
            {
                Id = viewer.ViewerProfileId,
                WorkspaceId = workspace.Id,
                LastKnownLogin = "alice",
                LastKnownDisplayName = "Alice",
                Points = 500,
            };

            ViewerLoyaltyProfile existingTarget = new(
                Guid.NewGuid(),
                workspace.Id,
                "twitch",
                "tw-2",
                "existinguser",
                "ExistingUser",
                100,
                0,
                0,
                DateTimeOffset.UtcNow);

            StubViewerProfileStore profileStore = new(canonical, [existingTarget]);
            StubLoyaltyPointsService pointsService = new(profileStore)
            {
                ForcedFailureReason = "Recipient profile lookup failed for tw-2.",
            };
            StubLoyaltySettingsStore settingsStore = new(new WorkspaceLoyaltySettings
            {
                WorkspaceId = workspace.Id,
                AllowPointTransfers = true,
                AllowPortalPointTransfers = true,
            });
            StubTransferPermissionService permissionService = new(allowTransfer: true);

            _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
            _ = ctx.Services.AddSingleton<IViewerProfileStore>(profileStore);
            _ = ctx.Services.AddSingleton<ILoyaltyPointsService>(pointsService);
            _ = ctx.Services.AddSingleton<ILoyaltySettingsStore>(settingsStore);
            _ = ctx.Services.AddSingleton<IPermissionService>(permissionService);

            ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/profile");
            IRenderedComponent<PublicProfile> cut = ctx.Render<PublicProfile>(p => p.Add(x => x.WorkspaceSlug, "demo"));

            IElement handleInput = cut.Find("[data-transfer-handle='true']");
            _ = handleInput.GetAttribute("autocomplete").Should().Be("off");
            _ = handleInput.GetAttribute("data-exact-handle-only").Should().Be("true");
            _ = cut.FindAll("datalist").Should().BeEmpty();

            // Unknown handle -> generic non-enumerating error.
            await cut.ChangeElementAsync("[data-transfer-handle='true']", "doesnotexist");
            await cut.ChangeElementAsync("[data-transfer-amount='true']", "25");
            await cut.InvokeAsync(() => cut.Find("[data-portal-profile-transfer-form='true']").SubmitAsync());
            string unknownError = cut.Find("[data-profile-transfer-error='true']").TextContent.Trim();
            _ = unknownError.Should().NotContain("not found");

            // Existing handle that fails -> identical generic non-enumerating error (prevents oracle enumeration).
            await cut.ChangeElementAsync("[data-transfer-handle='true']", "existinguser");
            await cut.ChangeElementAsync("[data-transfer-amount='true']", "25");
            await cut.InvokeAsync(() => cut.Find("[data-portal-profile-transfer-form='true']").SubmitAsync());
            string existingError = cut.Find("[data-profile-transfer-error='true']").TextContent.Trim();
            _ = existingError.Should().Be(unknownError);
            _ = cut.FindAll("[style]").Should().BeEmpty();
        }
    }

    #endregion

    /// <summary>
    /// Creates a test workspace entity.
    /// </summary>
    private static Workspace CreateWorkspace(string slug) => new()
    {
        Id = Guid.NewGuid(),
        OwnerUserId = Guid.NewGuid(),
        Name = slug,
        Slug = slug,
        PrimaryPlatformId = "twitch",
        AllowAnonymousPublicPages = true,
        AllowViewerLogin = true,
        TimeZoneId = "UTC",
    };

    /// <summary>
    /// Creates a viewer session cookie payload.
    /// </summary>
    private static ViewerSessionCookiePayload CreateViewer(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        string displayName) => new(
        WorkspaceId: workspaceId,
        ViewerProfileId: Guid.NewGuid(),
        PlatformId: platformId,
        PlatformUserId: platformUserId,
        Login: login,
        DisplayName: displayName,
        Designations: PlatformUserDesignations.Follower,
        IssuedAtUtc: DateTimeOffset.UtcNow,
        ExpiresAtUtc: DateTimeOffset.UtcNow.AddHours(1));

    /// <summary>
    /// Creates a <see cref="PortalPageContext"/> for bUnit tests.
    /// </summary>
    private static PortalPageContext CreatePortalContext(
        Workspace workspace,
        PortalAccessStatus status,
        bool canInteract = false,
        bool allowViewerLogin = true,
        bool allowViewerActions = true,
        ViewerSessionCookiePayload? viewer = null,
        IReadOnlyList<WorkspaceViewerIdentity>? linkedIdentities = null,
        IReadOnlyList<PortalPageLink>? enabledPages = null,
        IReadOnlyList<PortalOAuthPlatformOption>? availablePlatforms = null) => new(
        Workspace: workspace,
        Viewer: viewer,
        LinkedIdentities: linkedIdentities ?? [],
        AccessStatus: status,
        CanInteract: canInteract,
        AllowAnonymous: workspace.AllowAnonymousPublicPages,
        AllowViewerLogin: allowViewerLogin,
        AllowViewerActions: allowViewerActions,
        EnabledPages: enabledPages ?? [],
        AvailableOAuthPlatforms: availablePlatforms ?? [new("twitch", "Twitch")],
        DenialReason: null,
        WorkspaceTimeZone: TimeZoneInfo.Utc);

    /// <summary>
    /// Creates a linked <see cref="WorkspaceViewerIdentity"/> for test fixtures.
    /// </summary>
    private static WorkspaceViewerIdentity CreateLinkedIdentity(
        Guid workspaceId,
        Guid profileId,
        string platformId,
        string platformUserId,
        bool isPrimary = true) => new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            ViewerProfileId = profileId,
            PlatformId = platformId,
            PlatformUserId = platformUserId,
            NormalizedLogin = platformUserId,
            DisplayName = $"{platformId}-{platformUserId}",
            IsPrimary = isPrimary,
            LinkedAtUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero),
        };

    /// <summary>
    /// Stub <see cref="IViewerPortalService"/> returning a preconfigured <see cref="PortalPageContext"/>.
    /// </summary>
    private sealed class StubPortalService(PortalPageContext context) : IViewerPortalService
    {
        /// <inheritdoc/>
        public ValueTask<PortalPageContext> EvaluatePageAccessAsync(
            string workspaceSlug,
            string pageViewPermissionKey,
            string? interactivePermissionKey = null,
            ViewerSessionCookiePayload? viewerOverride = null,
            CancellationToken ct = default) => ValueTask.FromResult(context);

        /// <inheritdoc/>
        public SimulcastPlatformEligibility EvaluateSimulcastEligibility(
            string? eligibilityRulesJson,
            IReadOnlyList<WorkspaceViewerIdentity> linkedIdentities,
            string workspaceSlug)
        {
            EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(eligibilityRulesJson);
            string[] allowed = rules.AllowedPlatformIds is null
                ? []
                : [.. rules.AllowedPlatformIds.Where(static x => !string.IsNullOrWhiteSpace(x))];
            if (allowed.Length == 0)
            {
                return new SimulcastPlatformEligibility(true, false, [], null, null);
            }

            string[] displayNames = [.. allowed.Select(PortalPlatformFormatting.FormatDisplayName)];
            string badge = displayNames.Length == 1 ? $"{displayNames[0]} Only" : $"{string.Join(" / ", displayNames)} Only";
            bool eligible = linkedIdentities.Any(id => allowed.Contains(id.PlatformId, StringComparer.OrdinalIgnoreCase));
            string? prompt = eligible ? null : $"Requires a linked {string.Join(" or ", displayNames)} account. Link your account on /c/{workspaceSlug}/profile.";
            return new SimulcastPlatformEligibility(eligible, true, allowed, badge, prompt);
        }

        /// <inheritdoc/>
        public ViewerSessionCookiePayload? GetCurrentViewer(Microsoft.AspNetCore.Http.HttpContext? httpContext, Guid workspaceId) => context.Viewer;
    }

    /// <summary>
    /// Stub <see cref="IViewerPortalRateLimiter"/> supporting controlled 429 denials.
    /// </summary>
    private sealed class StubRateLimiter : IViewerPortalRateLimiter
    {
        /// <summary>
        /// Remaining retry-after duration for the next single call, if denied.
        /// </summary>
        private TimeSpan? _denyNextRetryAfter;

        /// <summary>
        /// Causes the next <see cref="TryConsume"/> call to return a 429 rate-limit denial.
        /// </summary>
        public void DenyNext(TimeSpan retryAfter) => this._denyNextRetryAfter = retryAfter;

        /// <inheritdoc/>
        public ViewerPortalRateLimitResult TryConsume(Guid workspaceId, Guid? viewerProfileId, string? clientIp)
        {
            if (this._denyNextRetryAfter.HasValue)
            {
                TimeSpan retry = this._denyNextRetryAfter.Value;
                this._denyNextRetryAfter = null;
                return new ViewerPortalRateLimitResult(false, retry);
            }

            return new ViewerPortalRateLimitResult(true);
        }
    }

    /// <summary>
    /// In-memory <see cref="IViewerQueueService"/> stub for queue rendering, join/leave, and event publication.
    /// </summary>
    private sealed class StubViewerQueueService(IEventBus eventBus) : IViewerQueueService
    {
        /// <summary>
        /// Seeded queues.
        /// </summary>
        private readonly List<WorkspaceViewerQueue> _queues = [];

        /// <summary>
        /// Captured <see cref="JoinAsync"/> requests.
        /// </summary>
        public List<ViewerQueueJoinRequest> JoinRequests { get; } = [];

        /// <summary>
        /// Count of <see cref="LeaveAsync"/> invocations.
        /// </summary>
        public int LeaveCount { get; private set; }

        /// <summary>
        /// Seeds a queue entity with optional waiting entrants.
        /// </summary>
        public WorkspaceViewerQueue SeedQueue(
            Guid workspaceId,
            string title,
            EngagementInstanceStatus status,
            bool isPrimary = false,
            long entryCostPoints = 0,
            int? maxSize = null,
            string eligibilityRulesJson = "{}",
            IReadOnlyList<string>? initialWaitingDisplayNames = null)
        {
            WorkspaceViewerQueue queue = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Title = title,
                Slug = title.Replace(' ', '-'),
                Status = status,
                IsPrimary = isPrimary,
                EntryCostPoints = entryCostPoints,
                MaxSize = maxSize,
                EligibilityRulesJson = eligibilityRulesJson,
                RefundOnLeave = true,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };

            if (initialWaitingDisplayNames is not null)
            {
                int pos = 1;
                foreach (string name in initialWaitingDisplayNames)
                {
                    queue.Entries.Add(new WorkspaceViewerQueueEntry
                    {
                        Id = Guid.NewGuid(),
                        WorkspaceId = workspaceId,
                        QueueId = queue.Id,
                        PlatformId = "twitch",
                        PlatformUserId = $"seed-{pos}",
                        DisplayName = name,
                        Status = ViewerQueueEntryStatus.Waiting,
                        Position = pos++,
                        JoinedAtUtc = DateTimeOffset.UtcNow,
                        UpdatedAtUtc = DateTimeOffset.UtcNow,
                    });
                }
            }

            this._queues.Add(queue);
            return queue;
        }

        /// <summary>
        /// Adds an external waiting entrant directly to test live event refreshes.
        /// </summary>
        public void AddExternalEntrant(Guid queueId, string platformId, string platformUserId, string displayName, string? note = null)
        {
            WorkspaceViewerQueue queue = this._queues.First(q => q.Id == queueId);
            int nextPos = queue.Entries.Count == 0 ? 1 : queue.Entries.Max(static e => e.Position) + 1;
            queue.Entries.Add(new WorkspaceViewerQueueEntry
            {
                Id = Guid.NewGuid(),
                WorkspaceId = queue.WorkspaceId,
                QueueId = queue.Id,
                PlatformId = platformId,
                PlatformUserId = platformUserId,
                DisplayName = displayName,
                Note = note,
                Status = ViewerQueueEntryStatus.Waiting,
                Position = nextPos,
                JoinedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([.. this._queues.Where(q => q.WorkspaceId == workspaceId && (includeClosed || q.Status != EngagementInstanceStatus.Closed))]);

        /// <inheritdoc/>
        public async ValueTask<ViewerQueueJoinResult> JoinAsync(ViewerQueueJoinRequest request, CancellationToken cancellationToken = default)
        {
            this.JoinRequests.Add(request);
            WorkspaceViewerQueue? queue = this._queues.FirstOrDefault(q => q.WorkspaceId == request.WorkspaceId && q.Id == request.QueueId);
            if (queue is null)
            {
                return new ViewerQueueJoinResult(false, "queue_not_found");
            }

            int nextPos = queue.Entries.Count == 0 ? 1 : queue.Entries.Max(static e => e.Position) + 1;
            WorkspaceViewerQueueEntry entry = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = request.WorkspaceId,
                QueueId = queue.Id,
                ViewerProfileId = request.ViewerProfileId,
                PlatformId = request.PlatformId,
                PlatformUserId = request.PlatformUserId,
                DisplayName = request.DisplayName,
                Note = request.Note,
                Status = ViewerQueueEntryStatus.Waiting,
                Position = nextPos,
                PointsPaid = queue.EntryCostPoints,
                JoinedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            queue.Entries.Add(entry);
            await eventBus.PublishAsync(new ViewerQueueUpdatedEvent(queue.WorkspaceId, queue.Id, "Joined", queue.Status, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
            return new ViewerQueueJoinResult(true, Entry: entry, Queue: queue);
        }

        /// <inheritdoc/>
        public async ValueTask<ViewerQueueLeaveResult> LeaveAsync(Guid workspaceId, Guid queueId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default)
        {
            this.LeaveCount++;
            WorkspaceViewerQueue? queue = this._queues.FirstOrDefault(q => q.WorkspaceId == workspaceId && q.Id == queueId);
            WorkspaceViewerQueueEntry? entry = queue?.Entries.FirstOrDefault(e =>
                e.Status == ViewerQueueEntryStatus.Waiting
                && ((viewerProfileId.HasValue && e.ViewerProfileId == viewerProfileId.Value)
                    || (e.PlatformId == platformId && e.PlatformUserId == platformUserId)));
            if (queue is null || entry is null)
            {
                return new ViewerQueueLeaveResult(false, "not_in_queue");
            }

            entry.Status = ViewerQueueEntryStatus.Left;
            entry.PointsRefunded = queue.RefundOnLeave && entry.PointsPaid > 0;
            await eventBus.PublishAsync(new ViewerQueueUpdatedEvent(queue.WorkspaceId, queue.Id, "Left", queue.Status, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);
            return new ViewerQueueLeaveResult(true, Entry: entry, PointsRefunded: entry.PointsRefunded, RefundedAmount: entry.PointsRefunded ? entry.PointsPaid : 0);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(Guid workspaceId, Guid queueId, bool includeEntries = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerQueue?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(Guid workspaceId, string slug, bool includeEntries = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerQueue?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(Guid workspaceId, bool includeEntries = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerQueue?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> CreateDraftAsync(ViewerQueueDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UpdateAsync(Guid workspaceId, Guid queueId, ViewerQueueDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> OpenAsync(Guid workspaceId, Guid queueId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> LockAsync(Guid workspaceId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UnlockAsync(Guid workspaceId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> CloseAsync(Guid workspaceId, Guid queueId, bool? refundWaiting = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> SetPrimaryAsync(Guid workspaceId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerQueueDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourceQueueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerQueuePickResult> PickNextAsync(Guid workspaceId, Guid queueId, int count = 1, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerQueueClearResult> ClearAsync(Guid workspaceId, Guid queueId, bool? refundWaiting = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="IRaffleService"/> stub for giveaway rendering, entry, and live updates.
    /// </summary>
    private sealed class StubRaffleService(IEventBus eventBus) : IRaffleService
    {
        /// <summary>
        /// Seeded raffles.
        /// </summary>
        private readonly List<WorkspaceRaffle> _raffles = [];

        /// <summary>
        /// Captured <see cref="EnterAsync"/> requests.
        /// </summary>
        public List<RaffleEnterRequest> EnterRequests { get; } = [];

        /// <summary>
        /// Seeds a raffle entity with optional pre-drawn winner.
        /// </summary>
        public WorkspaceRaffle SeedRaffle(
            Guid workspaceId,
            string title,
            EngagementInstanceStatus status,
            bool isPrimary = false,
            long entryCostPoints = 0,
            int maxEntriesPerViewer = 1,
            string eligibilityRulesJson = "{}",
            string? winnerDisplayName = null)
        {
            WorkspaceRaffle raffle = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Title = title,
                Slug = title.Replace(' ', '-'),
                Status = status,
                IsPrimary = isPrimary,
                EntryCostPoints = entryCostPoints,
                MaxEntriesPerViewer = maxEntriesPerViewer,
                EligibilityRulesJson = eligibilityRulesJson,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };

            if (!string.IsNullOrWhiteSpace(winnerDisplayName))
            {
                raffle.Winners.Add(new WorkspaceRaffleWinner
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspaceId,
                    RaffleId = raffle.Id,
                    ViewerProfileId = Guid.NewGuid(),
                    PlatformId = "twitch",
                    PlatformUserId = "win-1",
                    DisplayName = winnerDisplayName,
                    DrawSequence = 1,
                    DrawnAtUtc = DateTimeOffset.UtcNow,
                });
            }

            this._raffles.Add(raffle);
            return raffle;
        }

        /// <summary>
        /// Adds a drawn winner directly to test live event refreshes.
        /// </summary>
        public void AddWinner(Guid raffleId, string displayName)
        {
            WorkspaceRaffle raffle = this._raffles.First(r => r.Id == raffleId);
            raffle.Winners.Add(new WorkspaceRaffleWinner
            {
                Id = Guid.NewGuid(),
                WorkspaceId = raffle.WorkspaceId,
                RaffleId = raffle.Id,
                ViewerProfileId = Guid.NewGuid(),
                PlatformId = "twitch",
                PlatformUserId = "win-live",
                DisplayName = displayName,
                DrawSequence = raffle.Winners.Count + 1,
                DrawnAtUtc = DateTimeOffset.UtcNow,
            });
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([.. this._raffles.Where(r => r.WorkspaceId == workspaceId && (includeClosed || r.Status != EngagementInstanceStatus.Closed))]);

        /// <inheritdoc/>
        public async ValueTask<RaffleEnterResult> EnterAsync(RaffleEnterRequest request, CancellationToken cancellationToken = default)
        {
            this.EnterRequests.Add(request);
            WorkspaceRaffle? raffle = this._raffles.FirstOrDefault(r => r.WorkspaceId == request.WorkspaceId && r.Id == request.RaffleId);
            if (raffle is null)
            {
                return new RaffleEnterResult(false, "raffle_not_found");
            }

            WorkspaceRaffleEntry? existing = raffle.Entries.FirstOrDefault(e => e.PlatformId == request.PlatformId && e.PlatformUserId == request.PlatformUserId);
            if (existing is null)
            {
                existing = new WorkspaceRaffleEntry
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = request.WorkspaceId,
                    RaffleId = raffle.Id,
                    ViewerProfileId = request.ViewerProfileId ?? Guid.NewGuid(),
                    PlatformId = request.PlatformId,
                    PlatformUserId = request.PlatformUserId,
                    DisplayName = request.DisplayName,
                    PurchasedEntries = request.RequestedEntries,
                    EffectiveTickets = request.RequestedEntries,
                    EnteredAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                };
                raffle.Entries.Add(existing);
            }
            else
            {
                existing.PurchasedEntries += request.RequestedEntries;
                existing.EffectiveTickets += request.RequestedEntries;
            }

            await eventBus.PublishAsync(
                new RaffleUpdatedEvent(raffle.WorkspaceId, raffle.Id, "Entered", raffle.Status, raffle.IsPrimary, raffle.Title, raffle.Slug, raffle.Entries.Count, raffle.Entries.Sum(static e => e.EffectiveTickets), raffle.Winners.Count, DateTimeOffset.UtcNow),
                cancellationToken).ConfigureAwait(false);

            return new RaffleEnterResult(true, Entry: existing, Raffle: raffle, PointsCharged: raffle.EntryCostPoints * request.RequestedEntries);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetByIdAsync(Guid workspaceId, Guid raffleId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceRaffle?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceRaffle?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceRaffle?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> CreateDraftAsync(RaffleDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UpdateAsync(Guid workspaceId, Guid raffleId, RaffleDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> OpenAsync(Guid workspaceId, Guid raffleId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> LockAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UnlockAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> CloseAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<RaffleCancelResult> CancelAndClearAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> SetPrimaryAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<RaffleDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourceRaffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<RaffleDrawResult> DrawWinnerAsync(Guid workspaceId, Guid raffleId, bool isReroll = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltyStoreService"/> stub for store catalog, redemptions, and history.
    /// </summary>
    private sealed class StubLoyaltyStoreService(
        IReadOnlyList<WorkspaceLoyaltyStoreItem> items,
        IReadOnlyList<WorkspaceLoyaltyRedemption> redemptions,
        StubViewerProfileStore? profileStore = null) : ILoyaltyStoreService
    {
        /// <summary>
        /// Captured <see cref="RedeemAsync"/> requests.
        /// </summary>
        public List<LoyaltyRedemptionRequest> RedeemRequests { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(Guid workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyStoreItem>>([.. items.Where(i => i.WorkspaceId == workspaceId && (!enabledOnly || i.IsEnabled))]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(Guid workspaceId, LoyaltyRedemptionStatus? status = null, int limit = 100, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyRedemption>>([.. redemptions.Where(r => r.WorkspaceId == workspaceId && (!status.HasValue || r.Status == status.Value)).Take(limit)]);

        /// <inheritdoc/>
        public ValueTask<LoyaltyRedemptionResult> RedeemAsync(LoyaltyRedemptionRequest request, CancellationToken cancellationToken = default)
        {
            this.RedeemRequests.Add(request);
            WorkspaceLoyaltyStoreItem? item = items.FirstOrDefault(i => i.WorkspaceId == request.WorkspaceId && string.Equals(i.Slug, request.ItemSlug, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                return ValueTask.FromResult(new LoyaltyRedemptionResult(false, LoyaltyRedemptionOutcome.ItemNotFound));
            }

            long remaining = 0L;
            if (profileStore is not null)
            {
                profileStore.Canonical.Points = Math.Max(0L, profileStore.Canonical.Points - item.CostPoints);
                remaining = profileStore.Canonical.Points;
            }

            return ValueTask.FromResult(new LoyaltyRedemptionResult(
                Succeeded: true,
                Outcome: LoyaltyRedemptionOutcome.Fulfilled,
                Item: item,
                PointsSpent: item.CostPoints,
                RemainingBalance: remaining));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyStoreItem?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyStoreItem?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem> SaveItemAsync(WorkspaceLoyaltyStoreItem item, CancellationToken cancellationToken = default) => ValueTask.FromResult(item);
        /// <inheritdoc/>
        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(Guid workspaceId, Guid redemptionId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyRedemption?>(null);
        /// <inheritdoc/>
        public ValueTask<LoyaltyRefundResult> RefundRedemptionAsync(Guid workspaceId, Guid redemptionId, Guid? moderatedByPanelUserId = null, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="IViewerIdentityService"/> stub supporting linked identity listing and controlled disconnect outcomes.
    /// </summary>
    private sealed class StubViewerIdentityService(IReadOnlyList<WorkspaceViewerIdentity> initialIdentities) : IViewerIdentityService
    {
        /// <summary>
        /// Mutable list of linked identities.
        /// </summary>
        private readonly List<WorkspaceViewerIdentity> _identities = [.. initialIdentities];

        /// <summary>
        /// Optional failure reason returned on the next <see cref="DisconnectIdentityAsync"/> call.
        /// </summary>
        public string? NextUnlinkFailure { get; set; }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([.. this._identities.Where(i => i.WorkspaceId == workspaceId && i.ViewerProfileId == viewerProfileId)]);

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(
            Guid workspaceId,
            Guid viewerProfileId,
            string platformId,
            string platformUserId,
            Guid? actorUserId = null,
            string? actorDisplayName = null,
            AuditSource auditSource = AuditSource.WebUI,
            CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(this.NextUnlinkFailure))
            {
                return ValueTask.FromResult(new ViewerIdentityUnlinkResult(false, this.NextUnlinkFailure));
            }

            if (this._identities.Count <= 1)
            {
                return ValueTask.FromResult(new ViewerIdentityUnlinkResult(false, "Cannot disconnect the last remaining identity."));
            }

            WorkspaceViewerIdentity? target = this._identities.FirstOrDefault(i =>
                string.Equals(i.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return ValueTask.FromResult(new ViewerIdentityUnlinkResult(false, "Identity not found."));
            }

            _ = this._identities.Remove(target);
            return ValueTask.FromResult(new ViewerIdentityUnlinkResult(true, CanonicalProfileId: viewerProfileId, FreshProfileId: Guid.NewGuid(), Identity: target));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(null);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> stub holding a mutable canonical profile and login-lookup profiles.
    /// </summary>
    private sealed class StubViewerProfileStore(
        WorkspaceViewerProfile canonicalProfile,
        IReadOnlyList<ViewerLoyaltyProfile>? lookupProfiles = null) : IViewerProfileStore
    {
        /// <summary>
        /// Gets the mutable canonical viewer profile.
        /// </summary>
        public WorkspaceViewerProfile Canonical { get; } = canonicalProfile;

        /// <summary>
        /// Lookup profiles returned by <see cref="GetProfileByLoginAsync"/>.
        /// </summary>
        private readonly IReadOnlyList<ViewerLoyaltyProfile> _lookupProfiles = lookupProfiles ?? [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Canonical.WorkspaceId == workspaceId && this.Canonical.Id == viewerProfileId ? this.Canonical : null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._lookupProfiles.FirstOrDefault(p =>
                p.WorkspaceId == workspaceId
                && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.LastKnownLogin, login, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
    /// Captures cross-platform portal point transfers against <see cref="StubViewerProfileStore"/>.
    /// </summary>
    private sealed class StubLoyaltyPointsService(StubViewerProfileStore profileStore) : ILoyaltyPointsService
    {
        /// <summary>
        /// Gets the last captured cross-platform transfer call arguments.
        /// </summary>
        public (string FromPlatformId, string FromPlatformUserId, string ToPlatformId, string ToPlatformUserId, long Amount, bool IsPortalTransfer)? LastPortalTransfer { get; private set; }

        /// <summary>
        /// Gets the number of times <c>TransferPointsAsync</c> was invoked.
        /// </summary>
        public int TransferCallCount { get; private set; }

        /// <summary>
        /// Gets or sets an optional forced failure reason returned instead of succeeding.
        /// </summary>
        public string? ForcedFailureReason { get; set; }

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TransferPointsAsync(
            Guid workspaceId,
            string fromPlatformId,
            string fromPlatformUserId,
            string toPlatformId,
            string toPlatformUserId,
            long amount,
            bool isPortalTransfer = false,
            CancellationToken cancellationToken = default)
        {
            this.TransferCallCount++;
            this.LastPortalTransfer = (fromPlatformId, fromPlatformUserId, toPlatformId, toPlatformUserId, amount, isPortalTransfer);

            if (!string.IsNullOrWhiteSpace(this.ForcedFailureReason))
            {
                return ValueTask.FromResult(new PointTransferResult(false, this.ForcedFailureReason));
            }

            profileStore.Canonical.Points -= amount;
            return ValueTask.FromResult(new PointTransferResult(true));
        }

        /// <inheritdoc/>
        public ValueTask<long> GetBalanceAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(profileStore.Canonical.Points);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AddPointsAsync(Guid workspaceId, string platformId, string platformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> TakePointsAsync(Guid workspaceId, string platformId, string platformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<int> GiveAllActiveAsync(Guid workspaceId, long amount, TimeSpan? activeWindow = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, bool isPortalTransfer, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetLeaderboardAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);
        /// <inheritdoc/>
        public decimal CalculateTierMultiplier(SubscriptionTier tier, WorkspaceLoyaltySettings settings) => 1.0m;
        /// <inheritdoc/>
        public SubscriptionTier ParseSubscriptionTier(string? rawTier) => SubscriptionTier.None;
        /// <inheritdoc/>
        public ValueTask<WatchTimeTickResult> AwardWatchTimeTickAsync(Guid workspaceId, IReadOnlyList<ActiveViewerWatchInfo> viewers, bool isStreamOnline, long elapsedSeconds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointsAwardResult> AwardSubscriptionBonusAsync(Guid workspaceId, string platformId, string platformUserId, SubscriptionTier tier, bool isResub, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PointsAwardResult> AwardGiftSubBonusAsync(Guid workspaceId, string platformId, string giverPlatformUserId, int giftCount, SubscriptionTier tier, IReadOnlyList<string>? recipientPlatformUserIds = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAllWorkspacesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="ILoyaltySettingsStore"/> returning configured workspace loyalty settings.
    /// </summary>
    private sealed class StubLoyaltySettingsStore(WorkspaceLoyaltySettings settings) : ILoyaltySettingsStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltySettings?>(settings);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([settings.WorkspaceId]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings updated, CancellationToken cancellationToken = default) => ValueTask.FromResult(updated);
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> evaluating <see cref="BuiltInPermissionKeys.UiPublicPointsTransfer"/>.
    /// </summary>
    private sealed class StubTransferPermissionService(bool allowTransfer) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) => string.Equals(permissionKey, BuiltInPermissionKeys.UiPublicPointsTransfer, StringComparison.OrdinalIgnoreCase)
                ? ValueTask.FromResult(allowTransfer
                    ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                    : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied"))
                : ValueTask.FromResult(new PermissionEvaluationResult(false, PermissionState.Inherit, "Inherited"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
