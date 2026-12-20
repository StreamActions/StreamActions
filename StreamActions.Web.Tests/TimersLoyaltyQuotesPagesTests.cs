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
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Quotes;
using StreamActions.Core.Templates;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Components.Pages.Portal;
using StreamActions.Web.Portal;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="Timers"/>, <see cref="CountdownTimers"/>, <see cref="Loyalty"/>, and <see cref="Quotes"/>.
/// </summary>
public sealed class TimersLoyaltyQuotesPagesTests
{
    #region Timers

    /// <summary>
    /// Verifies that <see cref="Timers"/> enforces <c>ui.timers.view</c> and <c>ui.timers.manage</c> permissions.
    /// </summary>
    [Fact]
    [Trait("Member", "Timers")]
    public async Task Timers_PermissionGating_EnforcesViewAndManagePermissions()
    {
        using TestManagementHarness deniedHarness = new([BuiltInPermissionKeys.UiTimersView, BuiltInPermissionKeys.UiTimersManage], []);
        IRenderedComponent<Timers> denied = deniedHarness.Context.Render<Timers>();
        _ = denied.Find("[data-timers-unauthorized='true']").Should().NotBeNull();
        _ = denied.FindAll("[data-timers-list-section='true']").Should().BeEmpty();
        _ = denied.Markup.Should().NotContain("style=");

        using TestManagementHarness viewHarness = new([BuiltInPermissionKeys.UiTimersView, BuiltInPermissionKeys.UiTimersManage], [BuiltInPermissionKeys.UiTimersView]);
        _ = await viewHarness.TimerRepository.UpsertAsync(new WorkspaceTimer
        {
            Id = Guid.NewGuid(),
            WorkspaceId = viewHarness.WorkspaceId,
            PoolName = "social-links",
            SelectionMode = TimerSelectionMode.Sequential,
            IntervalSeconds = 300,
            MinChatLinesThreshold = 5,
            StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
            GameRestriction = "Just Chatting",
            RoutineJson = CommandRoutine.FromPlainText("Follow us on socials!").ToJson(),
            IsEnabled = true,
        }, XunitTestContext.Current.CancellationToken);

        IRenderedComponent<Timers> viewOnly = viewHarness.Context.Render<Timers>();
        _ = viewOnly.Find("[data-timers-list-section='true']").TextContent.Should().Contain("social-links");
        _ = viewOnly.FindAll("[data-create-timer='true']").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-timers-evaluate-now='true']").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-edit-timer]").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-delete-timer]").Should().BeEmpty();
        _ = viewOnly.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies <see cref="Timers"/> CRUD lifecycle, <see cref="DataTableGrid{TItem}.MobileCardTemplate"/>,
    /// live <c>{tag}</c> AST validation diagnostics, toggle, delete confirmation, and Evaluate Now.
    /// </summary>
    [Fact]
    [Trait("Member", "Timers")]
    public async Task Timers_CrudAstDiagnosticsToggleDeleteAndEvaluateNow_WorkEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestManagementHarness harness = new(
            [BuiltInPermissionKeys.UiTimersView, BuiltInPermissionKeys.UiTimersManage],
            [BuiltInPermissionKeys.UiTimersView, BuiltInPermissionKeys.UiTimersManage]);

        IRenderedComponent<Timers> component = harness.Context.Render<Timers>();
        _ = component.Markup.Should().NotContain("style=");

        // Open create editor and trigger AST validation error on unclosed brace.
        await component.ClickElementAsync("[data-create-timer='true']");
        await component.ChangeElementAsync("[data-timer-pool-name='true']", "discord-pool");
        await component.ChangeElementAsync("[data-timer-selection-mode='true']", nameof(TimerSelectionMode.RandomShuffle));
        await component.ChangeElementAsync("[data-timer-interval-seconds='true']", "600");
        await component.ChangeElementAsync("[data-timer-min-chat-lines='true']", "12");
        await component.ChangeElementAsync("[data-timer-stream-status='true']", nameof(StreamStatusRequirement.OnlineOnly));
        await component.ChangeElementAsync("[data-timer-game-restriction='true']", "Minecraft");

        await InputElementAsync(component, "[data-timer-routine-message='true']", "Join {discord");
        _ = component.Find("[data-timer-template-diagnostics='true']").TextContent.Should().Contain(nameof(TemplateDiagnosticCode.UnclosedBrace));

        // Attempt save while syntax error exists -> stays open with error.
        await component.ClickElementAsync("[data-timer-save='true']");
        _ = component.Find("[data-timer-editor-error='true']").Should().NotBeNull();

        // Fix template syntax and save.
        await InputElementAsync(component, "[data-timer-routine-message='true']", "Join our community Discord!");
        _ = component.FindAll("[data-timer-template-diagnostics='true']").Should().BeEmpty();
        await component.ClickElementAsync("[data-timer-save='true']");

        IReadOnlyList<WorkspaceTimer> timers = await harness.TimerRepository.GetTimersAsync(harness.WorkspaceId, ct);
        WorkspaceTimer created = timers.Should().ContainSingle(static t => t.PoolName == "discord-pool").Subject;
        _ = created.SelectionMode.Should().Be(TimerSelectionMode.RandomShuffle);
        _ = created.IntervalSeconds.Should().Be(600);
        _ = created.MinChatLinesThreshold.Should().Be(12);
        _ = created.StreamStatusRequirement.Should().Be(StreamStatusRequirement.OnlineOnly);
        _ = created.GameRestriction.Should().Be("Minecraft");
        _ = created.IsEnabled.Should().BeTrue();

        // Verify desktop row & mobile card rendering.
        _ = component.Find($"[data-timer-row='{created.Id}']").TextContent.Should().Contain("discord-pool").And.Contain("Random Shuffle");
        _ = component.Find($"[data-mobile-timer-card='{created.Id}']").TextContent.Should().Contain("discord-pool").And.Contain("Join our community Discord!");
        _ = component.Markup.Should().NotContain("style=");

        // Toggle disabled -> Edit pool interval -> Evaluate Now -> Delete with confirmation.
        await component.ChangeElementAsync($"[data-timer-toggle='{created.Id}']", false);
        _ = (await harness.TimerRepository.GetByIdAsync(harness.WorkspaceId, created.Id, ct))!.IsEnabled.Should().BeFalse();

        await component.ClickElementAsync($"[data-edit-timer='{created.Id}']");
        await component.ChangeElementAsync("[data-timer-interval-seconds='true']", "900");
        await component.ChangeElementAsync("[data-timer-enabled='true']", true);
        await component.ClickElementAsync("[data-timer-save='true']");
        _ = (await harness.TimerRepository.GetByIdAsync(harness.WorkspaceId, created.Id, ct))!.IntervalSeconds.Should().Be(900);

        await component.ClickElementAsync("[data-timers-evaluate-now='true']");
        _ = harness.SmartTimerService.EvaluatedWorkspaceIds.Should().Contain(harness.WorkspaceId);
        _ = component.Find("[data-timers-status='true']").TextContent.Should().Contain("1 timer fired");

        await component.ClickElementAsync($"[data-delete-timer='{created.Id}']");
        _ = component.Find("[data-confirm-delete-timer-dialog='true']").Should().NotBeNull();
        await component.ClickElementAsync($"[data-confirm-delete-timer='{created.Id}']");
        _ = (await harness.TimerRepository.GetTimersAsync(harness.WorkspaceId, ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="Timers"/> configures optional <c>!command</c> bindings, enforces collision checking,
    /// registers permission descriptors, updates built-in designation grants, invalidates cache, renders the bound
    /// <c>!trigger</c> badge, and cleans up orphaned permissions on rename/delete.
    /// </summary>
    [Fact]
    [Trait("Member", "Timers")]
    public async Task Timers_CommandBindingCollisionPermissionsAndOrphanCleanup_WorkEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestManagementHarness harness = new(
            [BuiltInPermissionKeys.UiTimersView, BuiltInPermissionKeys.UiTimersManage],
            [BuiltInPermissionKeys.UiTimersView, BuiltInPermissionKeys.UiTimersManage]);

        StubTimerPermissionRegistry permRegistry = new();
        StubTimerPermissionStore permStore = new();
        PermissionGroup everyoneGroup = permStore.AddGroup(harness.WorkspaceId, "Everyone", "Everyone");
        PermissionGroup subGroup = permStore.AddGroup(harness.WorkspaceId, "Subscriber", "Subscriber");
        PermissionGroup modGroup = permStore.AddGroup(harness.WorkspaceId, "Moderator", "Moderator");
        StubTimerCommandPermissionTracker tracker = new();
        WorkspaceCommandCollisionChecker collisionChecker = new(
            additionalProviders:
            [
                new FixedCollisionProvider("taken"),
                new TimerCustomCommandTriggerProvider(harness.TimerRepository),
            ]);

        _ = harness.Context.Services.AddSingleton<IWorkspaceCommandCollisionChecker>(collisionChecker);
        _ = harness.Context.Services.AddSingleton<IPermissionRegistry>(permRegistry);
        _ = harness.Context.Services.AddSingleton<IPermissionStore>(permStore);
        _ = harness.Context.Services.AddSingleton<IWorkspaceCommandPermissionTracker>(tracker);

        IRenderedComponent<Timers> component = harness.Context.Render<Timers>();
        await component.ClickElementAsync("[data-create-timer='true']");

        await component.ChangeElementAsync("[data-timer-pool-name='true']", "socials");
        await InputElementAsync(component, "[data-timer-routine-message='true']", "Join our Discord!");
        await component.ChangeElementAsync("[data-timer-command-trigger='true']", "!taken");
        await component.ClickElementAsync("[data-timer-save='true']");

        // Collision blocks save and displays error.
        _ = component.Find("[data-timer-editor-error='true']").TextContent.Should().Contain("taken");
        _ = (await harness.TimerRepository.GetTimersAsync(harness.WorkspaceId, ct)).Should().BeEmpty();

        // Fix trigger and configure command binding options.
        await component.ChangeElementAsync("[data-timer-command-trigger='true']", "!Discord");
        await component.ChangeElementAsync("[data-timer-command-permission='true']", "Subscriber");
        await component.ChangeElementAsync("[data-timer-command-global-cooldown='true']", "15");
        await component.ChangeElementAsync("[data-timer-command-user-cooldown='true']", "45");
        await component.ChangeElementAsync("[data-timer-enabled='true']", false);
        await component.ChangeElementAsync("[data-timer-command-enabled='true']", true);
        await component.ChangeElementAsync("[data-timer-command-mark-sent='true']", true);
        await component.ChangeElementAsync("[data-timer-command-public-portal='true']", false);
        await component.ClickElementAsync("[data-timer-save='true']");

        WorkspaceTimer created = (await harness.TimerRepository.GetTimersAsync(harness.WorkspaceId, ct)).Should().ContainSingle().Subject;
        _ = created.IsEnabled.Should().BeFalse();
        _ = created.CommandTrigger.Should().Be("discord");
        _ = created.IsCommandEnabled.Should().BeTrue();
        _ = created.MarkSentOnCommandTrigger.Should().BeTrue();
        _ = created.CommandGlobalCooldownSeconds.Should().Be(15);
        _ = created.CommandUserCooldownSeconds.Should().Be(45);
        _ = created.ShowCommandInPublicPortal.Should().BeFalse();
        _ = created.CommandDefaultAllowedDesignations.HasFlag(PlatformUserDesignations.Subscriber).Should().BeTrue();
        _ = created.CommandDefaultAllowedDesignations.HasFlag(PlatformUserDesignations.Everyone).Should().BeFalse();

        // Descriptor registered, built-in designation grants seeded, and cache invalidated.
        _ = permRegistry.GetByKey("command.discord").Should().NotBeNull();
        _ = permStore.GetGrant(everyoneGroup.Id, "command.discord").Should().Be(PermissionState.Inherit);
        _ = permStore.GetGrant(subGroup.Id, "command.discord").Should().Be(PermissionState.Allow);
        _ = permStore.GetGrant(modGroup.Id, "command.discord").Should().Be(PermissionState.Allow);
        _ = harness.PermissionService.InvalidatedWorkspaceIds.Should().Contain(harness.WorkspaceId);

        // Bound !trigger badge appears in row & mobile card.
        _ = component.Find($"[data-timer-command-badge='{created.Id}']").TextContent.Trim().Should().Be("!discord");
        _ = component.Find($"[data-mobile-timer-command-badge='{created.Id}']").TextContent.Trim().Should().Be("!discord");

        // Rename trigger -> cleans up previous trigger orphan.
        await component.ClickElementAsync($"[data-edit-timer='{created.Id}']");
        await component.ChangeElementAsync("[data-timer-command-trigger='true']", "community");
        await component.ClickElementAsync("[data-timer-save='true']");
        _ = tracker.CleanedTriggers.Should().Contain("discord");

        // Delete timer -> cleans up current trigger orphan.
        await component.ClickElementAsync($"[data-delete-timer='{created.Id}']");
        await component.ClickElementAsync($"[data-confirm-delete-timer='{created.Id}']");
        _ = tracker.CleanedTriggers.Should().Contain("community");
    }

    #endregion

    #region PublicCommandsAndSearch

    /// <summary>
    /// Verifies that <see cref="PublicCommands"/> includes enabled timer-bound commands with
    /// <see cref="WorkspaceTimer.ShowCommandInPublicPortal"/> set to <see langword="true"/>, hides those with
    /// <see langword="false"/> or disabled commands, and enforces permission tiers.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicCommands")]
    public async Task PublicCommands_TimerCommands_HonorShowInPublicPortalAndTierQualification()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using BunitContext ctx = new();
        Workspace workspace = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            Name = "Portal Channel",
            Slug = "portal-channel",
            PrimaryPlatformId = "twitch",
        };

        StubTimerRepository timerRepo = new();
        _ = await timerRepo.UpsertAsync(new WorkspaceTimer
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            PoolName = "socials",
            IntervalSeconds = 300,
            RoutineJson = CommandRoutine.FromPlainText("Join our Discord!").ToJson(),
            IsEnabled = false,
            CommandTrigger = "discord",
            IsCommandEnabled = true,
            ShowCommandInPublicPortal = true,
            CommandDefaultAllowedDesignations = PlatformUserDesignations.Everyone,
            CommandGlobalCooldownSeconds = 10,
            CommandUserCooldownSeconds = 30,
        }, ct);
        _ = await timerRepo.UpsertAsync(new WorkspaceTimer
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            PoolName = "socials",
            IntervalSeconds = 300,
            RoutineJson = CommandRoutine.FromPlainText("Hidden timer command").ToJson(),
            IsEnabled = true,
            CommandTrigger = "secret",
            IsCommandEnabled = true,
            ShowCommandInPublicPortal = false,
        }, ct);
        _ = await timerRepo.UpsertAsync(new WorkspaceTimer
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspace.Id,
            PoolName = "staff",
            IntervalSeconds = 300,
            RoutineJson = CommandRoutine.FromPlainText("Mod only timer").ToJson(),
            IsEnabled = true,
            CommandTrigger = "modtimer",
            IsCommandEnabled = true,
            ShowCommandInPublicPortal = true,
            CommandDefaultAllowedDesignations = PlatformUserDesignations.Moderator | PlatformUserDesignations.Broadcaster,
        }, ct);

        StubPublicPortalService portalService = new(new PortalPageContext(
            Workspace: workspace,
            Viewer: null,
            LinkedIdentities: [],
            AccessStatus: PortalAccessStatus.AllowedReadOnly,
            CanInteract: false,
            AllowAnonymous: true,
            AllowViewerLogin: true,
            AllowViewerActions: false,
            EnabledPages: [],
            AvailableOAuthPlatforms: [],
            DenialReason: null,
            WorkspaceTimeZone: TimeZoneInfo.Utc));
        StubPermissionService permService = new(
            [BuiltInPermissionKeys.UiPublicCommandsView, BuiltInPermissionKeys.ActionRunCommand, "command.discord", "command.secret", "command.modtimer"],
            [BuiltInPermissionKeys.UiPublicCommandsView, BuiltInPermissionKeys.ActionRunCommand, "command.discord", "command.secret", "command.modtimer"]);

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        _ = ctx.Services.AddSingleton<ITimerRepository>(timerRepo);
        _ = ctx.Services.AddSingleton<IPermissionService>(permService);

        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/portal-channel/commands");
        IRenderedComponent<PublicCommands> cut = ctx.Render<PublicCommands>(p => p.Add(x => x.WorkspaceSlug, "portal-channel"));

        _ = cut.Find("[data-portal-command-row='discord']").Should().NotBeNull();
        _ = cut.Find("[data-command-tier-badge='discord']").TextContent.Trim().Should().Be("Everyone");
        _ = cut.FindAll("[data-portal-command-row='secret']").Should().BeEmpty();
        _ = cut.FindAll("[data-portal-command-row='modtimer']").Should().BeEmpty();
        _ = cut.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="CommandsSearchProvider"/> indexes timer-bound commands linking to <c>/timers</c>
    /// gated by <see cref="BuiltInPermissionKeys.UiTimersView"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "SearchAsync")]
    public async Task CommandsSearchProvider_TimerCommand_IndexesWithTimersRouteAndViewPermission()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        StubTimerRepository timerRepo = new();
        _ = await timerRepo.UpsertAsync(new WorkspaceTimer
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            PoolName = "socials",
            IntervalSeconds = 300,
            RoutineJson = CommandRoutine.FromPlainText("Join our Discord server!").ToJson(),
            CommandTrigger = "discord",
            IsCommandEnabled = true,
        }, ct);

        CommandsSearchProvider provider = new(timerRepository: timerRepo);
        IReadOnlyList<WorkspaceSearchResultItem> results = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "discord", IncludeRootScope: false, MaxResults: 10),
            ct);

        WorkspaceSearchResultItem hit = results.Should().ContainSingle().Subject;
        _ = hit.Title.Should().Be("!discord");
        _ = hit.Route.Should().Be("/timers");
        _ = hit.RequiredPermission.Should().Be(BuiltInPermissionKeys.UiTimersView);
    }

    #endregion

    #region CountdownTimers

    /// <summary>
    /// Verifies that <see cref="CountdownTimers"/> enforces permissions, renders responsive Summary and Detail views
    /// cleanly with zero missing-DI crashes, and contains zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "CountdownTimers")]
    public async Task CountdownTimers_SummaryDetailAndPermissionGating_RenderCleanlyWithZeroInlineStyles()
    {
        using TestManagementHarness deniedHarness = new([BuiltInPermissionKeys.UiCountdownTimersView, BuiltInPermissionKeys.UiCountdownTimersManage], []);
        IRenderedComponent<CountdownTimers> denied = deniedHarness.Context.Render<CountdownTimers>();
        _ = denied.Find("[data-countdown-unauthorized='true']").Should().NotBeNull();
        _ = denied.FindAll("[data-countdown-summary-section='true']").Should().BeEmpty();
        _ = denied.Markup.Should().NotContain("style=");

        using TestManagementHarness viewHarness = new(
            [BuiltInPermissionKeys.UiCountdownTimersView, BuiltInPermissionKeys.UiCountdownTimersManage],
            [BuiltInPermissionKeys.UiCountdownTimersView]);

        IRenderedComponent<CountdownTimers> component = viewHarness.Context.Render<CountdownTimers>();
        _ = component.Find("[data-countdown-ready-guidance='true']").Should().NotBeNull();
        _ = component.Find("[data-countdown-widget-grid='true'] .sa-widget-grid").Should().NotBeNull();
        _ = component.FindAll("[data-countdown-summary-card]").Should().HaveCount(3);
        _ = component.Find("[data-countdown-controls-card='true']").Should().NotBeNull();
        _ = component.Find("[data-countdown-cap-summary='true']").TextContent.Should().Contain("Stop at 00:00:00");
        _ = component.Find("[data-datatable-grid='countdown-history-grid']").Should().NotBeNull();
        _ = component.Markup.Should().NotContain("style=");

        // Switch between Summary View and Detail View tabs cleanly.
        await component.ClickElementAsync("[data-countdown-view-tab='summary']");
        _ = component.FindAll("[data-countdown-summary-section='true']").Should().ContainSingle();
        _ = component.FindAll("[data-countdown-detail-section='true']").Should().BeEmpty();

        await component.ClickElementAsync("[data-countdown-view-tab='detail']");
        _ = component.FindAll("[data-countdown-summary-section='true']").Should().BeEmpty();
        _ = component.FindAll("[data-countdown-detail-section='true']").Should().ContainSingle();
        _ = component.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies live multi-instance <see cref="CountdownTimers"/> bUnit interactions backed by <see cref="CountdownTimerService"/>:
    /// creating timers, Start/Pause/Reset/+1m/custom adjustments, settings updates, platform trigger matrix updates,
    /// searchable trigger history, and explicit delete trigger history confirmation modal with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "CountdownTimers")]
    public async Task CountdownTimers_LiveMultiInstanceControlsSettingsMatrixAndDeleteHistoryModal_WorkCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestManagementHarness harness = new(
            [BuiltInPermissionKeys.UiCountdownTimersView, BuiltInPermissionKeys.UiCountdownTimersManage],
            [BuiltInPermissionKeys.UiCountdownTimersView, BuiltInPermissionKeys.UiCountdownTimersManage]);

        using CountdownTimerService timerService = new();
        _ = harness.Context.Services.AddSingleton<ICountdownTimerService>(timerService);

        WorkspaceCountdownTimer existing = await timerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(harness.WorkspaceId, "Subathon", "subathon", InitialDurationSeconds: 600),
            ct);
        _ = await timerService.UpsertPlatformTriggerAsync(
            harness.WorkspaceId,
            existing.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig { FollowIncreaseSeconds = 15 },
            ct);
        _ = await timerService.TriggerExternalAsync(
            new ExternalCountdownTimerTriggerRequest(harness.WorkspaceId, "subathon", "Deck", "ViewerOne", "Bonus time", 30),
            ct);

        IRenderedComponent<CountdownTimers> component = harness.Context.Render<CountdownTimers>();
        _ = component.Find("[data-countdown-summary-card='subathon']").Should().NotBeNull();
        _ = component.Find("[data-countdown-live-readout='subathon']").TextContent.Should().Contain("00:10:30");
        _ = component.Find("[data-countdown-smart-detection-note='true']").Should().NotBeNull();
        _ = component.Find("[data-countdown-platform-card='twitch']").Should().NotBeNull();
        _ = component.FindAll("[data-countdown-history-row]").Should().ContainSingle();

        // Create a second timer via modal.
        await component.ClickElementAsync("[data-countdown-create-open='true']");
        _ = component.Find("[data-countdown-create-modal='true']").Should().NotBeNull();
        await component.ChangeElementAsync("[data-countdown-create-name='true']", "Charity Run");
        await component.ChangeElementAsync("[data-countdown-create-slug='true']", "charity");
        await component.ClickElementAsync("[data-countdown-create-submit='true']");

        _ = component.Find("[data-countdown-summary-card='charity']").Should().NotBeNull();
        _ = component.Find("[data-countdown-timer-selector='true']").Should().NotBeNull();

        // Switch back to Subathon, start, +1m, pause.
        await component.ClickElementAsync("[data-countdown-select-timer='subathon']");
        await component.ClickElementAsync("[data-countdown-control='start']");
        _ = component.Find("[data-countdown-detail-runstatus='true']").TextContent.Should().Contain("Running");

        await component.ClickElementAsync("[data-countdown-control='add-1m']");
        _ = (await timerService.GetTimerByIdAsync(harness.WorkspaceId, existing.Id, ct))!.RemainingSeconds.Should().Be(690);

        await component.ClickElementAsync("[data-countdown-control='pause']");
        _ = component.Find("[data-countdown-detail-runstatus='true']").TextContent.Should().Contain("Paused");

        // Update settings (AllowIncreaseWhilePaused).
        await component.ChangeElementAsync("[data-countdown-edit-allow-paused='true']", true);
        await component.ClickElementAsync("[data-countdown-save-settings='true']");
        _ = (await timerService.GetTimerByIdAsync(harness.WorkspaceId, existing.Id, ct))!.Timer.AllowIncreaseWhilePaused.Should().BeTrue();

        // Add a SimulcastPeer / 3rd-party platform rule and save.
        await component.ChangeElementAsync("[data-countdown-add-platform-input='true']", "streamelements");
        await component.ClickElementAsync("[data-countdown-add-platform-btn='true']");
        await component.ChangeElementAsync("[data-countdown-platform-follow='streamelements']", "20");
        await component.ClickElementAsync("[data-countdown-platform-save='streamelements']");

        IReadOnlyList<CountdownTimerPlatformTriggerSummary> rules = await timerService.GetPlatformTriggersAsync(harness.WorkspaceId, existing.Id, ct);
        _ = rules.Should().Contain(static r => r.Entity.PlatformId == "streamelements" && r.Config.FollowIncreaseSeconds == 20);

        // Explicitly delete trigger history with confirmation modal.
        await component.ClickElementAsync("[data-countdown-delete-history-open='true']");
        _ = component.Find("[data-countdown-delete-history-modal='true']").Should().NotBeNull();
        await component.ClickElementAsync("[data-countdown-delete-history-confirm='true']");

        _ = component.FindAll("[data-countdown-history-row]").Should().BeEmpty();
        _ = component.Markup.Should().NotContain("style=");
    }

    #endregion

    #region Loyalty

    /// <summary>
    /// Verifies that <see cref="Loyalty"/> enforces <c>ui.loyalty.view</c> and <c>ui.loyalty.manage</c> permissions.
    /// </summary>
    [Fact]
    [Trait("Member", "Loyalty")]
    public async Task Loyalty_PermissionGating_EnforcesViewAndManagePermissions()
    {
        using TestManagementHarness deniedHarness = new([BuiltInPermissionKeys.UiLoyaltyView, BuiltInPermissionKeys.UiLoyaltyManage], []);
        IRenderedComponent<Loyalty> denied = deniedHarness.Context.Render<Loyalty>();
        _ = denied.Find("[data-loyalty-unauthorized='true']").Should().NotBeNull();
        _ = denied.FindAll("[data-loyalty-economy-section='true']").Should().BeEmpty();
        _ = denied.Markup.Should().NotContain("style=");

        using TestManagementHarness viewHarness = new([BuiltInPermissionKeys.UiLoyaltyView, BuiltInPermissionKeys.UiLoyaltyManage], [BuiltInPermissionKeys.UiLoyaltyView]);
        IRenderedComponent<Loyalty> viewOnly = viewHarness.Context.Render<Loyalty>();
        _ = viewOnly.Find("[data-loyalty-economy-section='true']").Should().NotBeNull();
        _ = viewOnly.FindAll("[data-loyalty-save-settings='true']").Should().BeEmpty();
        _ = viewOnly.Find("[data-loyalty-currency-singular='true']").HasAttribute("disabled").Should().BeTrue();

        await viewOnly.ClickElementAsync("[data-loyalty-tab='store']");
        _ = viewOnly.FindAll("[data-loyalty-store-editor='true']").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-refund-redemption]").Should().BeEmpty();

        await viewOnly.ClickElementAsync("[data-loyalty-tab='leaderboard']");
        _ = viewOnly.FindAll("[data-loyalty-adjust-section='true']").Should().BeEmpty();
        _ = viewOnly.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies all three <see cref="Loyalty"/> tabs: Economy Settings persistence, Store Item CRUD + Redemption Refund,
    /// and Viewer Leaderboard + Add/Take/Set/GiveAllActive actions with mobile companion cards and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "Loyalty")]
    public async Task Loyalty_ThreeTabsSettingsStoreRefundAndLeaderboardAdjustments_WorkEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestManagementHarness harness = new(
            [BuiltInPermissionKeys.UiLoyaltyView, BuiltInPermissionKeys.UiLoyaltyManage],
            [BuiltInPermissionKeys.UiLoyaltyView, BuiltInPermissionKeys.UiLoyaltyManage]);

        Guid redemptionId = Guid.NewGuid();
        Guid itemId = Guid.NewGuid();
        _ = await harness.LoyaltyStoreService.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            Id = itemId,
            WorkspaceId = harness.WorkspaceId,
            Slug = "existing-alert",
            Title = "Existing Alert",
            Description = "Play alert",
            ItemType = LoyaltyStoreItemType.SoundboardAlert,
            CostPoints = 150,
            IsEnabled = true,
        }, ct);

        harness.LoyaltyStoreService.SeedRedemption(new WorkspaceLoyaltyRedemption
        {
            Id = redemptionId,
            WorkspaceId = harness.WorkspaceId,
            StoreItemId = itemId,
            ItemSlug = "existing-alert",
            ItemTitle = "Existing Alert",
            PlatformId = "twitch",
            PlatformUserId = "u-1",
            RedeemerLogin = "alice",
            RedeemerDisplayName = "Alice",
            CostPoints = 150,
            Status = LoyaltyRedemptionStatus.Fulfilled,
            RedeemedAtUtc = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero),
        });

        harness.LoyaltyPointsService.SeedViewer(new ViewerLoyaltyProfile(
            Guid.NewGuid(),
            harness.WorkspaceId,
            "twitch",
            "u-1",
            "alice",
            "Alice",
            500,
            3600,
            120,
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)));

        IRenderedComponent<Loyalty> component = harness.Context.Render<Loyalty>();
        _ = component.Markup.Should().NotContain("style=");

        // Tab 1: Economy & Settings save.
        await component.ChangeElementAsync("[data-loyalty-currency-singular='true']", "coin");
        await component.ChangeElementAsync("[data-loyalty-currency-plural='true']", "coins");
        await component.ChangeElementAsync("[data-loyalty-online-payout='true']", "25");
        await component.ChangeElementAsync("[data-loyalty-tier1-mult='true']", "2.0");
        await component.ChangeElementAsync("[data-loyalty-decay-enabled='true']", true);
        await component.ChangeElementAsync("[data-loyalty-decay-mode='true']", nameof(LoyaltyDecayMode.Flat));
        await component.ChangeElementAsync("[data-loyalty-allow-portal-transfers='true']", false);
        await component.ClickElementAsync("[data-loyalty-save-settings='true']");

        WorkspaceLoyaltySettings savedSettings = await harness.LoyaltySettingsStore.GetOrDefaultAsync(harness.WorkspaceId, ct);
        _ = savedSettings.CurrencySingularName.Should().Be("coin");
        _ = savedSettings.CurrencyPluralName.Should().Be("coins");
        _ = savedSettings.OnlineBasePayoutPoints.Should().Be(25);
        _ = savedSettings.Tier1Multiplier.Should().Be(2.0m);
        _ = savedSettings.InactivityDecayEnabled.Should().BeTrue();
        _ = savedSettings.InactivityDecayMode.Should().Be(LoyaltyDecayMode.Flat);
        _ = savedSettings.AllowPortalPointTransfers.Should().BeFalse();

        // Tab 2: Store Item CRUD & Redemption Refund.
        await component.ClickElementAsync("[data-loyalty-tab='store']");
        _ = component.Markup.Should().NotContain("style=");

        await component.ChangeElementAsync("[data-store-item-slug='true']", "hydrate");
        await component.ChangeElementAsync("[data-store-item-title='true']", "Hydrate");
        await component.ChangeElementAsync("[data-store-item-description='true']", "Drink water!");
        await component.ChangeElementAsync("[data-store-item-type='true']", nameof(LoyaltyStoreItemType.CustomRoutine));
        await component.ChangeElementAsync("[data-store-item-cost='true']", "75");
        await component.ChangeElementAsync("[data-store-item-max-stream='true']", "5");
        await component.ChangeElementAsync("[data-store-item-alert-template='true']", "{user} hydrated!");
        await component.ChangeElementAsync("[data-store-item-require-live='true']", true);
        await component.ClickElementAsync("[data-store-item-save='true']");

        IReadOnlyList<WorkspaceLoyaltyStoreItem> storeItems = await harness.LoyaltyStoreService.GetItemsAsync(harness.WorkspaceId, cancellationToken: ct);
        WorkspaceLoyaltyStoreItem hydrate = storeItems.Should().ContainSingle(static i => i.Slug == "hydrate").Subject;
        _ = hydrate.CostPoints.Should().Be(75);
        _ = hydrate.MaxRedemptionsPerStream.Should().Be(5);
        _ = hydrate.RequireStreamLive.Should().BeTrue();

        _ = component.Find($"[data-mobile-store-item-card='{hydrate.Id}']").TextContent.Should().Contain("Hydrate");
        _ = component.Find($"[data-mobile-redemption-card='{redemptionId}']").TextContent.Should().Contain("Existing Alert");
        _ = component.Find($"[data-mobile-refund-redemption='{redemptionId}']").ClassList.Should().Contain("sa-touch-target");

        // Toggle & Delete created store item.
        await component.ChangeElementAsync($"[data-store-item-toggle='{hydrate.Id}']", false);
        _ = (await harness.LoyaltyStoreService.GetItemByIdAsync(harness.WorkspaceId, hydrate.Id, ct))!.IsEnabled.Should().BeFalse();

        await component.ClickElementAsync($"[data-delete-store-item='{hydrate.Id}']");
        await component.ClickElementAsync($"[data-confirm-delete-store-item='{hydrate.Id}']");
        _ = (await harness.LoyaltyStoreService.GetItemByIdAsync(harness.WorkspaceId, hydrate.Id, ct)).Should().BeNull();

        // Refund redemption via mobile companion card action.
        await component.ClickElementAsync($"[data-mobile-refund-redemption='{redemptionId}']");
        _ = (await harness.LoyaltyStoreService.GetRedemptionByIdAsync(harness.WorkspaceId, redemptionId, ct))!.Status.Should().Be(LoyaltyRedemptionStatus.Refunded);
        _ = component.FindAll($"[data-mobile-refund-redemption='{redemptionId}']").Should().BeEmpty();

        // Tab 3: Leaderboard, Add / Take / Set, GiveAllActive.
        await component.ClickElementAsync("[data-loyalty-tab='leaderboard']");
        _ = component.Markup.Should().NotContain("style=");
        _ = component.Find("[data-leaderboard-row='u-1']").TextContent.Should().Contain("Alice").And.Contain("1h 0m").And.Contain("120");
        _ = component.Find("[data-mobile-leaderboard-card='u-1']").TextContent.Should().Contain("Alice");

        await component.ChangeElementAsync("[data-loyalty-adjust-target='true']", "@alice");
        await component.ChangeElementAsync("[data-loyalty-adjust-action='true']", "Add");
        await component.ChangeElementAsync("[data-loyalty-adjust-amount='true']", "250");
        await component.ClickElementAsync("[data-loyalty-adjust-apply='true']");
        _ = (await harness.LoyaltyPointsService.GetBalanceAsync(harness.WorkspaceId, "twitch", "u-1", ct)).Should().Be(750);

        await component.ChangeElementAsync("[data-loyalty-adjust-action='true']", "Take");
        await component.ChangeElementAsync("[data-loyalty-adjust-amount='true']", "100");
        await component.ClickElementAsync("[data-loyalty-adjust-apply='true']");
        _ = (await harness.LoyaltyPointsService.GetBalanceAsync(harness.WorkspaceId, "twitch", "u-1", ct)).Should().Be(650);

        await component.ChangeElementAsync("[data-loyalty-adjust-action='true']", "Set");
        await component.ChangeElementAsync("[data-loyalty-adjust-amount='true']", "1000");
        await component.ClickElementAsync("[data-loyalty-adjust-apply='true']");
        _ = (await harness.LoyaltyPointsService.GetBalanceAsync(harness.WorkspaceId, "twitch", "u-1", ct)).Should().Be(1000);

        await component.ChangeElementAsync("[data-loyalty-give-all-amount='true']", "50");
        await component.ClickElementAsync("[data-loyalty-give-all-active='true']");
        _ = (await harness.LoyaltyPointsService.GetBalanceAsync(harness.WorkspaceId, "twitch", "u-1", ct)).Should().Be(1050);
    }

    #endregion

    #region Quotes

    /// <summary>
    /// Verifies that <see cref="Quotes"/> enforces <c>ui.quotes.view</c> and <c>ui.quotes.manage</c> permissions.
    /// </summary>
    [Fact]
    [Trait("Member", "Quotes")]
    public async Task Quotes_PermissionGating_EnforcesViewAndManagePermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestManagementHarness deniedHarness = new([BuiltInPermissionKeys.UiQuotesView, BuiltInPermissionKeys.UiQuotesManage], []);
        IRenderedComponent<Quotes> denied = deniedHarness.Context.Render<Quotes>();
        _ = denied.Find("[data-quotes-unauthorized='true']").Should().NotBeNull();
        _ = denied.FindAll("[data-quotes-list-section='true']").Should().BeEmpty();
        _ = denied.Markup.Should().NotContain("style=");

        using TestManagementHarness viewHarness = new([BuiltInPermissionKeys.UiQuotesView, BuiltInPermissionKeys.UiQuotesManage], [BuiltInPermissionKeys.UiQuotesView]);
        _ = await viewHarness.QuoteService.AddQuoteAsync(viewHarness.WorkspaceId, "Read-only quote", "Streamer", "twitch", "Minecraft", ct);

        IRenderedComponent<Quotes> viewOnly = viewHarness.Context.Render<Quotes>();
        _ = viewOnly.Find("[data-quotes-list-section='true']").TextContent.Should().Contain("Read-only quote");
        _ = viewOnly.FindAll("[data-quote-add-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-edit-quote]").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-delete-quote]").Should().BeEmpty();
        _ = viewOnly.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies <see cref="Quotes"/> add, list, mobile cards, search, inline edit, random preview,
    /// and delete with confirmation without renumbering remaining quotes.
    /// </summary>
    [Fact]
    [Trait("Member", "Quotes")]
    public async Task Quotes_AddSearchInlineEditRandomAndDelete_WorkEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestManagementHarness harness = new(
            [BuiltInPermissionKeys.UiQuotesView, BuiltInPermissionKeys.UiQuotesManage],
            [BuiltInPermissionKeys.UiQuotesView, BuiltInPermissionKeys.UiQuotesManage]);

        IRenderedComponent<Quotes> component = harness.Context.Render<Quotes>();
        _ = component.Markup.Should().NotContain("style=");

        // Add two quotes.
        await component.ChangeElementAsync("[data-quote-add-text='true']", "First legendary quote");
        await component.ChangeElementAsync("[data-quote-add-author='true']", "Alice");
        await component.ChangeElementAsync("[data-quote-add-game='true']", "Elden Ring");
        await component.ClickElementAsync("[data-quote-add-submit='true']");

        await component.ChangeElementAsync("[data-quote-add-text='true']", "Second hilarious quote");
        await component.ChangeElementAsync("[data-quote-add-author='true']", "Bob");
        await component.ChangeElementAsync("[data-quote-add-game='true']", "Portal 2");
        await component.ClickElementAsync("[data-quote-add-submit='true']");

        _ = component.Find("[data-quote-row='1']").TextContent.Should().Contain("#1").And.Contain("First legendary quote").And.Contain("Elden Ring");
        _ = component.Find("[data-mobile-quote-card='2']").TextContent.Should().Contain("#2").And.Contain("Second hilarious quote");
        _ = component.Find("[data-quote-created='1']").TextContent.Trim().Should().NotBeNullOrEmpty();

        // Random quote preview.
        await component.ClickElementAsync("[data-quotes-random='true']");
        _ = component.Find("[data-random-quote-preview='true']").Should().NotBeNull();

        // Search filters down to quote #2.
        await InputElementAsync(component, "[data-quotes-search='true']", "Portal");
        _ = component.FindAll("[data-quote-row='1']").Should().BeEmpty();
        _ = component.FindAll("[data-quote-row='2']").Should().ContainSingle();

        // Clear search.
        await InputElementAsync(component, "[data-quotes-search='true']", string.Empty);
        _ = component.FindAll("[data-quote-row]").Should().HaveCount(2);

        // Inline edit quote #1.
        await component.ClickElementAsync("[data-edit-quote='1']");
        await component.ChangeElementAsync("[data-quote-edit-input='1']", "Updated legendary quote");
        await component.ClickElementAsync("[data-quote-edit-save='1']");
        _ = (await harness.QuoteService.GetByNumberAsync(harness.WorkspaceId, 1, ct))!.Text.Should().Be("Updated legendary quote");
        _ = component.Find("[data-quote-text='1']").TextContent.Should().Be("Updated legendary quote");

        // Delete quote #1 with confirmation -> #2 keeps immutable QuoteNumber 2.
        await component.ClickElementAsync("[data-delete-quote='1']");
        _ = component.Find("[data-confirm-delete-quote-dialog='true']").Should().NotBeNull();
        await component.ClickElementAsync("[data-confirm-delete-quote='1']");

        IReadOnlyList<WorkspaceQuote> remaining = await harness.QuoteService.ListAsync(harness.WorkspaceId, ct);
        _ = remaining.Should().ContainSingle().Which.QuoteNumber.Should().Be(2);
        _ = component.Markup.Should().NotContain("style=");
    }

    #endregion

    /// <summary>
    /// Dispatches an <c>oninput</c> event atomically on the component renderer dispatcher.
    /// </summary>
    /// <typeparam name="TComponent">The rendered component type.</typeparam>
    /// <param name="component">The rendered bUnit component.</param>
    /// <param name="cssSelector">The CSS selector for the target input element.</param>
    /// <param name="value">The new input value.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous input event.</returns>
    private static Task InputElementAsync<TComponent>(
        IRenderedComponent<TComponent> component,
        string cssSelector,
        object? value)
        where TComponent : IComponent =>
        component.InvokeAsync(() => component.Find(cssSelector).InputAsync(new ChangeEventArgs { Value = value }));

    /// <summary>
    /// Self-contained bUnit test harness providing optional DI services for management pages.
    /// </summary>
    private sealed class TestManagementHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestManagementHarness"/> class.
        /// </summary>
        /// <param name="knownPermissions">Permission keys recognized by the stub permission service.</param>
        /// <param name="grantedPermissions">Permission keys granted to the current actor.</param>
        public TestManagementHarness(
            IReadOnlyCollection<string> knownPermissions,
            IReadOnlyCollection<string> grantedPermissions)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Channel",
                PrimaryPlatformId = "twitch",
            };

            this.TimerRepository = new StubTimerRepository();
            this.SmartTimerService = new StubSmartTimerService();
            this.LoyaltySettingsStore = new StubLoyaltySettingsStore();
            this.LoyaltyStoreService = new StubLoyaltyStoreService();
            this.LoyaltyPointsService = new StubLoyaltyPointsService();
            this.QuoteService = new StubQuoteService();

            this.PermissionService = new StubPermissionService(knownPermissions, grantedPermissions);
            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IPermissionService>(this.PermissionService);
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(this.Workspace, IsOwner: false, [])));
            _ = this.Context.Services.AddSingleton<ITimerRepository>(this.TimerRepository);
            _ = this.Context.Services.AddSingleton<ISmartTimerService>(this.SmartTimerService);
            _ = this.Context.Services.AddSingleton<ITagRegistry>(new TagRegistry());
            _ = this.Context.Services.AddSingleton<ILoyaltySettingsStore>(this.LoyaltySettingsStore);
            _ = this.Context.Services.AddSingleton<ILoyaltyStoreService>(this.LoyaltyStoreService);
            _ = this.Context.Services.AddSingleton<ILoyaltyPointsService>(this.LoyaltyPointsService);
            _ = this.Context.Services.AddSingleton<IViewerProfileStore>(this.LoyaltyPointsService);
            _ = this.Context.Services.AddSingleton<IQuoteService>(this.QuoteService);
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
        /// Gets the bUnit test context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the stub permission service.
        /// </summary>
        public StubPermissionService PermissionService { get; }

        /// <summary>
        /// Gets the stub timer repository.
        /// </summary>
        public StubTimerRepository TimerRepository { get; }

        /// <summary>
        /// Gets the stub smart timer service.
        /// </summary>
        public StubSmartTimerService SmartTimerService { get; }

        /// <summary>
        /// Gets the stub loyalty settings store.
        /// </summary>
        public StubLoyaltySettingsStore LoyaltySettingsStore { get; }

        /// <summary>
        /// Gets the stub loyalty store service.
        /// </summary>
        public StubLoyaltyStoreService LoyaltyStoreService { get; }

        /// <summary>
        /// Gets the stub loyalty points and viewer profile store service.
        /// </summary>
        public StubLoyaltyPointsService LoyaltyPointsService { get; }

        /// <summary>
        /// Gets the stub quote service.
        /// </summary>
        public StubQuoteService QuoteService { get; }

        /// <inheritdoc/>
        public void Dispose() => this.Context.Dispose();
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
    /// Stub permission service returning configured permission decisions.
    /// </summary>
    private sealed class StubPermissionService(
        IReadOnlyCollection<string> knownPermissions,
        IReadOnlyCollection<string> grantedPermissions) : IPermissionService
    {
        /// <summary>
        /// Set of recognized permission keys for this test harness.
        /// </summary>
        private readonly HashSet<string> _known = new(knownPermissions, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Set of granted permission keys for this test harness.
        /// </summary>
        private readonly HashSet<string> _granted = new(grantedPermissions, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gets the list of workspace identifiers passed to <see cref="InvalidateWorkspaceAsync"/>.
        /// </summary>
        public List<Guid> InvalidatedWorkspaceIds { get; } = [];

        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool allowed = this._known.Contains(permissionKey) && this._granted.Contains(permissionKey);
            return ValueTask.FromResult(allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed in test.")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied in test."));
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._known.Contains(permissionKey) && this._granted.Contains(permissionKey));

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.InvalidatedWorkspaceIds.Add(workspaceId);
            return ValueTask.CompletedTask;
        }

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
    /// In-memory <see cref="ITimerRepository"/> test double.
    /// </summary>
    private sealed class StubTimerRepository : ITimerRepository
    {
        /// <summary>
        /// Stored timers keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceTimer> _timers = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>([.. this._timers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.TryGetValue(timerId, out WorkspaceTimer? timer) && timer.WorkspaceId == workspaceId ? timer : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default)
        {
            string normalized = BuiltInCommandRegistry.NormalizeTrigger(trigger);
            return ValueTask.FromResult(string.IsNullOrEmpty(normalized)
                ? null
                : this._timers.Values.FirstOrDefault(t =>
                    t.WorkspaceId == workspaceId
                    && string.Equals(BuiltInCommandRegistry.NormalizeTrigger(t.CommandTrigger), normalized, StringComparison.OrdinalIgnoreCase)));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default)
        {
            if (timer.Id == Guid.Empty)
            {
                timer.Id = Guid.CreateVersion7();
            }

            string normalized = BuiltInCommandRegistry.NormalizeTrigger(timer.CommandTrigger);
            timer.CommandTrigger = string.IsNullOrEmpty(normalized) ? null : normalized;
            this._timers[timer.Id] = timer;
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default)
        {
            if (this._timers.TryGetValue(timerId, out WorkspaceTimer? timer) && timer.WorkspaceId == workspaceId)
            {
                _ = this._timers.Remove(timerId);
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="ISmartTimerService"/> test double.
    /// </summary>
    private sealed class StubSmartTimerService : ISmartTimerService
    {
        /// <summary>
        /// Gets the workspace identifiers passed to <see cref="EvaluateWorkspaceTimersAsync"/>.
        /// </summary>
        public List<Guid> EvaluatedWorkspaceIds { get; } = [];

        /// <inheritdoc/>
        public void RecordChatLine(Guid workspaceId)
        {
        }

        /// <inheritdoc/>
        public ValueTask<int> EvaluateDueTimersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<int> EvaluateWorkspaceTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.EvaluatedWorkspaceIds.Add(workspaceId);
            return ValueTask.FromResult(1);
        }

        /// <inheritdoc/>
        public ValueTask MarkTimerSentFromCommandAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IAdditionalCommandTriggerProvider"/> exposing a fixed conflicting trigger for collision tests.
    /// </summary>
    private sealed class FixedCollisionProvider(string trigger) : IAdditionalCommandTriggerProvider
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AdditionalCommandTriggerEntry>> GetTriggersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AdditionalCommandTriggerEntry>>([
                new AdditionalCommandTriggerEntry(Guid.NewGuid(), trigger, "CustomCommand", trigger),
            ]);
    }

    /// <summary>
    /// In-memory <see cref="IPermissionRegistry"/> test double.
    /// </summary>
    private sealed class StubTimerPermissionRegistry : IPermissionRegistry
    {
        /// <summary>Registered descriptors keyed by permission key.</summary>
        private readonly Dictionary<string, PermissionDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public void Register(PermissionDescriptor descriptor) => this._descriptors[descriptor.Key] = descriptor;

        /// <inheritdoc/>
        public bool Unregister(string key) => this._descriptors.Remove(key);

        /// <inheritdoc/>
        public PermissionDescriptor? GetByKey(string key) => this._descriptors.GetValueOrDefault(key);

        /// <inheritdoc/>
        public IReadOnlyList<PermissionDescriptor> GetByCategory(string category) =>
            [.. this._descriptors.Values.Where(d => string.Equals(d.Category, category, StringComparison.OrdinalIgnoreCase))];

        /// <inheritdoc/>
        public IReadOnlyList<PermissionDescriptor> GetAll() => [.. this._descriptors.Values];

        /// <inheritdoc/>
        public IReadOnlyList<string> GetCategories() => [.. this._descriptors.Values.Select(static d => d.Category).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> test double tracking group grants for timer command tests.
    /// </summary>
    private sealed class StubTimerPermissionStore : IPermissionStore
    {
        /// <summary>Configured groups.</summary>
        private readonly List<PermissionGroup> _groups = [];

        /// <summary>Stored grants keyed by <c>(GroupId, PermissionKey)</c>.</summary>
        private readonly Dictionary<(Guid GroupId, string Key), PermissionState> _grants = [];

        /// <summary>Adds a workspace permission group.</summary>
        public PermissionGroup AddGroup(Guid workspaceId, string name, string? designation)
        {
            PermissionGroup group = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Name = name,
                MappedPlatformDesignation = designation,
            };
            this._groups.Add(group);
            return group;
        }

        /// <summary>Gets the current grant state for a group and key.</summary>
        public PermissionState GetGrant(Guid groupId, string permissionKey) =>
            this._grants.TryGetValue((groupId, permissionKey.ToUpperInvariant()), out PermissionState state)
                ? state
                : PermissionState.Inherit;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this._groups.Where(g => g.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([
                .. this._grants
                    .Where(kv => kv.Key.GroupId == groupId)
                    .Select(kv => new PermissionGrant { Id = Guid.NewGuid(), GroupId = groupId, PermissionKey = kv.Key.Key, State = kv.Value }),
            ]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default)
        {
            this._grants[(groupId, permissionKey.ToUpperInvariant())] = state;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionGroup());

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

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
    /// Recording <see cref="IWorkspaceCommandPermissionTracker"/> test double.
    /// </summary>
    private sealed class StubTimerCommandPermissionTracker : IWorkspaceCommandPermissionTracker
    {
        /// <summary>Gets cleaned triggers recorded by <see cref="CleanupOrphanedCommandPermissionsAsync"/>.</summary>
        public List<string> CleanedTriggers { get; } = [];

        /// <inheritdoc/>
        public ValueTask SyncScriptCommandPermissionsAsync(
            Guid workspaceId,
            IEnumerable<string> previousTriggers,
            IEnumerable<ScriptCommandRegistration> currentRegistrations,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> CleanupOrphanedCommandPermissionsAsync(
            Guid workspaceId,
            IEnumerable<string> candidateTriggers,
            CancellationToken cancellationToken = default)
        {
            List<string> removed = [];
            foreach (string trigger in candidateTriggers)
            {
                this.CleanedTriggers.Add(trigger);
                removed.Add($"command.{trigger}");
            }

            return ValueTask.FromResult<IReadOnlyList<string>>(removed);
        }
    }

    /// <summary>
    /// Stub <see cref="IViewerPortalService"/> returning a fixed <see cref="PortalPageContext"/>.
    /// </summary>
    private sealed class StubPublicPortalService(PortalPageContext context) : IViewerPortalService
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
            string workspaceSlug) => new(true, false, [], null, null);

        /// <inheritdoc/>
        public ViewerSessionCookiePayload? GetCurrentViewer(Microsoft.AspNetCore.Http.HttpContext? httpContext, Guid workspaceId) => context.Viewer;
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltySettingsStore"/> test double.
    /// </summary>
    private sealed class StubLoyaltySettingsStore : ILoyaltySettingsStore
    {
        /// <summary>
        /// Stored settings keyed by workspace identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltySettings> _settings = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceLoyaltySettings? existing)
                ? existing
                : new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Values.Where(static s => s.IsLoyaltyEnabled).Select(static s => s.WorkspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            if (settings.Id == Guid.Empty)
            {
                settings.Id = Guid.NewGuid();
            }

            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltyStoreService"/> test double.
    /// </summary>
    private sealed class StubLoyaltyStoreService : ILoyaltyStoreService
    {
        /// <summary>
        /// Stored catalog items keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltyStoreItem> _items = [];

        /// <summary>
        /// Stored redemptions keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltyRedemption> _redemptions = [];

        /// <summary>
        /// Seeds a redemption record for testing refunds.
        /// </summary>
        /// <param name="redemption">The redemption record to seed.</param>
        public void SeedRedemption(WorkspaceLoyaltyRedemption redemption) => this._redemptions[redemption.Id] = redemption;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(Guid workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyStoreItem>>([.. this._items.Values.Where(i => i.WorkspaceId == workspaceId && (!enabledOnly || i.IsEnabled))]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.TryGetValue(itemId, out WorkspaceLoyaltyStoreItem? item) && item.WorkspaceId == workspaceId ? item : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Values.FirstOrDefault(i => i.WorkspaceId == workspaceId && string.Equals(i.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem> SaveItemAsync(WorkspaceLoyaltyStoreItem item, CancellationToken cancellationToken = default)
        {
            if (item.Id == Guid.Empty)
            {
                item.Id = Guid.NewGuid();
            }

            this._items[item.Id] = item;
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc/>
        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default)
        {
            if (this._items.TryGetValue(itemId, out WorkspaceLoyaltyStoreItem? existing) && existing.WorkspaceId == workspaceId)
            {
                _ = this._items.Remove(itemId);
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(Guid workspaceId, LoyaltyRedemptionStatus? status = null, int limit = 100, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyRedemption>>([.. this._redemptions.Values.Where(r => r.WorkspaceId == workspaceId && (!status.HasValue || r.Status == status.Value)).Take(limit)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(Guid workspaceId, Guid redemptionId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._redemptions.TryGetValue(redemptionId, out WorkspaceLoyaltyRedemption? r) && r.WorkspaceId == workspaceId ? r : null);

        /// <inheritdoc/>
        public ValueTask<LoyaltyRedemptionResult> RedeemAsync(LoyaltyRedemptionRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<LoyaltyRefundResult> RefundRedemptionAsync(
            Guid workspaceId,
            Guid redemptionId,
            Guid? moderatedByPanelUserId = null,
            string? reason = null,
            CancellationToken cancellationToken = default)
        {
            if (!this._redemptions.TryGetValue(redemptionId, out WorkspaceLoyaltyRedemption? r) || r.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult(new LoyaltyRefundResult(false, NotFound: true));
            }

            r.Status = LoyaltyRedemptionStatus.Refunded;
            r.CancellationReason = reason;
            r.ModeratedByPanelUserId = moderatedByPanelUserId;
            return ValueTask.FromResult(new LoyaltyRefundResult(true, PointsRefunded: r.CostPoints, Redemption: r));
        }
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltyPointsService"/> and <see cref="IViewerProfileStore"/> test double.
    /// </summary>
    private sealed class StubLoyaltyPointsService : ILoyaltyPointsService, IViewerProfileStore
    {
        /// <summary>
        /// Stored viewer profiles keyed by <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), ViewerLoyaltyProfile> _profiles = [];

        /// <summary>
        /// Seeds a viewer loyalty profile for testing leaderboard and point adjustments.
        /// </summary>
        /// <param name="profile">The viewer profile to seed.</param>
        public void SeedViewer(ViewerLoyaltyProfile profile) =>
            this._profiles[(profile.WorkspaceId, profile.PlatformId, profile.PlatformUserId)] = profile;

        /// <inheritdoc/>
        public ValueTask<long> GetBalanceAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? p) ? p.Points : 0L);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AddPointsAsync(Guid workspaceId, string platformId, string platformUserId, long amount, CancellationToken cancellationToken = default) =>
            this.AdjustPointsAsync(workspaceId, platformId, platformUserId, amount, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> TakePointsAsync(Guid workspaceId, string platformId, string platformUserId, long amount, CancellationToken cancellationToken = default) =>
            this.AdjustPointsAsync(workspaceId, platformId, platformUserId, -amount, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            (Guid workspaceId, string platformId, string platformUserId) key = (workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile updated = this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing)
                ? existing with { Points = Math.Max(0, points) }
                : new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, Math.Max(0, points), 0, 0, DateTimeOffset.UtcNow);
            this._profiles[key] = updated;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<int> GiveAllActiveAsync(Guid workspaceId, long amount, TimeSpan? activeWindow = null, CancellationToken cancellationToken = default)
        {
            List<(Guid WorkspaceId, string PlatformId, string UserId)> keys = [.. this._profiles.Keys.Where(k => k.WorkspaceId == workspaceId)];
            foreach ((Guid WorkspaceId, string PlatformId, string UserId) key in keys)
            {
                ViewerLoyaltyProfile existing = this._profiles[key];
                this._profiles[key] = existing with { Points = existing.Points + amount };
            }

            return ValueTask.FromResult(keys.Count);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetLeaderboardAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            this.GetTopByPointsAsync(workspaceId, count, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault((workspaceId, platformId, platformUserId)));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p =>
                p.WorkspaceId == workspaceId
                && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.LastKnownLogin, login, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId).OrderByDescending(static p => p.Points).Take(count)]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            (Guid workspaceId, string platformId, string platformUserId) key = (workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile updated = this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing)
                ? existing with { Points = Math.Max(0, existing.Points + delta) }
                : new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, Math.Max(0, delta), 0, 0, DateTimeOffset.UtcNow);
            this._profiles[key] = updated;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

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

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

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

    /// <summary>
    /// In-memory <see cref="IQuoteService"/> test double preserving monotonic quote numbers.
    /// </summary>
    private sealed class StubQuoteService : IQuoteService
    {
        /// <summary>
        /// Stored quotes per workspace.
        /// </summary>
        private readonly Dictionary<Guid, List<WorkspaceQuote>> _quotes = [];

        /// <summary>
        /// Monotonic quote counter per workspace.
        /// </summary>
        private readonly Dictionary<Guid, int> _nextNumbers = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote> AddQuoteAsync(
            Guid workspaceId,
            string text,
            string authorDisplayName,
            string? platformId = null,
            string? gameCategoryOverride = null,
            CancellationToken cancellationToken = default)
        {
            int next = this._nextNumbers.TryGetValue(workspaceId, out int current) ? current : 1;
            this._nextNumbers[workspaceId] = next + 1;

            WorkspaceQuote quote = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                QuoteNumber = next,
                Text = text.Trim(),
                AuthorDisplayName = authorDisplayName,
                GameCategory = gameCategoryOverride,
                CreatedAtUtc = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero),
            };

            if (!this._quotes.TryGetValue(workspaceId, out List<WorkspaceQuote>? list))
            {
                list = [];
                this._quotes[workspaceId] = list;
            }

            list.Add(quote);
            return ValueTask.FromResult(quote);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetByNumberAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._quotes.GetValueOrDefault(workspaceId)?.FirstOrDefault(q => q.QuoteNumber == quoteNumber));

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> GetRandomAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._quotes.GetValueOrDefault(workspaceId)?.FirstOrDefault());

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> SearchAsync(Guid workspaceId, string query, CancellationToken cancellationToken = default)
        {
            List<WorkspaceQuote> list = this._quotes.GetValueOrDefault(workspaceId) ?? [];
            IReadOnlyList<WorkspaceQuote> matches =
            [
                .. list.Where(q =>
                    q.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || q.AuthorDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(q.GameCategory) && q.GameCategory.Contains(query, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(static q => q.QuoteNumber),
            ];
            return ValueTask.FromResult(matches);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceQuote>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceQuote>>([.. (this._quotes.GetValueOrDefault(workspaceId) ?? []).OrderBy(static q => q.QuoteNumber)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceQuote?> EditQuoteAsync(Guid workspaceId, int quoteNumber, string newText, CancellationToken cancellationToken = default)
        {
            WorkspaceQuote? found = this._quotes.GetValueOrDefault(workspaceId)?.FirstOrDefault(q => q.QuoteNumber == quoteNumber);
            found?.Text = newText.Trim();

            return ValueTask.FromResult(found);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteQuoteAsync(Guid workspaceId, int quoteNumber, CancellationToken cancellationToken = default)
        {
            List<WorkspaceQuote>? list = this._quotes.GetValueOrDefault(workspaceId);
            if (list is null)
            {
                return ValueTask.FromResult(false);
            }

            int removed = list.RemoveAll(q => q.QuoteNumber == quoteNumber);
            return ValueTask.FromResult(removed > 0);
        }
    }
}
