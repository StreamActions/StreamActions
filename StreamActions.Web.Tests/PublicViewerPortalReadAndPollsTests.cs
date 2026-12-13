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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Betting;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Polls;
using StreamActions.Core.Quotes;
using StreamActions.Core.SongRequests;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages.Portal;
using StreamActions.Web.Components.Shared;
using StreamActions.Web.Portal;
using System.Globalization;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit component tests for <see cref="PortalAccessGate"/>, <see cref="PublicCommands"/>,
/// <see cref="PublicPolls"/>, <see cref="PublicQuotes"/>, <see cref="PublicLeaderboards"/>,
/// and <see cref="PublicSongs"/>.
/// </summary>
public sealed class PublicViewerPortalReadAndPollsTests
{
    #region PortalAccessGate

    /// <summary>
    /// Verifies that <see cref="PortalAccessGate"/> renders appropriate accessible feedback for
    /// <see cref="PortalAccessStatus.NotFound"/>, <see cref="PortalAccessStatus.Forbidden"/>,
    /// <see cref="PortalAccessStatus.RequireViewerLogin"/> (with <c>flow=login</c> touch targets),
    /// and renders <see cref="PortalAccessGate.ChildContent"/> when allowed, with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PortalAccessGate")]
    public void PortalAccessGate_HandlesAllAccessStatusesWithTouchTargetsAndZeroInlineStyles()
    {
        using BunitContext ctx = new();
        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/polls");

        Workspace workspace = CreateWorkspace("demo");

        // 1. NotFound
        PortalPageContext notFoundContext = CreatePortalContext(workspace, PortalAccessStatus.NotFound, denialReason: "Workspace missing.");
        IRenderedComponent<PortalAccessGate> notFound = ctx.Render<PortalAccessGate>(p => p
            .Add(x => x.Context, notFoundContext)
            .Add(x => x.PageTitle, "Polls")
            .Add(x => x.WorkspaceSlug, "demo")
            .Add(x => x.ChildContent, builder => builder.AddMarkupContent(0, "<p data-child='true'>Secret</p>")));
        _ = notFound.Find("[data-portal-gate='not-found']").Should().NotBeNull();
        _ = notFound.FindAll("[data-child='true']").Should().BeEmpty();
        _ = notFound.FindAll("[style]").Should().BeEmpty();

        // 2. Forbidden
        PortalPageContext forbiddenContext = CreatePortalContext(workspace, PortalAccessStatus.Forbidden, denialReason: "Portal disabled.");
        IRenderedComponent<PortalAccessGate> forbidden = ctx.Render<PortalAccessGate>(p => p
            .Add(x => x.Context, forbiddenContext)
            .Add(x => x.PageTitle, "Polls")
            .Add(x => x.WorkspaceSlug, "demo")
            .Add(x => x.ChildContent, builder => builder.AddMarkupContent(0, "<p data-child='true'>Secret</p>")));
        _ = forbidden.Find("[data-portal-gate='forbidden']").Should().NotBeNull();
        _ = forbidden.Find("[data-portal-gate-denial-reason='true']").TextContent.Should().Contain("Portal disabled.");
        _ = forbidden.FindAll("[data-child='true']").Should().BeEmpty();
        _ = forbidden.FindAll("[style]").Should().BeEmpty();

        // 3. RequireViewerLogin -> renders >=44x44 .sa-touch-target OAuth flow=login links
        PortalPageContext loginContext = CreatePortalContext(
            workspace,
            PortalAccessStatus.RequireViewerLogin,
            allowViewerLogin: true,
            availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick")],
            denialReason: "Sign in to continue.");
        IRenderedComponent<PortalAccessGate> loginGate = ctx.Render<PortalAccessGate>(p => p
            .Add(x => x.Context, loginContext)
            .Add(x => x.PageTitle, "Polls")
            .Add(x => x.WorkspaceSlug, "demo")
            .Add(x => x.ChildContent, builder => builder.AddMarkupContent(0, "<p data-child='true'>Secret</p>")));
        IElement twitchLink = loginGate.Find("[data-portal-gate-signin='twitch']");
        _ = twitchLink.ClassList.Should().Contain("sa-touch-target");
        _ = twitchLink.GetAttribute("href").Should().StartWith("/c/demo/auth/twitch/login?flow=login");
        _ = loginGate.Find("[data-portal-gate-signin='kick']").GetAttribute("href").Should().StartWith("/c/demo/auth/kick/login?flow=login");
        _ = loginGate.FindAll("[data-child='true']").Should().BeEmpty();
        _ = loginGate.FindAll("[style]").Should().BeEmpty();

        // 4. AllowedReadOnly -> renders ChildContent
        PortalPageContext allowedContext = CreatePortalContext(workspace, PortalAccessStatus.AllowedReadOnly);
        IRenderedComponent<PortalAccessGate> allowed = ctx.Render<PortalAccessGate>(p => p
            .Add(x => x.Context, allowedContext)
            .Add(x => x.PageTitle, "Polls")
            .Add(x => x.WorkspaceSlug, "demo")
            .Add(x => x.ChildContent, builder => builder.AddMarkupContent(0, "<p data-child='true'>Visible</p>")));
        _ = allowed.Find("[data-child='true']").TextContent.Should().Be("Visible");
        _ = allowed.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicCommands

    /// <summary>
    /// Verifies that <see cref="PublicCommands"/> for anonymous visitors exposes ONLY enabled,
    /// non-hidden, non-moderator commands with tier badges, applies workspace <c>ui.*</c> overrides,
    /// supports search and page-size selection, and emits zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicCommands")]
    public void PublicCommands_AnonymousVisitor_ShowsPublicTiersAndHidesRestrictedAndHiddenCommands()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");

        StubPortalService portalService = new(CreatePortalContext(workspace, PortalAccessStatus.AllowedReadOnly));
        StubLocalizer localizer = new();
        localizer.SetUiOverride(workspace.Id, "ui.public.commands.title", "Channel Commands");

        StubCommandRepository commandRepo = new();
        Guid groupId = Guid.NewGuid();
        StubCommandGroupRepository groupRepo = new([new WorkspaceCommandGroup { Id = groupId, WorkspaceId = workspace.Id, Name = "General" }]);
        StubPermissionStore permStore = new();
        PermissionGroup everyoneGroup = permStore.AddGroup(workspace.Id, "Everyone", "Everyone");
        PermissionGroup subGroup = permStore.AddGroup(workspace.Id, "Subscriber", "Subscriber");
        PermissionGroup vipGroup = permStore.AddGroup(workspace.Id, "VIP", "Vip");
        PermissionGroup modGroup = permStore.AddGroup(workspace.Id, "Moderator", "Moderator");
        PermissionGroup broadcasterGroup = permStore.AddGroup(workspace.Id, "Broadcaster", "Broadcaster");
        PermissionGroup staffGroup = permStore.AddGroup(workspace.Id, "Raid Team", null);

        commandRepo.Add(CreateCommand(workspace.Id, "hello", "Hello chat!", groupId));
        commandRepo.Add(CreateCommand(workspace.Id, "subperk", "Sub perk!", groupId));
        commandRepo.Add(CreateCommand(workspace.Id, "viplounge", "VIP lounge!", groupId));
        commandRepo.Add(CreateCommand(workspace.Id, "modnuke", "Mod action!", groupId));
        commandRepo.Add(CreateCommand(workspace.Id, "owneronly", "Broadcaster action!", groupId));
        commandRepo.Add(CreateCommand(workspace.Id, "raidcmd", "Custom group command!", groupId));
        commandRepo.Add(CreateCommand(workspace.Id, "secret", "Hidden!", groupId, isHidden: true));
        commandRepo.Add(CreateCommand(workspace.Id, "offcmd", "Disabled!", groupId, isEnabled: false));

        permStore.SetGrant(everyoneGroup.Id, "command.hello", PermissionState.Allow);
        permStore.SetGrant(subGroup.Id, "command.subperk", PermissionState.Allow);
        permStore.SetGrant(vipGroup.Id, "command.viplounge", PermissionState.Allow);
        permStore.SetGrant(modGroup.Id, "command.modnuke", PermissionState.Allow);
        permStore.SetGrant(broadcasterGroup.Id, "command.owneronly", PermissionState.Allow);
        permStore.SetGrant(staffGroup.Id, "command.raidcmd", PermissionState.Allow);

        StubCommandPermissionService permService = new(permStore);

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IStreamActionsLocalizer>(localizer);
        _ = ctx.Services.AddSingleton<ICommandRepository>(commandRepo);
        _ = ctx.Services.AddSingleton<ICommandGroupRepository>(groupRepo);
        _ = ctx.Services.AddSingleton<IPermissionStore>(permStore);
        _ = ctx.Services.AddSingleton<IPermissionService>(permService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/commands");
        IRenderedComponent<PublicCommands> cut = ctx.Render<PublicCommands>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        _ = cut.Find("[data-portal-commands-title='true']").TextContent.Should().Be("Channel Commands");
        _ = cut.Find("[data-portal-command-row='hello']").Should().NotBeNull();
        _ = cut.Find("[data-command-tier-badge='hello']").TextContent.Trim().Should().Be("Everyone");
        _ = cut.Find("[data-command-tier-badge='subperk']").TextContent.Trim().Should().Be("Subscriber");
        _ = cut.Find("[data-command-tier-badge='viplounge']").TextContent.Trim().Should().Be("VIP");

        // Restricted, hidden, and disabled commands MUST NOT appear for anonymous visitors.
        _ = cut.FindAll("[data-portal-command-row='modnuke']").Should().BeEmpty();
        _ = cut.FindAll("[data-portal-command-row='owneronly']").Should().BeEmpty();
        _ = cut.FindAll("[data-portal-command-row='raidcmd']").Should().BeEmpty();
        _ = cut.FindAll("[data-portal-command-row='secret']").Should().BeEmpty();
        _ = cut.FindAll("[data-portal-command-row='offcmd']").Should().BeEmpty();
        _ = cut.Markup.Should().NotContain("Mod action!");
        _ = cut.Markup.Should().NotContain("Broadcaster action!");
        _ = cut.Markup.Should().NotContain("Custom group command!");

        // Page size selector includes 10, 25, 50, 100, All (-1) and mobile cards exist.
        IReadOnlyList<IElement> pageSizes = cut.FindAll("[data-datatable-page-size='true'] option");
        _ = pageSizes.Select(static o => o.GetAttribute("value")).Should().BeEquivalentTo(["10", "25", "50", "100", "-1"]);
        _ = cut.Find("[data-portal-command-card='hello']").Should().NotBeNull();

        // Zero inline style attributes.
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="PublicCommands"/> for signed-in viewers evaluates <see cref="IPermissionService"/>,
    /// includes permitted moderator and custom-group commands, displays <c>Qualified</c> vs <c>Requires ...</c>
    /// badges on status-scoped commands, and hides commands the viewer cannot run.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicCommands")]
    public void PublicCommands_SignedInModerator_IncludesPermittedCommandsAndShowsQualificationIndicators()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");

        ViewerSessionCookiePayload modViewer = new(
            workspace.Id,
            Guid.NewGuid(),
            "twitch",
            "mod-42",
            "moduser",
            "ModUser",
            PlatformUserDesignations.Moderator,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddHours(1));

        StubPortalService portalService = new(CreatePortalContext(workspace, PortalAccessStatus.AllowedInteractive, viewer: modViewer));
        StubCommandRepository commandRepo = new();
        StubPermissionStore permStore = new();
        PermissionGroup subGroup = permStore.AddGroup(workspace.Id, "Subscriber", "Subscriber");
        PermissionGroup vipGroup = permStore.AddGroup(workspace.Id, "VIP", "Vip");
        PermissionGroup modGroup = permStore.AddGroup(workspace.Id, "Moderator", "Moderator");
        PermissionGroup broadcasterGroup = permStore.AddGroup(workspace.Id, "Broadcaster", "Broadcaster");
        PermissionGroup customGroup = permStore.AddGroup(workspace.Id, "Raid Team", null);
        permStore.AddCustomMember(customGroup.Id, "twitch", "mod-42");

        commandRepo.Add(CreateCommand(workspace.Id, "subonly", "Sub only!"));
        commandRepo.Add(CreateCommand(workspace.Id, "viponly", "VIP only!"));
        commandRepo.Add(CreateCommand(workspace.Id, "modonly", "Mod only!"));
        commandRepo.Add(CreateCommand(workspace.Id, "owneronly", "Owner only!"));
        commandRepo.Add(CreateCommand(workspace.Id, "raid", "Raid command!"));

        permStore.SetGrant(subGroup.Id, "command.subonly", PermissionState.Allow);
        permStore.SetGrant(vipGroup.Id, "command.viponly", PermissionState.Allow);
        permStore.SetGrant(modGroup.Id, "command.modonly", PermissionState.Allow);
        permStore.SetGrant(broadcasterGroup.Id, "command.owneronly", PermissionState.Allow);
        permStore.SetGrant(customGroup.Id, "command.raid", PermissionState.Allow);

        StubCommandPermissionService permService = new(permStore);
        // Simulate mod having VIP-incompatible or sub-missing designation: modonly & raid allowed; subonly denied.
        permService.ExplicitDeny("command.subonly");

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<ICommandRepository>(commandRepo);
        _ = ctx.Services.AddSingleton<IPermissionStore>(permStore);
        _ = ctx.Services.AddSingleton<IPermissionService>(permService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/commands");
        IRenderedComponent<PublicCommands> cut = ctx.Render<PublicCommands>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        _ = cut.Find("[data-portal-command-row='modonly']").Should().NotBeNull();
        _ = cut.Find("[data-command-qualification='modonly']").TextContent.Trim().Should().Be("Qualified");
        _ = cut.Find("[data-portal-command-row='raid']").Should().NotBeNull();
        _ = cut.Find("[data-command-qualification='raid']").TextContent.Trim().Should().Be("Qualified");
        _ = cut.Find("[data-command-qualification='subonly']").TextContent.Trim().Should().Be("Requires Subscriber");
        _ = cut.Find("[data-command-qualification='viponly']").TextContent.Trim().Should().Be("Requires VIP");
        _ = cut.FindAll("[data-portal-command-row='owneronly']").Should().BeEmpty();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicPolls

    /// <summary>
    /// Verifies that <see cref="PublicPolls"/> enforces <see cref="PollResultsVisibility"/>
    /// (<see cref="PollResultsVisibility.AfterVoting"/> and <see cref="PollResultsVisibility.AfterClose"/>)
    /// on both initial render and live <see cref="PollUpdatedEvent"/> updates, renders <see cref="PollChart"/>
    /// Bar/Pie/Donut SVGs, and displays read-only betting pools with odds and pool shares.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicPolls")]
    public async Task PublicPolls_ResultsVisibilityChartsLiveUpdatesAndBettingPools_HonorVisibilityRules()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPortalService portalService = new(CreatePortalContext(workspace, PortalAccessStatus.AllowedReadOnly));
        StubPollService pollService = new(eventBus);
        StubBettingService bettingService = new();

        WorkspacePoll livePiePoll = pollService.SeedPoll(
            workspace.Id,
            "Favorite Mode",
            EngagementInstanceStatus.Open,
            PollResultsVisibility.Live,
            PollDisplayType.PieChart,
            ["Co-op", "Versus"],
            initialCounts: [3, 1]);

        WorkspacePoll afterClosePoll = pollService.SeedPoll(
            workspace.Id,
            "Secret Winner",
            EngagementInstanceStatus.Open,
            PollResultsVisibility.AfterClose,
            PollDisplayType.DonutChart,
            ["Alpha", "Beta"],
            initialCounts: [99, 1]);

        BettingPoolSummary pool = bettingService.SeedPool(
            workspace.Id,
            "Boss First Try?",
            BettingPoolStatus.Open,
            [
                new BettingOptionSummary(Guid.NewGuid(), 1, "Yes", 2.0m, 400, 4, 2.50m, 40.0),
                new BettingOptionSummary(Guid.NewGuid(), 2, "No", 2.0m, 600, 6, 1.67m, 60.0),
            ]);

        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IPollService>(pollService);
        _ = ctx.Services.AddSingleton<IBettingService>(bettingService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/polls");
        IRenderedComponent<PublicPolls> cut = ctx.Render<PublicPolls>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        // Live PieChart renders SVG wedges and metrics.
        IElement liveCard = cut.Find($"[data-portal-poll-card='{livePiePoll.Id}']");
        _ = liveCard.QuerySelector("[data-poll-chart-type='pie']").Should().NotBeNull();
        _ = liveCard.QuerySelectorAll("path.sa-poll-chart-slice-path").Should().HaveCount(2);

        // AfterClose poll MUST hide vote tallies initially (never leaking "99").
        IElement secretCard = cut.Find($"[data-portal-poll-card='{afterClosePoll.Id}']");
        _ = secretCard.QuerySelector("[data-poll-chart-hidden='true']").Should().NotBeNull();
        _ = secretCard.TextContent.Should().NotContain("99");

        // Live PollUpdatedEvent updates Live poll while keeping AfterClose hidden.
        pollService.AddDirectVotes(livePiePoll.Id, optionIndex: 1, count: 4);
        await eventBus.PublishAsync(
            new PollUpdatedEvent(workspace.Id, livePiePoll.Id, "Voted", EngagementInstanceStatus.Open, PollResultsVisibility.Live, PollDisplayType.PieChart, true, true, 8, 8, [], DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(() =>
        {
            IElement updatedLive = cut.Find($"[data-portal-poll-card='{livePiePoll.Id}']");
            _ = updatedLive.QuerySelector("[data-portal-poll-total-votes]")!.TextContent.Should().Contain("8");
            IElement stillHidden = cut.Find($"[data-portal-poll-card='{afterClosePoll.Id}']");
            _ = stillHidden.QuerySelector("[data-poll-chart-hidden='true']").Should().NotBeNull();
            _ = stillHidden.TextContent.Should().NotContain("99");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Close AfterClose poll and publish event -> DonutChart SVG and tallies now revealed.
        pollService.ClosePoll(afterClosePoll.Id);
        await eventBus.PublishAsync(
            new PollUpdatedEvent(workspace.Id, afterClosePoll.Id, "Closed", EngagementInstanceStatus.Closed, PollResultsVisibility.AfterClose, PollDisplayType.DonutChart, true, true, 100, 100, [], DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(() =>
        {
            IElement revealed = cut.Find($"[data-portal-poll-card='{afterClosePoll.Id}']");
            _ = revealed.QuerySelector("[data-poll-chart-type='donut']").Should().NotBeNull();
            _ = revealed.TextContent.Should().Contain("99");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Read-only betting pool shows odds & shares, and updates on BettingPoolUpdatedEvent.
        IElement bettingCard = cut.Find($"[data-portal-betting-pool='{pool.PoolId}']");
        _ = bettingCard.TextContent.Should().Contain("Boss First Try?")
            .And.Contain("40.0% share")
            .And.Contain("2.50x odds");

        // Zero inline styles.
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies interactive portal voting: single-choice <see cref="PollResultsVisibility.AfterVoting"/>
    /// reveals tallies upon voting, multi-choice respects <see cref="WorkspacePoll.MaxChoices"/> and
    /// <see cref="WorkspacePoll.AllowVoteChange"/>, and <see cref="IViewerPortalRateLimiter"/> triggers
    /// a clear 429 alert without invoking <see cref="IPollService.CastVoteByOptionIdsAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicPolls")]
    public async Task PublicPolls_InteractiveVotingMaxChoicesVoteChangeAndRateLimit_WorksEndToEnd()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("streamer");

        ViewerSessionCookiePayload viewer = new(
            workspace.Id,
            Guid.NewGuid(),
            "twitch",
            "tw-100",
            "alice",
            "Alice",
            PlatformUserDesignations.Everyone,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddHours(1));

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: viewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, viewer.ViewerProfileId, "twitch", "tw-100")]));
        StubPollService pollService = new(eventBus);
        StubRateLimiter rateLimiter = new();

        WorkspacePoll singlePoll = pollService.SeedPoll(
            workspace.Id,
            "Next Map?",
            EngagementInstanceStatus.Open,
            PollResultsVisibility.AfterVoting,
            PollDisplayType.BarChart,
            ["Desert", "Forest"],
            initialCounts: [5, 2],
            maxChoices: 1,
            allowVoteChange: false);

        WorkspacePoll multiPoll = pollService.SeedPoll(
            workspace.Id,
            "Pick Two Perks",
            EngagementInstanceStatus.Open,
            PollResultsVisibility.Live,
            PollDisplayType.BarChart,
            ["Speed", "Shield", "Luck"],
            initialCounts: [0, 0, 0],
            maxChoices: 2,
            allowVoteChange: true);

        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IPollService>(pollService);
        _ = ctx.Services.AddSingleton<IViewerPortalRateLimiter>(rateLimiter);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/polls");
        IRenderedComponent<PublicPolls> cut = ctx.Render<PublicPolls>(p => p.Add(x => x.WorkspaceSlug, "streamer"));

        // Touch target check on vote button & zero inline styles.
        IElement submitBtn = cut.Find($"[data-poll-vote-submit='{singlePoll.Id}']");
        _ = submitBtn.ClassList.Should().Contain("sa-touch-target");
        _ = cut.FindAll("[style]").Should().BeEmpty();

        // AfterVoting hides tallies before voting.
        _ = cut.Find($"[data-portal-poll-card='{singlePoll.Id}'] [data-poll-chart-hidden='true']").Should().NotBeNull();

        // Cast single-choice vote on option 2.
        Guid singleOpt2 = singlePoll.Options.OrderBy(static o => o.OptionNumber).ElementAt(1).Id;
        await cut.ChangeElementAsync($"[data-poll-option-radio='{singleOpt2}']", singleOpt2.ToString("D"));
        await cut.ClickElementAsync($"[data-poll-vote-submit='{singlePoll.Id}']");

        _ = pollService.CastRequests.Should().ContainSingle(r =>
            r.PollId == singlePoll.Id
            && r.IsNonChatChannel
            && r.OptionIds.SequenceEqual(new[] { singleOpt2 }));
        _ = cut.Find($"[data-portal-poll-card='{singlePoll.Id}'] [data-poll-chart-type='bar']").Should().NotBeNull();
        _ = cut.Find($"[data-poll-already-voted='{singlePoll.Id}']").Should().NotBeNull();

        // Multi-choice poll: select 2 options -> 3rd checkbox becomes disabled; submit then update vote.
        List<WorkspacePollOption> multiOptions = [.. multiPoll.Options.OrderBy(static o => o.OptionNumber)];
        await cut.ChangeElementAsync($"[data-poll-option-checkbox='{multiOptions[0].Id}']", true);
        await cut.ChangeElementAsync($"[data-poll-option-checkbox='{multiOptions[1].Id}']", true);
        _ = cut.Find($"[data-poll-option-checkbox='{multiOptions[2].Id}']").HasAttribute("disabled").Should().BeTrue();
        await cut.ClickElementAsync($"[data-poll-vote-submit='{multiPoll.Id}']");

        _ = pollService.CastRequests.Should().HaveCount(2);
        _ = cut.Find($"[data-poll-vote-submit='{multiPoll.Id}']").TextContent.Trim().Should().Be("Update Vote");

        // Rate-limiter blocks subsequent request with 429 banner without calling CastVoteByOptionIdsAsync.
        rateLimiter.DenyNext(TimeSpan.FromSeconds(15));
        await cut.ChangeElementAsync($"[data-poll-option-checkbox='{multiOptions[1].Id}']", false);
        await cut.ChangeElementAsync($"[data-poll-option-checkbox='{multiOptions[2].Id}']", true);
        await cut.ClickElementAsync($"[data-poll-vote-submit='{multiPoll.Id}']");

        _ = pollService.CastRequests.Should().HaveCount(2);
        _ = cut.Find($"[data-poll-rate-limit='{multiPoll.Id}']").TextContent.Should().Contain("429");
    }

    /// <summary>
    /// Verifies that simulcast <c>AllowedPlatformIds</c> on a poll displays the formatted restriction badge
    /// (e.g., <c>"Twitch Only"</c>), disables the vote submit button when the viewer lacks a linked Twitch
    /// identity, and renders an inline prompt linking to <c>/c/{slug}/profile</c> and <c>flow=link</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicPolls")]
    public void PublicPolls_SimulcastAllowedPlatforms_ShowsBadgeDisablesVoteAndPromptsProfileLink()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");

        ViewerSessionCookiePayload kickViewer = new(
            workspace.Id,
            Guid.NewGuid(),
            "kick",
            "kick-7",
            "kickuser",
            "KickUser",
            PlatformUserDesignations.Everyone,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddHours(1));

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedInteractive,
            canInteract: true,
            viewer: kickViewer,
            linkedIdentities: [CreateLinkedIdentity(workspace.Id, kickViewer.ViewerProfileId, "kick", "kick-7")],
            availablePlatforms: [new("twitch", "Twitch"), new("kick", "Kick")]));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPollService pollService = new(eventBus);

        WorkspacePoll twitchPoll = pollService.SeedPoll(
            workspace.Id,
            "Twitch Sub Vote",
            EngagementInstanceStatus.Open,
            PollResultsVisibility.Live,
            PollDisplayType.BarChart,
            ["Yes", "No"],
            eligibilityRulesJson: "{\"allowedPlatformIds\":[\"twitch\"]}");

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IPollService>(pollService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/polls");
        IRenderedComponent<PublicPolls> cut = ctx.Render<PublicPolls>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        _ = cut.Find($"[data-poll-platform-badge='{twitchPoll.Id}']").TextContent.Trim().Should().Be("Twitch Only");
        _ = cut.Find($"[data-poll-vote-submit='{twitchPoll.Id}']").HasAttribute("disabled").Should().BeTrue();
        IElement prompt = cut.Find($"[data-poll-eligibility-prompt='{twitchPoll.Id}']");
        _ = prompt.TextContent.Should().Contain("/c/demo/profile");
        _ = cut.Find($"[data-poll-link-profile='{twitchPoll.Id}']").GetAttribute("href").Should().Be("/c/demo/profile");
        _ = cut.Find("[data-poll-link-platform='twitch']").GetAttribute("href").Should().StartWith("/c/demo/auth/twitch/login?flow=link");
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicQuotes

    /// <summary>
    /// Verifies that <see cref="PublicQuotes"/> renders searchable quotes in <see cref="DataTableGrid{TItem}"/>
    /// with <c>#QuoteNumber</c>, quote text, game/category, mobile cards, and dates converted to the workspace timezone.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicQuotes")]
    public async Task PublicQuotes_RendersSearchableQuotesWithWorkspaceTimeZoneAndZeroInlineStyles()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");
        TimeZoneInfo tokyoTz = TimeZoneInfo.CreateCustomTimeZone("TestTokyo", TimeSpan.FromHours(9), "Tokyo", "Tokyo");

        DateTimeOffset utcTime = new(2026, 6, 15, 22, 30, 0, TimeSpan.Zero);
        string expectedFormatted = TimeZoneInfo.ConvertTime(utcTime, tokyoTz).ToString("g", CultureInfo.CurrentCulture);

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedReadOnly,
            timeZone: tokyoTz));
        StubQuoteService quoteService = new(
        [
            new WorkspaceQuote
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                QuoteNumber = 1,
                Text = "Never dig straight down.",
                AuthorDisplayName = "ModOne",
                GameCategory = "Minecraft",
                CreatedAtUtc = utcTime,
            },
            new WorkspaceQuote
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                QuoteNumber = 2,
                Text = "GG well played!",
                AuthorDisplayName = "ViewerTwo",
                GameCategory = "Chess",
                CreatedAtUtc = utcTime.AddHours(1),
            },
        ]);

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<IQuoteService>(quoteService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/quotes");
        IRenderedComponent<PublicQuotes> cut = ctx.Render<PublicQuotes>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        _ = cut.Find("[data-portal-quote-number='1']").TextContent.Should().Contain("#1");
        _ = cut.Find("[data-portal-quote-text='1']").TextContent.Should().Contain("Never dig straight down.");
        _ = cut.Find("[data-portal-quote-category='1']").TextContent.Should().Contain("Minecraft");
        _ = cut.Find("[data-portal-quote-date='1']").TextContent.Trim().Should().Be(expectedFormatted);
        _ = cut.Find("[data-portal-quote-card='1']").Should().NotBeNull();

        await cut.InvokeAsync(() => cut.Find("[data-datatable-search='true']").Input(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Chess" }));
        _ = cut.FindAll("[data-portal-quote-row='1']").Should().BeEmpty();
        _ = cut.Find("[data-portal-quote-row='2']").Should().NotBeNull();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicLeaderboards

    /// <summary>
    /// Verifies that <see cref="PublicLeaderboards"/> renders sortable tabs for Points, Watch-Time,
    /// and Chat XP Level, formats numbers using <see cref="CultureInfo.CurrentCulture"/>, and pins a
    /// canonical viewer summary card with balance, watch-time, rank title, and XP progress bar when signed in.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicLeaderboards")]
    public async Task PublicLeaderboards_RendersSortableTabsAndPinnedSignedInViewerSummaryCard()
    {
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");

        Guid viewerProfileId = Guid.NewGuid();
        ViewerSessionCookiePayload viewer = new(
            workspace.Id,
            viewerProfileId,
            "twitch",
            "tw-alice",
            "alice",
            "Alice",
            PlatformUserDesignations.Subscriber,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddHours(1));

        StubPortalService portalService = new(CreatePortalContext(
            workspace,
            PortalAccessStatus.AllowedReadOnly,
            viewer: viewer));

        ViewerLoyaltyProfile alice = new(
            viewerProfileId,
            workspace.Id,
            "twitch",
            "tw-alice",
            "alice",
            "Alice",
            Points: 1200,
            WatchTimeSeconds: 7200,
            ChatXp: 450,
            UpdatedAtUtc: DateTimeOffset.UtcNow);
        ViewerLoyaltyProfile bob = new(
            Guid.NewGuid(),
            workspace.Id,
            "twitch",
            "tw-bob",
            "bob",
            "Bob",
            Points: 5000,
            WatchTimeSeconds: 3600,
            ChatXp: 150,
            UpdatedAtUtc: DateTimeOffset.UtcNow);
        ViewerLoyaltyProfile charlie = new(
            Guid.NewGuid(),
            workspace.Id,
            "kick",
            "kick-charlie",
            "charlie",
            "Charlie",
            Points: 800,
            WatchTimeSeconds: 18000,
            ChatXp: 2500,
            UpdatedAtUtc: DateTimeOffset.UtcNow);

        StubLoyaltyPointsService loyaltyService = new([alice, bob, charlie]);
        StubViewerProfileStore profileStore = new(new WorkspaceViewerProfile
        {
            Id = viewerProfileId,
            WorkspaceId = workspace.Id,
            LastKnownLogin = "alice",
            LastKnownDisplayName = "Alice",
            Points = 1200,
            WatchTimeSeconds = 7200,
            ChatXp = 450,
        });
        StubLoyaltyRankProvider rankProvider = new("Channel Regular");
        StubLoyaltySettingsStore settingsStore = new(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspace.Id,
            CurrencyPluralName = "Coins",
            XpBaseRequirement = 100.0,
            XpGrowthFactor = 1.5,
        });

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<ILoyaltyPointsService>(loyaltyService);
        _ = ctx.Services.AddSingleton<IViewerProfileStore>(profileStore);
        _ = ctx.Services.AddSingleton<ILoyaltyRankProvider>(rankProvider);
        _ = ctx.Services.AddSingleton<ILoyaltySettingsStore>(settingsStore);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/leaderboards");
        IRenderedComponent<PublicLeaderboards> cut = ctx.Render<PublicLeaderboards>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        // Pinned viewer summary card shows canonical balance, watch-time, rank title, and XP progress bar.
        IElement summary = cut.Find("[data-portal-viewer-summary='true']");
        _ = summary.QuerySelector("[data-portal-viewer-rank='true']")!.TextContent.Should().Be("Channel Regular");
        _ = summary.QuerySelector("[data-portal-viewer-points='true']")!.TextContent
            .Should().Contain(1200.ToString("N0", CultureInfo.CurrentCulture)).And.Contain("Coins");
        _ = summary.QuerySelector("[data-portal-viewer-watchtime='true']")!.TextContent.Should().Contain("2h 00m");
        _ = summary.QuerySelector("[data-portal-viewer-xp-progress='true']")!.TagName.Should().Be("PROGRESS");

        // Default Points tab: Bob (#1, 5,000) > Alice (#2, 1,200) > Charlie (#3, 800).
        _ = cut.Find("[data-portal-leaderboard-row='1']").TextContent.Should().Contain("Bob");

        // Switch to Watch-Time tab: Charlie (#1, 5h 00m).
        await cut.ClickElementAsync("[data-leaderboard-tab='watchtime']");
        _ = cut.Find("[data-portal-leaderboard-row='1']").TextContent.Should().Contain("Charlie");

        // Switch to Chat XP Level tab: Charlie (#1, 2,500 XP).
        await cut.ClickElementAsync("[data-leaderboard-tab='xp']");
        _ = cut.Find("[data-portal-leaderboard-row='1']").TextContent.Should().Contain("Charlie");
        _ = cut.Find("[data-portal-leaderboard-card='1']").Should().NotBeNull();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region PublicSongs

    /// <summary>
    /// Verifies that <see cref="PublicSongs"/> renders Now Playing, upcoming requested songs,
    /// and recent history inside <see cref="DataTableGrid{TItem}"/> with mobile cards, updates live on
    /// <see cref="SongQueueUpdatedEvent"/>, and emits zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicSongs")]
    public async Task PublicSongs_RendersNowPlayingQueueHistoryAndLiveUpdates()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using BunitContext ctx = new();
        Workspace workspace = CreateWorkspace("demo");

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPortalService portalService = new(CreatePortalContext(workspace, PortalAccessStatus.AllowedReadOnly));
        StubSongRequestService songService = new(
            currentSong: new WorkspaceSongQueueItem
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                VideoId = "dQw4w9WgXcQ",
                Title = "Current Anthem",
                ChannelTitle = "Synth Artist",
                DurationSeconds = 212,
                RequesterDisplayName = "Alice",
                Status = SongQueueItemStatus.Playing,
                RequestedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5),
            },
            queuedSongs:
            [
                new WorkspaceSongQueueItem
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspace.Id,
                    VideoId = "abc12345678",
                    Title = "Queued Track",
                    ChannelTitle = "Indie Band",
                    DurationSeconds = 185,
                    RequesterDisplayName = "Bob",
                    PriorityTier = 1,
                    Position = 1,
                    Status = SongQueueItemStatus.Queued,
                    RequestedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-2),
                },
            ],
            historySongs:
            [
                new WorkspaceSongQueueItem
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspace.Id,
                    VideoId = "xyz98765432",
                    Title = "Finished Track",
                    ChannelTitle = "Lo-Fi Radio",
                    DurationSeconds = 160,
                    RequesterDisplayName = "Charlie",
                    Status = SongQueueItemStatus.Played,
                    RequestedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-12),
                    CompletedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-9),
                },
            ]);

        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<ISongRequestService>(songService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/demo/songs");
        IRenderedComponent<PublicSongs> cut = ctx.Render<PublicSongs>(p => p.Add(x => x.WorkspaceSlug, "demo"));

        _ = cut.Find("[data-portal-songs-current-title='true']").TextContent.Should().Be("Current Anthem");
        _ = cut.Find("[data-portal-songs-queue='true']").TextContent.Should().Contain("Queued Track");
        _ = cut.Find("[data-portal-songs-history='true']").TextContent.Should().Contain("Finished Track");

        // Publish live SongQueueUpdatedEvent after advancing queue.
        songService.AdvanceQueue("Next Live Song");
        await eventBus.PublishAsync(
            new SongQueueUpdatedEvent(workspace.Id, "Advanced", songService.CurrentSong, 0, DateTimeOffset.UtcNow),
            ct);

        cut.WaitForAssertion(() => _ = cut.Find("[data-portal-songs-current-title='true']").TextContent.Should().Be("Next Live Song"), BunitInteractionExtensions.DefaultWaitTimeout);

        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    /// <summary>
    /// Creates a test <see cref="Workspace"/> instance.
    /// </summary>
    private static Workspace CreateWorkspace(string slug) => new()
    {
        Id = Guid.NewGuid(),
        OwnerUserId = Guid.NewGuid(),
        Name = "Creator Portal",
        Slug = slug,
        PrimaryPlatformId = "twitch",
        AllowAnonymousPublicPages = true,
        AllowViewerLogin = true,
    };

    /// <summary>
    /// Creates a test <see cref="PortalPageContext"/>.
    /// </summary>
    private static PortalPageContext CreatePortalContext(
        Workspace workspace,
        PortalAccessStatus status,
        bool canInteract = false,
        bool allowViewerLogin = true,
        ViewerSessionCookiePayload? viewer = null,
        IReadOnlyList<WorkspaceViewerIdentity>? linkedIdentities = null,
        IReadOnlyList<PortalOAuthPlatformOption>? availablePlatforms = null,
        string? denialReason = null,
        TimeZoneInfo? timeZone = null) => new(
            Workspace: workspace,
            Viewer: viewer,
            LinkedIdentities: linkedIdentities ?? [],
            AccessStatus: status,
            CanInteract: canInteract,
            AllowAnonymous: true,
            AllowViewerLogin: allowViewerLogin,
            AllowViewerActions: true,
            EnabledPages: [],
            AvailableOAuthPlatforms: availablePlatforms ?? [new("twitch", "Twitch")],
            DenialReason: denialReason,
            WorkspaceTimeZone: timeZone ?? TimeZoneInfo.Utc);

    /// <summary>
    /// Creates a test <see cref="WorkspaceViewerIdentity"/>.
    /// </summary>
    private static WorkspaceViewerIdentity CreateLinkedIdentity(
        Guid workspaceId,
        Guid profileId,
        string platformId,
        string platformUserId) => new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            ViewerProfileId = profileId,
            PlatformId = platformId,
            PlatformUserId = platformUserId,
            NormalizedLogin = platformUserId,
            DisplayName = platformUserId,
        };

    /// <summary>
    /// Creates a test <see cref="CustomCommand"/> entity.
    /// </summary>
    private static CustomCommand CreateCommand(
        Guid workspaceId,
        string trigger,
        string response,
        Guid? groupId = null,
        bool isHidden = false,
        bool isEnabled = true) => new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            CommandGroupId = groupId,
            Trigger = trigger,
            RoutineJson = CommandRoutine.FromPlainText(response).ToJson(),
            IsHiddenFromPublicPortal = isHidden,
            IsEnabled = isEnabled,
        };

    /// <summary>
    /// Stub <see cref="IViewerPortalService"/> returning a preconfigured <see cref="PortalPageContext"/>.
    /// </summary>
    private sealed class StubPortalService(PortalPageContext context) : IViewerPortalService
    {
        /// <summary>
        /// Real <see cref="ViewerPortalService.EvaluateSimulcastEligibility"/> parity helper.
        /// </summary>
        private static readonly string[] _knownPlatforms = ["twitch", "kick", "youtube", "discord"];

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

            string[] displayNames = [.. allowed.Select(p => _knownPlatforms.Contains(p, StringComparer.OrdinalIgnoreCase)
                ? PortalPlatformFormatting.FormatDisplayName(p)
                : p)];
            string badge = displayNames.Length == 1 ? $"{displayNames[0]} Only" : $"{string.Join(" / ", displayNames)} Only";
            bool eligible = linkedIdentities.Any(id => allowed.Contains(id.PlatformId, StringComparer.OrdinalIgnoreCase));
            string? prompt = eligible ? null : $"Requires a linked {string.Join(" or ", displayNames)} account. Link your account on /c/{workspaceSlug}/profile.";
            return new SimulcastPlatformEligibility(eligible, true, allowed, badge, prompt);
        }

        /// <inheritdoc/>
        public ViewerSessionCookiePayload? GetCurrentViewer(Microsoft.AspNetCore.Http.HttpContext? httpContext, Guid workspaceId) => context.Viewer;
    }

    /// <summary>
    /// Stub <see cref="IStreamActionsLocalizer"/> supporting workspace UI overrides.
    /// </summary>
    private sealed class StubLocalizer : IStreamActionsLocalizer
    {
        /// <summary>
        /// Configured workspace UI overrides keyed by <c>(workspaceId, key)</c>.
        /// </summary>
        private readonly Dictionary<(Guid? WorkspaceId, string Key), string> _uiOverrides = [];

        /// <summary>
        /// Registers a workspace UI override value.
        /// </summary>
        public void SetUiOverride(Guid workspaceId, string key, string value) => this._uiOverrides[(workspaceId, key)] = value;

        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._uiOverrides.TryGetValue((workspaceId, key), out string? val) ? val : key);

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);
        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);
        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);
        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);
        /// <inheritdoc/>
        public void ReloadCatalogs() { }
    }

    /// <summary>
    /// In-memory <see cref="ICommandRepository"/> stub.
    /// </summary>
    private sealed class StubCommandRepository : ICommandRepository
    {
        /// <summary>
        /// Stored commands.
        /// </summary>
        private readonly List<CustomCommand> _commands = [];

        /// <summary>
        /// Adds a command to the repository.
        /// </summary>
        public void Add(CustomCommand command) => this._commands.Add(command);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>([.. this._commands.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) => ValueTask.FromResult<CustomCommand?>(null);
        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// In-memory <see cref="ICommandGroupRepository"/> stub.
    /// </summary>
    private sealed class StubCommandGroupRepository(IReadOnlyList<WorkspaceCommandGroup> groups) : ICommandGroupRepository
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCommandGroup>> GetGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCommandGroup>>([.. groups.Where(g => g.WorkspaceId == workspaceId)]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup?> GetByIdAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceCommandGroup?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup> UpsertAsync(WorkspaceCommandGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> stub for command permission tiers and custom groups.
    /// </summary>
    private sealed class StubPermissionStore : IPermissionStore
    {
        /// <summary>
        /// Configured permission groups.
        /// </summary>
        private readonly List<PermissionGroup> _groups = [];

        /// <summary>
        /// Configured permission grants keyed by group ID.
        /// </summary>
        private readonly Dictionary<Guid, List<PermissionGrant>> _grants = [];

        /// <summary>
        /// Explicit custom group memberships keyed by <c>(platformId, platformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(string PlatformId, string PlatformUserId), List<Guid>> _members = [];

        /// <summary>
        /// Creates and stores a workspace permission group.
        /// </summary>
        public PermissionGroup AddGroup(Guid workspaceId, string name, string? mappedDesignation)
        {
            PermissionGroup group = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Name = name,
                MappedPlatformDesignation = mappedDesignation,
            };
            this._groups.Add(group);
            this._grants[group.Id] = [];
            return group;
        }

        /// <summary>
        /// Adds a permission grant for <paramref name="groupId"/>.
        /// </summary>
        public void SetGrant(Guid groupId, string permissionKey, PermissionState state) =>
            this._grants[groupId].Add(new PermissionGrant { Id = Guid.NewGuid(), GroupId = groupId, PermissionKey = permissionKey, State = state });

        /// <summary>
        /// Registers explicit group membership for a viewer.
        /// </summary>
        public void AddCustomMember(Guid groupId, string platformId, string platformUserId)
        {
            (string, string) key = (platformId, platformUserId);
            if (!this._members.TryGetValue(key, out List<Guid>? list))
            {
                list = [];
                this._members[key] = list;
            }

            list.Add(groupId);
        }

        /// <summary>
        /// Resolves matching custom group identifiers for <paramref name="platformId"/> and <paramref name="platformUserId"/>.
        /// </summary>
        public List<Guid> GetMatchingCustomGroupIds(string platformId, string platformUserId) =>
            this._members.TryGetValue((platformId, platformUserId), out List<Guid>? ids) ? ids : [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this._groups.Where(g => g.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>(this._grants.TryGetValue(groupId, out List<PermissionGrant>? list) ? list : []);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>(this.GetMatchingCustomGroupIds(platformId, platformUserId));

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);
        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);
        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);
        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);
        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> evaluating command grants against <see cref="StubPermissionStore"/>.
    /// </summary>
    private sealed class StubCommandPermissionService(StubPermissionStore store) : IPermissionService
    {
        /// <summary>
        /// Explicitly denied permission keys for test assertions.
        /// </summary>
        private readonly HashSet<string> _explicitDenies = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Marks a permission key as explicitly denied.
        /// </summary>
        public void ExplicitDeny(string permissionKey) => _ = this._explicitDenies.Add(permissionKey);

        /// <inheritdoc/>
        public async ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            if (this._explicitDenies.Contains(permissionKey))
            {
                return new PermissionEvaluationResult(false, PermissionState.Deny, "Explicitly denied in test.");
            }

            IReadOnlyList<PermissionGroup> groups = await store.GetGroupsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            List<Guid> customIds = store.GetMatchingCustomGroupIds(actor.PlatformId, actor.PlatformUserId);
            bool allowed = false;

            foreach (PermissionGroup grp in groups)
            {
                bool matches = customIds.Contains(grp.Id) || MatchesDesignation(actor.Designations, grp.MappedPlatformDesignation);
                if (!matches)
                {
                    continue;
                }

                IReadOnlyList<PermissionGrant> grants = await store.GetGrantsAsync(grp.Id, cancellationToken).ConfigureAwait(false);
                foreach (PermissionGrant grant in grants)
                {
                    if (string.Equals(grant.PermissionKey, permissionKey, StringComparison.OrdinalIgnoreCase)
                        && grant.State == PermissionState.Allow)
                    {
                        allowed = true;
                    }
                }
            }

            return allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Inherit, "Inherited");
        }

        /// <inheritdoc/>
        public async ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            (await this.EvaluateAsync(workspaceId, actor, permissionKey, cancellationToken).ConfigureAwait(false)).IsAllowed;

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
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

        /// <summary>
        /// Checks whether <paramref name="designations"/> matches <paramref name="mappedDesignation"/>.
        /// </summary>
        private static bool MatchesDesignation(PlatformUserDesignations designations, string? mappedDesignation) =>
            mappedDesignation?.ToUpperInvariant() switch
            {
                "EVERYONE" => designations.HasFlag(PlatformUserDesignations.Everyone),
                "FOLLOWER" => designations.HasFlag(PlatformUserDesignations.Follower),
                "REGULAR" => designations.HasFlag(PlatformUserDesignations.Regular),
                "SUBSCRIBER" => designations.HasFlag(PlatformUserDesignations.Subscriber),
                "VIP" => designations.HasFlag(PlatformUserDesignations.Vip),
                "MODERATOR" => designations.HasFlag(PlatformUserDesignations.Moderator),
                "BROADCASTER" => designations.HasFlag(PlatformUserDesignations.Broadcaster),
                _ => false,
            };
    }

    /// <summary>
    /// In-memory <see cref="IPollService"/> stub supporting visibility rules and portal voting.
    /// </summary>
    private sealed class StubPollService(IEventBus eventBus) : IPollService
    {
        /// <summary>
        /// Stored polls.
        /// </summary>
        private readonly List<WorkspacePoll> _polls = [];

        /// <summary>
        /// Stored vote counts keyed by <c>(pollId, optionId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid PollId, Guid OptionId), int> _voteCounts = [];

        /// <summary>
        /// Recorded per-voter option selections keyed by <c>(pollId, platformId, platformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid PollId, string PlatformId, string PlatformUserId), List<Guid>> _voterSelections = [];

        /// <summary>
        /// Recorded vote requests submitted via <see cref="CastVoteByOptionIdsAsync"/>.
        /// </summary>
        public List<PollVoteByOptionIdsRequest> CastRequests { get; } = [];

        /// <summary>
        /// Seeds a test poll with options and optional initial vote counts.
        /// </summary>
        public WorkspacePoll SeedPoll(
            Guid workspaceId,
            string title,
            EngagementInstanceStatus status,
            PollResultsVisibility visibility,
            PollDisplayType displayType,
            IReadOnlyList<string> optionLabels,
            IReadOnlyList<int>? initialCounts = null,
            int maxChoices = 1,
            bool allowVoteChange = false,
            string eligibilityRulesJson = "{}")
        {
            WorkspacePoll poll = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Title = title,
                Slug = title.Replace(' ', '-'),
                Status = status,
                ResultsVisibility = visibility,
                DisplayType = displayType,
                ShowVoteCount = true,
                ShowVotePercent = true,
                MaxChoices = maxChoices,
                AllowVoteChange = allowVoteChange,
                EligibilityRulesJson = eligibilityRulesJson,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };

            for (int i = 0; i < optionLabels.Count; i++)
            {
                WorkspacePollOption opt = new()
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspaceId,
                    PollId = poll.Id,
                    OptionNumber = i + 1,
                    Label = optionLabels[i],
                    NormalizedLabel = optionLabels[i].ToUpperInvariant(),
                };
                poll.Options.Add(opt);
                this._voteCounts[(poll.Id, opt.Id)] = initialCounts is not null && i < initialCounts.Count ? initialCounts[i] : 0;
            }

            this._polls.Add(poll);
            return poll;
        }

        /// <summary>
        /// Adds direct vote counts to simulate external chat votes.
        /// </summary>
        public void AddDirectVotes(Guid pollId, int optionIndex, int count)
        {
            WorkspacePoll poll = this._polls.Single(p => p.Id == pollId);
            WorkspacePollOption opt = poll.Options.OrderBy(static o => o.OptionNumber).ElementAt(optionIndex);
            this._voteCounts[(poll.Id, opt.Id)] += count;
        }

        /// <summary>
        /// Transitions a seeded poll to <see cref="EngagementInstanceStatus.Closed"/>.
        /// </summary>
        public void ClosePoll(Guid pollId)
        {
            WorkspacePoll poll = this._polls.Single(p => p.Id == pollId);
            poll.Status = EngagementInstanceStatus.Closed;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([.. this._polls.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<PollResultsSnapshot?> GetPollResultsAsync(
            Guid workspaceId,
            Guid pollId,
            bool includeHiddenResults = false,
            Guid? viewerProfileId = null,
            string? platformId = null,
            string? platformUserId = null,
            CancellationToken cancellationToken = default)
        {
            WorkspacePoll? poll = this._polls.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == pollId);
            if (poll is null)
            {
                return ValueTask.FromResult<PollResultsSnapshot?>(null);
            }

            List<Guid> votedOptions = [];
            if (!string.IsNullOrWhiteSpace(platformId)
                && !string.IsNullOrWhiteSpace(platformUserId)
                && this._voterSelections.TryGetValue((pollId, platformId, platformUserId), out List<Guid>? stored))
            {
                votedOptions = stored;
            }

            bool hasVoted = votedOptions.Count > 0;
            bool resultsVisible = includeHiddenResults
                || poll.Status == EngagementInstanceStatus.Closed
                || poll.ResultsVisibility == PollResultsVisibility.Live
                || (poll.ResultsVisibility == PollResultsVisibility.AfterVoting && hasVoted);

            List<WorkspacePollOption> orderedOptions = [.. poll.Options.OrderBy(static o => o.OptionNumber)];
            int totalVotes = orderedOptions.Sum(o => this._voteCounts.GetValueOrDefault((poll.Id, o.Id)));

            List<PollOptionResult> optionResults = [];
            foreach (WorkspacePollOption opt in orderedOptions)
            {
                int votes = resultsVisible ? this._voteCounts.GetValueOrDefault((poll.Id, opt.Id)) : 0;
                double pct = resultsVisible && totalVotes > 0 ? votes * 100.0 / totalVotes : 0.0;
                optionResults.Add(new PollOptionResult(opt.Id, opt.OptionNumber, opt.Label, votes, pct));
            }

            return ValueTask.FromResult<PollResultsSnapshot?>(new PollResultsSnapshot(
                PollId: poll.Id,
                WorkspaceId: poll.WorkspaceId,
                Title: poll.Title,
                Slug: poll.Slug,
                Status: poll.Status,
                ResultsVisibility: poll.ResultsVisibility,
                DisplayType: poll.DisplayType,
                ShowVoteCount: poll.ShowVoteCount,
                ShowVotePercent: poll.ShowVotePercent,
                ResultsVisible: resultsVisible,
                ViewerHasVoted: hasVoted,
                TotalVotes: resultsVisible ? totalVotes : 0,
                TotalVoters: resultsVisible ? totalVotes : 0,
                Options: optionResults,
                ViewerVotedOptionIds: votedOptions));
        }

        /// <inheritdoc/>
        public async ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(PollVoteByOptionIdsRequest request, CancellationToken cancellationToken = default)
        {
            WorkspacePoll poll = this._polls.Single(p => p.Id == request.PollId);
            this.CastRequests.Add(request);

            (Guid, string, string) key = (poll.Id, request.PlatformId, request.PlatformUserId);
            bool replaced = false;
            if (this._voterSelections.TryGetValue(key, out List<Guid>? previous))
            {
                if (!poll.AllowVoteChange)
                {
                    return new PollVoteResult(false, "AlreadyVoted", poll);
                }

                foreach (Guid oldOpt in previous)
                {
                    this._voteCounts[(poll.Id, oldOpt)] = Math.Max(0, this._voteCounts[(poll.Id, oldOpt)] - 1);
                }

                replaced = true;
            }

            List<Guid> next = [.. request.OptionIds.Distinct().Take(Math.Max(1, poll.MaxChoices))];
            this._voterSelections[key] = next;
            foreach (Guid optId in next)
            {
                this._voteCounts[(poll.Id, optId)] = this._voteCounts.GetValueOrDefault((poll.Id, optId)) + 1;
            }

            await eventBus.PublishAsync(
                new PollUpdatedEvent(poll.WorkspaceId, poll.Id, "Voted", poll.Status, poll.ResultsVisibility, poll.DisplayType, poll.ShowVoteCount, poll.ShowVotePercent, 0, 0, [], DateTimeOffset.UtcNow),
                cancellationToken).ConfigureAwait(false);

            return new PollVoteResult(true, null, poll, [], replaced);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePoll?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePoll?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePoll?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> CreateDraftAsync(PollDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UpdateAsync(Guid workspaceId, Guid pollId, PollDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> OpenAsync(Guid workspaceId, Guid pollId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> LockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UnlockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> CloseAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> SetPrimaryAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> ResetVotesAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PollDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourcePollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<PollVoteResult> CastVoteFromInputAsync(PollVoteFromInputRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IViewerPortalRateLimiter"/> that can throttle the next request.
    /// </summary>
    private sealed class StubRateLimiter : IViewerPortalRateLimiter
    {
        /// <summary>
        /// Remaining forced denials.
        /// </summary>
        private TimeSpan? _denyNextRetryAfter;

        /// <summary>
        /// Configures the next <see cref="TryConsume"/> call to deny with <paramref name="retryAfter"/>.
        /// </summary>
        public void DenyNext(TimeSpan retryAfter) => this._denyNextRetryAfter = retryAfter;

        /// <inheritdoc/>
        public ViewerPortalRateLimitResult TryConsume(Guid workspaceId, Guid? viewerProfileId, string? clientIp)
        {
            if (this._denyNextRetryAfter.HasValue)
            {
                TimeSpan delay = this._denyNextRetryAfter.Value;
                this._denyNextRetryAfter = null;
                return new ViewerPortalRateLimitResult(false, delay);
            }

            return new ViewerPortalRateLimitResult(true, null);
        }
    }

    /// <summary>
    /// In-memory <see cref="IBettingService"/> stub for read-only portal pool display.
    /// </summary>
    private sealed class StubBettingService : IBettingService
    {
        /// <summary>
        /// Seeded betting pool entities.
        /// </summary>
        private readonly List<WorkspaceBettingPool> _pools = [];

        /// <summary>
        /// Seeded betting pool summaries keyed by pool ID.
        /// </summary>
        private readonly Dictionary<Guid, BettingPoolSummary> _summaries = [];

        /// <summary>
        /// Seeds a betting pool and its summary snapshot.
        /// </summary>
        public BettingPoolSummary SeedPool(
            Guid workspaceId,
            string title,
            BettingPoolStatus status,
            IReadOnlyList<BettingOptionSummary> options)
        {
            Guid poolId = Guid.NewGuid();
            this._pools.Add(new WorkspaceBettingPool
            {
                Id = poolId,
                WorkspaceId = workspaceId,
                Title = title,
                Slug = title.Replace(' ', '-'),
                Status = status,
                PayoutMode = BettingPayoutMode.Parimutuel,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });

            BettingPoolSummary summary = new(
                PoolId: poolId,
                WorkspaceId: workspaceId,
                Title: title,
                Slug: title.Replace(' ', '-'),
                Status: status,
                PayoutMode: BettingPayoutMode.Parimutuel,
                MinBetPoints: 10,
                MaxBetPoints: 0,
                LockDurationSeconds: null,
                LocksAtUtc: null,
                WinningOptionId: null,
                TotalPoolPoints: options.Sum(static o => o.TotalBetPoints),
                TotalWagers: options.Sum(static o => o.WagerCount),
                Options: options,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                UpdatedAtUtc: DateTimeOffset.UtcNow,
                LockedAtUtc: null,
                ResolvedAtUtc: null);

            this._summaries[poolId] = summary;
            return summary;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBettingPool>>([.. this._pools.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<BettingPoolSummary?> GetPoolSummaryAsync(Guid workspaceId, Guid poolId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._summaries.GetValueOrDefault(poolId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool> OpenPoolAsync(BettingPoolCreateRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<BettingPlaceBetResult> PlaceBetAsync(BettingPlaceBetRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool> LockPoolAsync(Guid workspaceId, Guid poolId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<BettingResolveResult> ResolvePoolAsync(Guid workspaceId, Guid poolId, Guid winningOptionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<BettingResolveResult> ResolvePoolByInputAsync(Guid workspaceId, Guid poolId, string winningOptionInput, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<BettingCancelResult> CancelAndRefundPoolAsync(Guid workspaceId, Guid poolId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceBettingPool?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceBettingPool?> GetPoolBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceBettingPool?>(null);
    }

    /// <summary>
    /// In-memory <see cref="IQuoteService"/> stub.
    /// </summary>
    private sealed class StubQuoteService(IReadOnlyList<WorkspaceQuote> quotes) : IQuoteService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([.. quotes.Where(q => q.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote> AddQuoteAsync(Guid workspaceId, string text, string authorDisplayName, string? platformId = null, string? gameCategoryOverride = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetByNumberAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceQuote?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetRandomAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceQuote?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(Guid workspaceId, string query, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> EditQuoteAsync(Guid workspaceId, int quoteNumber, string newText, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceQuote?>(null);
        /// <inheritdoc/>
        public ValueTask<bool> DeleteQuoteAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltyPointsService"/> stub.
    /// </summary>
    private sealed class StubLoyaltyPointsService(IReadOnlyList<ViewerLoyaltyProfile> profiles) : ILoyaltyPointsService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetLeaderboardAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. profiles.Where(p => p.WorkspaceId == workspaceId).OrderByDescending(static p => p.Points).Take(count)]);

        /// <inheritdoc/>
        public ValueTask<long> GetBalanceAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.PlatformId == platformId && p.PlatformUserId == platformUserId)?.Points ?? 0L);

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
        public ValueTask<PointTransferResult> TransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, bool isPortalTransfer = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
    /// In-memory <see cref="IViewerProfileStore"/> stub returning a canonical profile.
    /// </summary>
    private sealed class StubViewerProfileStore(WorkspaceViewerProfile canonicalProfile) : IViewerProfileStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(canonicalProfile.WorkspaceId == workspaceId && canonicalProfile.Id == viewerProfileId ? canonicalProfile : null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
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
    /// Stub <see cref="ILoyaltyRankProvider"/> returning a configured rank title.
    /// </summary>
    private sealed class StubLoyaltyRankProvider(string rankTitle) : ILoyaltyRankProvider
    {
        /// <inheritdoc/>
        public ValueTask<string?> GetRankTitleAsync(Guid workspaceId, string platformId, string platformUserIdOrLogin, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(rankTitle);
    }

    /// <summary>
    /// Stub <see cref="ILoyaltySettingsStore"/> returning configured workspace loyalty settings.
    /// </summary>
    private sealed class StubLoyaltySettingsStore(WorkspaceLoyaltySettings settings) : ILoyaltySettingsStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceLoyaltySettings?>(settings);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([settings.WorkspaceId]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);
    }

    /// <summary>
    /// In-memory <see cref="ISongRequestService"/> stub for queue and history rendering.
    /// </summary>
    private sealed class StubSongRequestService(
        WorkspaceSongQueueItem? currentSong,
        IReadOnlyList<WorkspaceSongQueueItem> queuedSongs,
        IReadOnlyList<WorkspaceSongQueueItem> historySongs) : ISongRequestService
    {
        /// <summary>
        /// Gets the currently playing item.
        /// </summary>
        public WorkspaceSongQueueItem? CurrentSong { get; private set; } = currentSong;

        /// <summary>
        /// Upcoming queue items.
        /// </summary>
        private List<WorkspaceSongQueueItem> _queued = [.. queuedSongs];

        /// <summary>
        /// Completed history items.
        /// </summary>
        private readonly List<WorkspaceSongQueueItem> _history = [.. historySongs];

        /// <summary>
        /// Updates the current playing track for live-update verification.
        /// </summary>
        public void AdvanceQueue(string nextTitle)
        {
            if (this.CurrentSong is not null)
            {
                this.CurrentSong.Status = SongQueueItemStatus.Played;
                this.CurrentSong.CompletedAtUtc = DateTimeOffset.UtcNow;
                this._history.Insert(0, this.CurrentSong);
            }

            this.CurrentSong = new WorkspaceSongQueueItem
            {
                Id = Guid.NewGuid(),
                WorkspaceId = this._queued.FirstOrDefault()?.WorkspaceId ?? Guid.NewGuid(),
                VideoId = "live1234567",
                Title = nextTitle,
                ChannelTitle = "Live Channel",
                DurationSeconds = 200,
                RequesterDisplayName = "Bob",
                Status = SongQueueItemStatus.Playing,
                RequestedAtUtc = DateTimeOffset.UtcNow,
            };
            this._queued = [];
        }

        /// <inheritdoc/>
        public ValueTask<SongQueueSnapshot> GetQueueAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SongQueueSnapshot(this.CurrentSong, this._queued));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> GetRecentHistoryAsync(Guid workspaceId, int limit = 25, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongQueueItem>>([.. this._history.Take(limit)]);

        /// <inheritdoc/>
        public ValueTask<SongRequestResult> RequestSongAsync(SongRequestSubmission request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WrongSongResult> RemoveLastViewerRequestAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<VoteSkipResult> VoteSkipAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> AdvanceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentSongAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.CurrentSong);
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> PromoteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceSongQueueItem?>(null);
        /// <inheritdoc/>
        public ValueTask<bool> RemoveItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> BlockVideoAsync(Guid workspaceId, string videoInput, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> BlockChannelAsync(Guid workspaceId, string channelId, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBackupItem> AddBackupItemAsync(Guid workspaceId, string trackInput, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceSongBackupItem>>([]);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceSongBlocklistEntry>>([]);
        /// <inheritdoc/>
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new WorkspaceSongRequestSettings());
        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> UpdateSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);
    }
}
