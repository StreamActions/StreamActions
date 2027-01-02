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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Scripting;
using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Security;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// Comprehensive bUnit tests for <see cref="Commands"/> (<c>/commands</c>), covering permissions,
/// query parameter pre-population, filtering, <c>DataTableGrid</c> + <c>MobileCardTemplate</c>,
/// inline toggle/duplicate/delete, slide-over editor drawer (aliases, SMF permissions, counters,
/// live AST validation, Variable Insert Pill Bar, 1-click Action Blocks upgrade, ClearScript JS modal),
/// and the Built-In Commands tab.
/// </summary>
public sealed class CommandsPageTests
{
    #region AuthorizationAndQueryParameters

    /// <summary>
    /// Verifies that <see cref="Commands"/> denies access when the user lacks <c>ui.commands.view</c>
    /// and renders cleanly in a minimal harness without optional services.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public void Commands_WhenUnauthorizedOrMinimalHarness_HandlesGracefully()
    {
        using CommandsTestHarness unauthorizedHarness = new(grantedPermissions: []);
        IRenderedComponent<Commands> unauthorizedComponent = unauthorizedHarness.Context.Render<Commands>();

        unauthorizedComponent.WaitForAssertion(() =>
        {
            _ = unauthorizedComponent.FindAll("[data-commands-unauthorized='true']").Should().ContainSingle();
            _ = unauthorizedComponent.FindAll("[data-custom-commands-section='true']").Should().BeEmpty();
            _ = unauthorizedComponent.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        using BunitContext minimalContext = new();
        Workspace workspace = new()
        {
            Id = Guid.CreateVersion7(),
            OwnerUserId = Guid.CreateVersion7(),
            Name = "Minimal",
            Slug = "minimal",
            PrimaryPlatformId = "twitch",
        };
        AccessibleWorkspace accessible = new(workspace, true, [], WorkspaceSessionAuthStatus.Ready);
        PanelUser rootUser = new()
        {
            Id = workspace.OwnerUserId,
            DisplayName = "RootAdmin",
            IsRoot = true,
            IsGlobalAdmin = true,
        };
        ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(rootUser, mfaVerified: true);

        _ = minimalContext.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
        _ = minimalContext.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(accessible));

        IRenderedComponent<Commands> minimalComponent = minimalContext.Render<Commands>();
        minimalComponent.WaitForAssertion(() =>
        {
            _ = minimalComponent.FindAll("[data-custom-commands-section='true']").Should().ContainSingle();
            _ = minimalComponent.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies that <c>?q=</c> and <c>?tab=builtin&amp;q=</c> query parameters pre-populate the search input and active tab.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public void Commands_WithQueryParameters_PrePopulatesSearchAndActiveTab()
    {
        using CommandsTestHarness harness = new(
            grantedPermissions: [BuiltInPermissionKeys.UiCommandsView]);

        _ = harness.SeedCommand("hello", "Hello {sender}!");
        _ = harness.SeedCommand("bye", "Goodbye {sender}!");

        NavigationManager nav = harness.Context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/commands?q=hello");

        IRenderedComponent<Commands> customQueryComponent = harness.Context.Render<Commands>();
        customQueryComponent.WaitForAssertion(() =>
        {
            AngleSharp.Dom.IElement searchInput = customQueryComponent.Find("[data-commands-search='true']");
            _ = searchInput.GetAttribute("value").Should().Be("hello");
            _ = customQueryComponent.FindAll("[data-command-row]").Should().ContainSingle();
            _ = customQueryComponent.Find("[data-command-row]").GetAttribute("data-command-trigger").Should().Be("hello");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        nav.NavigateTo("/commands?tab=builtin&q=lurk");
        IRenderedComponent<Commands> builtInQueryComponent = harness.Context.Render<Commands>();
        builtInQueryComponent.WaitForAssertion(() =>
        {
            _ = builtInQueryComponent.Find("[data-commands-tab='builtin']").GetAttribute("aria-selected").Should().Be("true");
            _ = builtInQueryComponent.FindAll("[data-builtin-commands-section='true']").Should().ContainSingle();
            _ = builtInQueryComponent.FindAll("[data-builtin-card='bot.lurk']").Should().ContainSingle();
            _ = builtInQueryComponent.FindAll("[data-builtin-card='bot.so']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region CustomCommandsGridFilteringAndActions

    /// <summary>
    /// Verifies two-tab switching, search/group/permission filtering, <c>DataTableGrid</c> + <c>MobileCardTemplate</c>
    /// rendering (aliases, status gates, hidden badge, routine preview/badges, cooldowns), and infinite-scroll page size options.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public async Task Commands_TwoTabsFiltersGridAndMobileCards_RenderAndFilterCorrectly()
    {
        using CommandsTestHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsEdit,
                BuiltInPermissionKeys.UiAuditLogView,
            ]);

        WorkspaceCommandGroup infoGroup = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Info",
        };
        harness.CommandGroupRepository.Groups.Add(infoGroup);

        CustomCommand hello = harness.SeedCommand("hello", "Hello {sender}!", commandGroupId: infoGroup.Id, aliases: ["hi", "hey"], globalCooldown: 5, userCooldown: 10);
        hello.StreamStatusRequirement = StreamStatusRequirement.OnlineOnly;
        hello.IsHiddenFromPublicPortal = true;

        Guid linkedTaskId = Guid.CreateVersion7();
        harness.ActionBlockStore.Tasks.Add(new WorkspaceActionBlockTask
        {
            Id = linkedTaskId,
            WorkspaceId = harness.WorkspaceId,
            Name = "Command: !modonly",
            Blocks = [new SendMessageActionBlock("Mod action"), new DelayActionBlock(500)],
        });
        CustomCommand modOnly = harness.SeedCommand("modonly", "Mod only", aliases: [], globalCooldown: 15, userCooldown: 30);
        modOnly.Metadata.ExtraSettings["actionBlockTaskId"] = linkedTaskId.ToString("D");
        modOnly.StreamStatusRequirement = StreamStatusRequirement.OfflineOnly;
        await harness.PermissionStore.SetGrantAsync(harness.ModeratorGroupId, "command.modonly", PermissionState.Allow, Xunit.TestContext.Current.CancellationToken);

        CustomCommand jsCmd = harness.SeedCommand("heist", string.Empty);
        jsCmd.Metadata.ExtraSettings["scriptPath"] = "scripts/heist.js";

        IRenderedComponent<Commands> component = harness.Context.Render<Commands>();
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-command-row]").Should().HaveCount(3);
            _ = component.FindAll(".sa-datatable-mobile-card").Should().HaveCount(3);
            _ = component.FindAll("[data-datatable-page-size='true'] option").Select(static o => o.TextContent.Trim()).Should().Contain(["10", "25", "50", "100", "All"]);

            AngleSharp.Dom.IElement helloRow = component.Find($"[data-command-row='{hello.Id}']");
            _ = helloRow.TextContent.Should().Contain("!hello");
            _ = helloRow.TextContent.Should().Contain("!hi");
            _ = helloRow.TextContent.Should().Contain("!hey");
            _ = helloRow.TextContent.Should().Contain("Online Only");
            _ = helloRow.TextContent.Should().Contain("Hidden");
            _ = helloRow.TextContent.Should().Contain("Hello {sender}!");
            _ = helloRow.TextContent.Should().Contain("5s / 10s");
            _ = helloRow.QuerySelector($"[data-history-command='{hello.Id}']")?.GetAttribute("href").Should().Be("/audit-log?q=hello");

            AngleSharp.Dom.IElement modRow = component.Find($"[data-command-row='{modOnly.Id}']");
            _ = modRow.TextContent.Should().Contain("Action Blocks: 2 Blocks");
            _ = modRow.TextContent.Should().Contain("Offline Only");

            AngleSharp.Dom.IElement jsRow = component.Find($"[data-command-row='{jsCmd.Id}']");
            _ = jsRow.TextContent.Should().Contain("JS Script");
            _ = jsRow.TextContent.Should().Contain("scripts/heist.js");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Filter by Command Group
        await component.ChangeElementAsync("[data-commands-group-filter='true']", infoGroup.Id.ToString("D"));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-command-row]").Should().ContainSingle();
            _ = component.Find("[data-command-row]").GetAttribute("data-command-trigger").Should().Be("hello");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-commands-group-filter='true']", "all");
        // Filter by Permission Level (Moderator)
        await component.ChangeElementAsync("[data-commands-permission-filter='true']", "Moderator");
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-command-row]").Should().ContainSingle();
            _ = component.Find("[data-command-row]").GetAttribute("data-command-trigger").Should().Be("modonly");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-commands-permission-filter='true']", "all");
        // Filter by Search input
        await component.InvokeAsync(() => component.Find("[data-commands-search='true']").Input("heist"));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-command-row]").Should().ContainSingle();
            _ = component.Find("[data-command-row]").GetAttribute("data-command-trigger").Should().Be("heist");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Switch to Built-In tab and back
        await component.InvokeAsync(() => component.Find("[data-commands-search='true']").Input(string.Empty));
        await component.ClickElementAsync("[data-commands-tab='builtin']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-builtin-commands-section='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-commands-tab='custom']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-custom-commands-section='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies inline enable/disable toggle, duplicate, and delete actions persist via <see cref="ICommandRepository"/>,
    /// publish <see cref="CommandsInvalidatedEvent"/> via <see cref="IEventBus"/>, and record audit entries.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public async Task Commands_ToggleDuplicateDelete_PersistAuditAndPublishInvalidationEvent()
    {
        using CommandsTestHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsToggle,
                BuiltInPermissionKeys.UiCommandsCreate,
                BuiltInPermissionKeys.UiCommandsDelete,
            ]);

        CustomCommand target = harness.SeedCommand("socials", "Follow at example.com");

        List<CommandsInvalidatedEvent> publishedEvents = [];
        TaskCompletionSource toggleEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource duplicateEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource deleteEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = harness.EventBus.Subscribe<CommandsInvalidatedEvent>((evt, ct) =>
        {
            publishedEvents.Add(evt);
            if (publishedEvents.Count == 1)
            {
                _ = toggleEventTcs.TrySetResult();
            }
            else if (publishedEvents.Count == 2)
            {
                _ = duplicateEventTcs.TrySetResult();
            }
            else if (publishedEvents.Count >= 3)
            {
                _ = deleteEventTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        IRenderedComponent<Commands> component = harness.Context.Render<Commands>();
        component.WaitForAssertion(() => _ = component.FindAll($"[data-command-toggle='{target.Id}']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        // 1. Inline Toggle
        await component.ChangeElementAsync($"[data-command-toggle='{target.Id}']", false);
        await toggleEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);
        _ = harness.CommandRepository.Commands.Single(c => c.Id == target.Id).IsEnabled.Should().BeFalse();
        _ = harness.AuditLogService.Entries.Should().ContainSingle(e => e.ActionType == "command.toggled");

        // 2. Duplicate
        await component.ClickElementAsync($"[data-duplicate-command='{target.Id}']");
        await duplicateEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);
        _ = harness.CommandRepository.Commands.Should().HaveCount(2);
        _ = harness.CommandRepository.Commands.Should().Contain(c => c.Trigger == "socials_copy");
        _ = harness.AuditLogService.Entries.Should().Contain(e => e.ActionType == "command.duplicated");

        // 3. Delete with confirmation
        await component.ClickElementAsync($"[data-delete-command='{target.Id}']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-confirm-delete-command-dialog='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);
        await component.ClickElementAsync($"[data-confirm-delete-command='{target.Id}']");
        await deleteEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);

        _ = harness.CommandRepository.Commands.Should().ContainSingle(c => c.Trigger == "socials_copy");
        _ = harness.PermissionTracker.CleanupCalls.Should().ContainSingle(c => c.CandidateTriggers.Contains("socials"));
        _ = harness.AuditLogService.Entries.Should().Contain(e => e.ActionType == "command.deleted");
        _ = publishedEvents.Should().HaveCount(3).And.AllSatisfy(e => e.WorkspaceId.Should().Be(harness.WorkspaceId));
    }

    #endregion

    #region SlideOverEditorDrawerAndThreeTierModes

    /// <summary>
    /// Verifies the slide-over command editor drawer: alias chip add/remove, counter binding (<c>Parameterized</c> + <c>PerGame</c>),
    /// live <c>{tag}</c> AST validation diagnostics, clickable Variable Insert Pill Bar, SMF overrides, and saving.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public async Task Commands_SlideOverDrawer_SupportsAliasesCountersAstValidationPillsAndSave()
    {
        using CommandsTestHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsCreate,
                BuiltInPermissionKeys.UiCommandsEdit,
            ]);

        IRenderedComponent<Commands> component = harness.Context.Render<Commands>();
        component.WaitForAssertion(() => _ = component.FindAll("[data-create-command='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-create-command='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll(".sa-slide-drawer[data-command-editor-drawer='true']").Should().ContainSingle();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-cmd-trigger='true']", "deaths");

        // Add & remove alias chips
        await component.InvokeAsync(() => component.Find("[data-cmd-alias-input='true']").Input("rip, d"));
        await component.ClickElementAsync("[data-cmd-alias-add='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-cmd-alias-chip='rip']").Should().ContainSingle();
            _ = component.FindAll("[data-cmd-alias-chip='d']").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-cmd-alias-remove='d']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-cmd-alias-chip='d']").Should().BeEmpty(), BunitInteractionExtensions.DefaultWaitTimeout);

        // Counter binding: create new counter + Parameterized + PerGame + Mutate designation
        await component.ChangeElementAsync("[data-cmd-counter-select='true']", "__new__");
        await component.InvokeAsync(() => component.Find("[data-cmd-counter-name='true']").Input("deaths"));
        await component.ChangeElementAsync("[data-cmd-counter-behavior='true']", nameof(CounterUsageBehavior.Parameterized));
        await component.ChangeElementAsync("[data-cmd-counter-scope='true']", nameof(CounterScopeMode.PerGame));
        await component.ChangeElementAsync("[data-cmd-counter-mutate-designations='true']", nameof(PlatformUserDesignations.Vip));
        await component.ChangeElementAsync("[data-cmd-counter-mutate-key='true']", "command.deaths.mutate");

        // SMF Overrides + Discord slash + Hidden + Stream status
        await component.ChangeElementAsync($"[data-cmd-smf-group='{harness.ModeratorGroupId}']", nameof(PermissionState.Allow));
        await component.ChangeElementAsync("[data-cmd-stream-status='true']", nameof(StreamStatusRequirement.OnlineOnly));
        await component.ChangeElementAsync("[data-cmd-discord-slash='true']", true);
        await component.ChangeElementAsync("[data-cmd-hidden-public='true']", true);

        // Live AST validation diagnostics: unclosed brace -> error diagnostic; unknown tag -> warning
        await component.InvokeAsync(() => component.Find("[data-cmd-response-template='true']").Input("Deaths: {sender"));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-cmd-template-diagnostics='true'] li").Should().ContainSingle();
            _ = component.Find("[data-cmd-template-diagnostics='true']").TextContent.Should().Contain(nameof(TemplateDiagnosticCode.UnclosedBrace));
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.InvokeAsync(() => component.Find("[data-cmd-response-template='true']").Input("Deaths: {notarealtag}"));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-cmd-template-diagnostics='true'] li").Should().ContainSingle();
            _ = component.Find("[data-cmd-template-diagnostics='true']").TextContent.Should().Contain(nameof(TemplateDiagnosticCode.UnknownTag));
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Fix template and click Variable Insert Pill Bar
        await component.InvokeAsync(() => component.Find("[data-cmd-response-template='true']").Input("Deaths:"));
        await component.ClickElementAsync("[data-insert-pill='{count}']");
        await component.ClickElementAsync("[data-insert-pill='{sender}']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-cmd-response-template='true']").GetAttribute("value").Should().Be("Deaths: {count} {sender}");
            _ = component.FindAll("[data-cmd-template-diagnostics='true']").Should().BeEmpty();
            _ = component.FindAll("[data-cmd-template-valid='true']").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-cmd-save='true']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-command-editor-drawer='true']").Should().BeEmpty(), BunitInteractionExtensions.DefaultWaitTimeout);

        CustomCommand saved = harness.CommandRepository.Commands.Should().ContainSingle(c => c.Trigger == "deaths").Subject;
        _ = JsonSerializer.Deserialize<List<string>>(saved.AliasesJson).Should().Equal("rip");
        _ = saved.BoundCounterName.Should().Be("deaths");
        _ = saved.CounterUsageBehavior.Should().Be(CounterUsageBehavior.Parameterized);
        _ = saved.BoundCounterScopeMode.Should().Be(CounterScopeMode.PerGame);
        _ = saved.Metadata.CounterMutateDesignations.Should().Be(PlatformUserDesignations.Vip);
        _ = saved.Metadata.CounterMutatePermissionKey.Should().Be("command.deaths.mutate");
        _ = saved.StreamStatusRequirement.Should().Be(StreamStatusRequirement.OnlineOnly);
        _ = saved.ExposeAsDiscordSlashCommand.Should().BeTrue();
        _ = saved.IsHiddenFromPublicPortal.Should().BeTrue();
        _ = harness.CounterStore.Counters.Should().ContainSingle(c => c.CounterName == "deaths" && c.ScopeMode == CounterScopeMode.PerGame);
        _ = harness.PermissionStore.GetGrant(harness.ModeratorGroupId, "command.deaths").Should().Be(PermissionState.Allow);
    }

    /// <summary>
    /// Verifies 1-click "Upgrade to Action Blocks" creates a linked <see cref="WorkspaceActionBlockTask"/> and
    /// <c>On Command</c> <see cref="WorkspaceActionBlockProfile"/> via <see cref="IActionBlockStore"/>, stores the
    /// Task ID in <c>CommandMetadata.ExtraSettings["actionBlockTaskId"]</c>, and embeds <see cref="StreamActions.Web.Components.Automation.ActionBlockRoutineEditor"/> inline.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public async Task Commands_UpgradeToActionBlocks_CreatesLinkedTaskAndProfileAndEmbedsRoutineEditor()
    {
        using CommandsTestHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsCreate,
                BuiltInPermissionKeys.UiCommandsEdit,
            ]);

        CustomCommand cmd = harness.SeedCommand("welcome", "Welcome {sender}!");

        IRenderedComponent<Commands> component = harness.Context.Render<Commands>();
        component.WaitForAssertion(() => _ = component.FindAll($"[data-edit-command='{cmd.Id}']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync($"[data-edit-command='{cmd.Id}']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-cmd-upgrade-action-blocks='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-cmd-upgrade-action-blocks='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-cmd-action-blocks-editor='true']").Should().ContainSingle();
            _ = component.FindAll("[data-routine-editor]").Should().ContainSingle();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        WorkspaceActionBlockTask createdTask = harness.ActionBlockStore.Tasks.Should().ContainSingle().Subject;
        _ = createdTask.Name.Should().Be("Command: !welcome");
        _ = createdTask.Blocks.Should().ContainSingle().Which.Should().BeOfType<SendMessageActionBlock>()
            .Which.Message.Should().Be("Welcome {sender}!");

        WorkspaceActionBlockProfile createdProfile = harness.ActionBlockStore.Profiles.Should().ContainSingle().Subject;
        _ = createdProfile.Trigger.TriggerId.Should().Be(BuiltInTriggerIds.ChatCommand);
        _ = createdProfile.Trigger.CommandTrigger.Should().Be("welcome");
        _ = createdProfile.AttachedTaskId.Should().Be(createdTask.Id);

        await component.ClickElementAsync("[data-cmd-save='true']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-command-editor-drawer='true']").Should().BeEmpty(), BunitInteractionExtensions.DefaultWaitTimeout);

        CustomCommand persisted = harness.CommandRepository.Commands.Single(c => c.Id == cmd.Id);
        _ = persisted.Metadata.ExtraSettings.Should().ContainKey("actionBlockTaskId");
        _ = persisted.Metadata.ExtraSettings["actionBlockTaskId"].Should().Be(createdTask.Id.ToString("D"));
    }

    /// <summary>
    /// Verifies ClearScript JS mode gating (<c>feature.scripting.clearscript</c> AND <c>ui.commands.script.edit</c>),
    /// <c>(blocked by root policy)</c> notice when globally denied, script selection, <see cref="StreamActions.Web.Components.Automation.ScriptEditorModal"/>
    /// launch over the drawer, and Escape dismissal behavior.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public async Task Commands_ClearScriptModeAndEscape_EnforcesPolicyGateLaunchesModalAndDismissesDrawer()
    {
        // 1. Blocked by root policy when feature.scripting.clearscript is denied
        using CommandsTestHarness blockedHarness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsCreate,
                BuiltInPermissionKeys.UiCommandsEdit,
                BuiltInPermissionKeys.UiCommandsScriptEdit,
            ]);

        IRenderedComponent<Commands> blockedComponent = blockedHarness.Context.Render<Commands>();
        blockedComponent.WaitForAssertion(() => _ = blockedComponent.FindAll("[data-create-command='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);
        await blockedComponent.ClickElementAsync("[data-create-command='true']");

        blockedComponent.WaitForAssertion(() =>
        {
            _ = blockedComponent.Find("[data-cmd-mode-script='true']").HasAttribute("disabled").Should().BeTrue();
            _ = blockedComponent.Find("[data-cmd-script-blocked='true']").TextContent.Should().Contain("blocked by root policy");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Escape dismisses drawer
        await blockedComponent.InvokeAsync(() => blockedComponent.Find("[data-command-editor-backdrop='true']").KeyDown(new KeyboardEventArgs { Key = "Escape" }));
        blockedComponent.WaitForAssertion(() => _ = blockedComponent.FindAll("[data-command-editor-drawer='true']").Should().BeEmpty(), BunitInteractionExtensions.DefaultWaitTimeout);

        // 2. Allowed when both feature.scripting.clearscript and ui.commands.script.edit are granted
        using CommandsTestHarness allowedHarness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsCreate,
                BuiltInPermissionKeys.UiCommandsEdit,
                BuiltInPermissionKeys.UiCommandsScriptEdit,
                BuiltInPermissionKeys.FeatureScriptingClearScript,
            ]);

        IRenderedComponent<Commands> allowedComponent = allowedHarness.Context.Render<Commands>();
        allowedComponent.WaitForAssertion(() => _ = allowedComponent.FindAll("[data-create-command='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);
        await allowedComponent.ClickElementAsync("[data-create-command='true']");
        await allowedComponent.ChangeElementAsync("[data-cmd-trigger='true']", "heist");

        await allowedComponent.ClickElementAsync("[data-cmd-mode-script='true']");
        allowedComponent.WaitForAssertion(() => _ = allowedComponent.FindAll("[data-cmd-edit-script='true']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        await allowedComponent.ClickElementAsync("[data-cmd-edit-script='true']");
        allowedComponent.WaitForAssertion(() =>
        {
            _ = allowedComponent.FindAll("[data-script-editor-modal='true']").Should().ContainSingle();
            _ = allowedComponent.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await allowedComponent.ChangeElementAsync("[data-script-path-input='true']", "scripts/commands/heist.js");
        await allowedComponent.InvokeAsync(() => allowedComponent.Find("[data-script-code-editor='true']").Input("$.say('Heist!');"));
        await allowedComponent.ClickElementAsync("[data-script-modal-save='true']");

        allowedComponent.WaitForAssertion(() =>
        {
            _ = allowedComponent.FindAll("[data-script-editor-modal='true']").Should().BeEmpty();
            _ = allowedComponent.Find("[data-cmd-script-select='true']").GetAttribute("value").Should().Be("scripts/commands/heist.js");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await allowedComponent.ClickElementAsync("[data-cmd-save='true']");
        allowedComponent.WaitForAssertion(() => _ = allowedComponent.FindAll("[data-command-editor-drawer='true']").Should().BeEmpty(), BunitInteractionExtensions.DefaultWaitTimeout);

        CustomCommand saved = allowedHarness.CommandRepository.Commands.Should().ContainSingle(c => c.Trigger == "heist").Subject;
        _ = saved.Metadata.ExtraSettings["scriptPath"].Should().Be("scripts/commands/heist.js");
    }

    #endregion

    #region BuiltInCommandsTab

    /// <summary>
    /// Verifies Tab 2 (Built-In Commands): category/plugin grouping, <c>!bot &lt;subcommand&gt;</c> + top-level <c>!shortcut</c>
    /// toggle via <see cref="IBuiltInCommandRegistry"/>, and inline localized <c>{tag}</c> response template + cooldown overrides.
    /// </summary>
    [Fact]
    [Trait("Member", "Commands")]
    public async Task Commands_BuiltInTab_TogglesTopLevelShortcutAndSavesLocalizedTemplateOverride()
    {
        using CommandsTestHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiCommandsView,
                BuiltInPermissionKeys.UiCommandsBuiltinEdit,
            ]);

        TaskCompletionSource toggleInvalidatedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saveInvalidatedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int invalidatedCount = 0;

        IRenderedComponent<Commands> component = harness.Context.Render<Commands>();
        using IDisposable sub = harness.EventBus.Subscribe<CommandsInvalidatedEvent>((evt, ct) =>
        {
            int count = Interlocked.Increment(ref invalidatedCount);
            if (count == 1)
            {
                _ = toggleInvalidatedTcs.TrySetResult();
            }
            else if (count >= 2)
            {
                _ = saveInvalidatedTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        component.WaitForAssertion(() => _ = component.FindAll("[data-commands-tab='builtin']").Should().ContainSingle(), BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-commands-tab='builtin']");
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-builtin-commands-section='true']").Should().ContainSingle();
            _ = component.FindAll("[data-builtin-category-group='Core']").Should().ContainSingle();
            _ = component.Find("[data-builtin-subcommand='bot.lurk']").TextContent.Should().Contain("!bot lurk");
            _ = component.Find("[data-builtin-template-input='bot.lurk']").GetAttribute("value").Should().Be("{sender} is now lurking!");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        int builtInCount = harness.BuiltInRegistry.GetAll().Count;

        // Toggle top-level !shortcut switch via IBuiltInCommandRegistry and wait for async reload continuation
        int toggleReloadTarget = harness.Localizer.ResponseTemplateReadCount + builtInCount;
        Task toggleReloadTask = harness.Localizer.WaitForResponseTemplateReadCountAsync(toggleReloadTarget);
        await component.ChangeElementAsync("[data-builtin-shortcut-toggle='bot.lurk']", false);
        await Task.WhenAll(toggleInvalidatedTcs.Task, toggleReloadTask)
            .WaitAsync(BunitInteractionExtensions.DefaultWaitTimeout, Xunit.TestContext.Current.CancellationToken);
        await component.InvokeAsync(static () => Task.CompletedTask);
        bool isAliasEnabled = await harness.BuiltInRegistry.IsTopLevelAliasEnabledAsync(harness.WorkspaceId, "bot.lurk", Xunit.TestContext.Current.CancellationToken);
        _ = isAliasEnabled.Should().BeFalse();

        // Customize cooldown + localized {tag} template inline and save
        int saveReloadTarget = harness.Localizer.ResponseTemplateReadCount + builtInCount;
        Task saveReloadTask = harness.Localizer.WaitForResponseTemplateReadCountAsync(saveReloadTarget);
        await component.ChangeElementAsync("[data-builtin-global-cooldown='bot.lurk']", "12");
        await component.ChangeElementAsync("[data-builtin-user-cooldown='bot.lurk']", "30");
        await component.InvokeAsync(() => component.Find("[data-builtin-template-input='bot.lurk']").Input("{sender} faded into the shadows!"));
        await component.ClickElementAsync("[data-builtin-save='bot.lurk']");
        await Task.WhenAll(saveInvalidatedTcs.Task, saveReloadTask)
            .WaitAsync(BunitInteractionExtensions.DefaultWaitTimeout, Xunit.TestContext.Current.CancellationToken);
        await component.InvokeAsync(static () => Task.CompletedTask);
        _ = Volatile.Read(ref invalidatedCount).Should().Be(2);

        string? overriddenTemplate = await harness.Localizer.GetResponseTemplateAsync(harness.WorkspaceId, "core", "lurkStarted", cancellationToken: Xunit.TestContext.Current.CancellationToken);
        _ = overriddenTemplate.Should().Be("{sender} faded into the shadows!");
        string? savedGlobalCd = await harness.KeyValueStore.GetStringAsync(harness.WorkspaceId, BuiltInCommandRegistry.KeyValueTable, "builtin_cooldowns", "bot.lurk.global", ct: Xunit.TestContext.Current.CancellationToken);
        _ = savedGlobalCd.Should().Be("12");

        // Reset template removes override and restores default
        await component.ClickElementAsync("[data-builtin-reset-template='bot.lurk']");
        string? restoredTemplate = await harness.Localizer.GetResponseTemplateAsync(harness.WorkspaceId, "core", "lurkStarted", cancellationToken: Xunit.TestContext.Current.CancellationToken);
        _ = restoredTemplate.Should().Be("{sender} is now lurking!");
    }

    #endregion

    #region TestHarness

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Commands"/>.
    /// </summary>
    private sealed class CommandsTestHarness : IDisposable
    {
        /// <summary>Gets the bUnit context.</summary>
        public BunitContext Context { get; } = new();

        /// <summary>Gets the active workspace identifier.</summary>
        public Guid WorkspaceId { get; } = Guid.CreateVersion7();

        /// <summary>Gets the built-in Moderator group identifier.</summary>
        public Guid ModeratorGroupId { get; }

        /// <summary>Gets the in-memory command repository.</summary>
        public InMemoryCommandRepository CommandRepository { get; } = new();

        /// <summary>Gets the in-memory command group repository.</summary>
        public InMemoryCommandGroupRepository CommandGroupRepository { get; } = new();

        /// <summary>Gets the in-memory counter store.</summary>
        public InMemoryCounterStore CounterStore { get; } = new();

        /// <summary>Gets the in-memory Action Block store.</summary>
        public InMemoryActionBlockStore ActionBlockStore { get; } = new();

        /// <summary>Gets the in-memory script store.</summary>
        public InMemoryWorkspaceScriptStore ScriptStore { get; } = new();

        /// <summary>Gets the in-memory permission store.</summary>
        public InMemoryPermissionStore PermissionStore { get; } = new();

        /// <summary>Gets the tracking permission tracker.</summary>
        public TrackingPermissionTracker PermissionTracker { get; } = new();

        /// <summary>Gets the in-memory workspace key-value store.</summary>
        public InMemoryWorkspaceKeyValueStore KeyValueStore { get; } = new();

        /// <summary>Gets the in-memory localizer.</summary>
        public InMemoryStreamActionsLocalizer Localizer { get; } = new();

        /// <summary>Gets the built-in command registry.</summary>
        public BuiltInCommandRegistry BuiltInRegistry { get; }

        /// <summary>Gets the in-memory event bus.</summary>
        public InMemoryEventBus EventBus { get; } = new(NullLogger<InMemoryEventBus>.Instance);

        /// <summary>Gets the recording audit log service.</summary>
        public RecordingAuditLogService AuditLogService { get; } = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="CommandsTestHarness"/> class.
        /// </summary>
        public CommandsTestHarness(IReadOnlyCollection<string> grantedPermissions, bool isRoot = false)
        {
            Workspace workspace = new()
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.CreateVersion7(),
                Name = "Commands Channel",
                Slug = "commands-channel",
                PrimaryPlatformId = "twitch",
                TimeZoneId = "UTC",
            };
            AccessibleWorkspace accessible = new(workspace, true, [], WorkspaceSessionAuthStatus.Ready);

            PanelUser user = new()
            {
                Id = workspace.OwnerUserId,
                DisplayName = "Streamer",
                IsRoot = isRoot,
                IsGlobalAdmin = isRoot,
            };
            ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, mfaVerified: true);

            PermissionGroup everyone = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = this.WorkspaceId,
                Name = "Everyone",
                MappedPlatformDesignation = "everyone",
            };
            PermissionGroup moderator = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = this.WorkspaceId,
                Name = "Moderator",
                MappedPlatformDesignation = "moderator",
            };
            this.ModeratorGroupId = moderator.Id;
            this.PermissionStore.Groups.AddRange([everyone, moderator]);

            this.BuiltInRegistry = new BuiltInCommandRegistry(
                [
                    new LurkCommandHandler(),
                    new ShoutoutCommandHandler(),
                    new UnlurkCommandHandler(),
                ],
                this.KeyValueStore,
                this.Localizer);

            _ = this.Context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(accessible));
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(grantedPermissions));
            _ = this.Context.Services.AddSingleton<IPermissionStore>(this.PermissionStore);
            _ = this.Context.Services.AddSingleton<IPermissionRegistry>(new PermissionRegistry());
            _ = this.Context.Services.AddSingleton<ICommandRepository>(this.CommandRepository);
            _ = this.Context.Services.AddSingleton<ICommandGroupRepository>(this.CommandGroupRepository);
            _ = this.Context.Services.AddSingleton<ICounterStore>(this.CounterStore);
            _ = this.Context.Services.AddSingleton<IActionBlockStore>(this.ActionBlockStore);
            _ = this.Context.Services.AddSingleton<IWorkspaceScriptStore>(this.ScriptStore);
            _ = this.Context.Services.AddSingleton<IWorkspaceCommandPermissionTracker>(this.PermissionTracker);
            _ = this.Context.Services.AddSingleton<IWorkspaceKeyValueStore>(this.KeyValueStore);
            _ = this.Context.Services.AddSingleton<IStreamActionsLocalizer>(this.Localizer);
            _ = this.Context.Services.AddSingleton<IBuiltInCommandRegistry>(this.BuiltInRegistry);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<IAuditLogService>(this.AuditLogService);
            _ = this.Context.Services.AddSingleton<ITagRegistry>(CoreTagRegistryFactory.CreateDefaultRegistry());
            _ = this.Context.Services.AddSingleton<IActionBlockCatalog>(new ActionBlockCatalog(
                CoreActionBlockCatalogFactory.CreateDefaultActions(),
                CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
                [new CoreActionBlockPredicateProvider()]));
        }

        /// <summary>
        /// Seeds a custom command into <see cref="CommandRepository"/>.
        /// </summary>
        public CustomCommand SeedCommand(
            string trigger,
            string responseText,
            Guid? commandGroupId = null,
            IReadOnlyList<string>? aliases = null,
            int globalCooldown = 0,
            int userCooldown = 0)
        {
            CustomCommand cmd = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = this.WorkspaceId,
                CommandGroupId = commandGroupId,
                Trigger = trigger,
                AliasesJson = aliases is { Count: > 0 } ? JsonSerializer.Serialize(aliases) : "[]",
                GlobalCooldownSeconds = globalCooldown,
                UserCooldownSeconds = userCooldown,
                RoutineJson = CommandRoutine.FromPlainText(responseText).ToJson(),
                IsEnabled = true,
            };
            this.CommandRepository.Commands.Add(cmd);
            return cmd;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.EventBus.Dispose();
            this.Context.Dispose();
        }
    }

    /// <summary>Stub authentication state provider.</summary>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc/>
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>Stub workspace session context.</summary>
    private sealed class StubWorkspaceSessionContext(AccessibleWorkspace active) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => active.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => active;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [active];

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

    /// <summary>Stub permission service checking an allowlist.</summary>
    private sealed class StubPermissionService(IReadOnlyCollection<string> granted) : IPermissionService
    {
        /// <summary>Granted keys.</summary>
        private readonly HashSet<string> _granted = new(granted, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._granted.Contains(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._granted.Contains(permissionKey));

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>In-memory custom command repository.</summary>
    private sealed class InMemoryCommandRepository : ICommandRepository
    {
        /// <summary>Stored commands.</summary>
        public List<CustomCommand> Commands { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>([.. this.Commands.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Commands.FirstOrDefault(c => c.WorkspaceId == workspaceId && string.Equals(c.Trigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default)
        {
            _ = this.Commands.RemoveAll(c => c.Id == command.Id);
            this.Commands.Add(command);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken = default)
        {
            _ = this.Commands.RemoveAll(c => c.WorkspaceId == workspaceId && c.Id == commandId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>In-memory command group repository.</summary>
    private sealed class InMemoryCommandGroupRepository : ICommandGroupRepository
    {
        /// <summary>Stored command groups.</summary>
        public List<WorkspaceCommandGroup> Groups { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCommandGroup>> GetGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCommandGroup>>([.. this.Groups.Where(g => g.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup?> GetByIdAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Groups.FirstOrDefault(g => g.WorkspaceId == workspaceId && g.Id == groupId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup> UpsertAsync(WorkspaceCommandGroup group, CancellationToken cancellationToken = default)
        {
            _ = this.Groups.RemoveAll(g => g.Id == group.Id);
            this.Groups.Add(group);
            return ValueTask.FromResult(group);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default)
        {
            _ = this.Groups.RemoveAll(g => g.WorkspaceId == workspaceId && g.Id == groupId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>In-memory counter store.</summary>
    private sealed class InMemoryCounterStore : ICounterStore
    {
        /// <summary>Stored counters.</summary>
        public List<WorkspaceCounterInfo> Counters { get; } = [];

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Counters.FirstOrDefault(c =>
                c.WorkspaceId == workspaceId
                && string.Equals(c.CounterName, counterName, StringComparison.OrdinalIgnoreCase)
                && c.ScopeMode == scopeMode
                && string.Equals(c.GameCategory, gameCategory, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([.. this.Counters.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            WorkspaceCounterInfo? existing = this.Counters.FirstOrDefault(c => c.WorkspaceId == workspaceId && string.Equals(c.CounterName, counterName, StringComparison.OrdinalIgnoreCase) && c.ScopeMode == scopeMode);
            long next = (existing?.CurrentValue ?? 0L) + delta;
            return this.SetAsync(workspaceId, counterName, next, scopeMode, gameCategory, cancellationToken);
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            _ = this.Counters.RemoveAll(c => c.WorkspaceId == workspaceId && string.Equals(c.CounterName, counterName, StringComparison.OrdinalIgnoreCase) && c.ScopeMode == scopeMode);
            WorkspaceCounterInfo updated = new(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, value, DateTimeOffset.UtcNow);
            this.Counters.Add(updated);
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Counters.RemoveAll(c => c.WorkspaceId == workspaceId && string.Equals(c.CounterName, counterName, StringComparison.OrdinalIgnoreCase) && c.ScopeMode == scopeMode) > 0);
    }

    /// <summary>In-memory Action Block store.</summary>
    private sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        /// <summary>Stored tasks.</summary>
        public List<WorkspaceActionBlockTask> Tasks { get; } = [];

        /// <summary>Stored profiles.</summary>
        public List<WorkspaceActionBlockProfile> Profiles { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this.Tasks.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.FirstOrDefault(t => t.WorkspaceId == workspaceId && t.Id == taskId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.FirstOrDefault(t => t.WorkspaceId == workspaceId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            _ = this.Tasks.RemoveAll(t => t.Id == task.Id);
            this.Tasks.Add(task);
            return ValueTask.FromResult(task);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.RemoveAll(t => t.WorkspaceId == workspaceId && t.Id == taskId) > 0);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this.Profiles.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this.Profiles]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == profileId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            _ = this.Profiles.RemoveAll(p => p.Id == profile.Id);
            this.Profiles.Add(profile);
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            WorkspaceActionBlockProfile? found = this.Profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == profileId);
            if (found is null)
            {
                return ValueTask.FromResult(false);
            }

            found.IsEnabled = isEnabled;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.RemoveAll(p => p.WorkspaceId == workspaceId && p.Id == profileId) > 0);
    }

    /// <summary>In-memory script store.</summary>
    private sealed class InMemoryWorkspaceScriptStore : IWorkspaceScriptStore
    {
        /// <summary>Stored scripts.</summary>
        public List<WorkspaceScript> Scripts { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetScriptsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([.. this.Scripts.Where(s => s.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetPermanentlyLoadedScriptsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([.. this.Scripts.Where(static s => s.IsEnabled && s.IsPermanentlyLoaded)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByIdAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Scripts.FirstOrDefault(s => s.WorkspaceId == workspaceId && s.Id == scriptId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByPathAsync(Guid workspaceId, string path, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Scripts.FirstOrDefault(s => s.WorkspaceId == workspaceId && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript> UpsertAsync(WorkspaceScript script, CancellationToken cancellationToken = default)
        {
            _ = this.Scripts.RemoveAll(s => s.Id == script.Id);
            this.Scripts.Add(script);
            return ValueTask.FromResult(script);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Scripts.RemoveAll(s => s.WorkspaceId == workspaceId && s.Id == scriptId) > 0);
    }

    /// <summary>In-memory permission store.</summary>
    private sealed class InMemoryPermissionStore : IPermissionStore
    {
        /// <summary>Stored groups.</summary>
        public List<PermissionGroup> Groups { get; } = [];

        /// <summary>Stored grants keyed by group identifier and permission key.</summary>
        private readonly Dictionary<Guid, Dictionary<string, PermissionState>> _grants = [];

        /// <summary>Reads a grant for assertion.</summary>
        public PermissionState GetGrant(Guid groupId, string permissionKey) =>
            this._grants.TryGetValue(groupId, out Dictionary<string, PermissionState>? groupMap)
            && groupMap.TryGetValue(permissionKey, out PermissionState state)
                ? state
                : PermissionState.Inherit;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this.Groups.Where(g => g.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>(
                this._grants.TryGetValue(groupId, out Dictionary<string, PermissionState>? groupMap)
                    ? [.. groupMap.Select(kv => new PermissionGrant { Id = Guid.CreateVersion7(), GroupId = groupId, PermissionKey = kv.Key, State = kv.Value })]
                    : []);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default)
        {
            _ = this.Groups.RemoveAll(g => g.Id == group.Id);
            this.Groups.Add(group);
            return ValueTask.FromResult(group);
        }

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default)
        {
            _ = this.Groups.RemoveAll(g => g.Id == groupId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default)
        {
            if (!this._grants.TryGetValue(groupId, out Dictionary<string, PermissionState>? groupMap))
            {
                groupMap = new Dictionary<string, PermissionState>(StringComparer.OrdinalIgnoreCase);
                this._grants[groupId] = groupMap;
            }

            groupMap[permissionKey] = state;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default)
        {
            if (!this._grants.TryGetValue(groupId, out Dictionary<string, PermissionState>? groupMap))
            {
                groupMap = new Dictionary<string, PermissionState>(StringComparer.OrdinalIgnoreCase);
                this._grants[groupId] = groupMap;
            }

            foreach (KeyValuePair<string, PermissionState> kv in grants)
            {
                groupMap[kv.Key] = kv.Value;
            }

            return ValueTask.CompletedTask;
        }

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

    /// <summary>Tracking permission tracker.</summary>
    private sealed class TrackingPermissionTracker : IWorkspaceCommandPermissionTracker
    {
        /// <summary>Cleanup calls.</summary>
        public List<(Guid WorkspaceId, IReadOnlyList<string> CandidateTriggers)> CleanupCalls { get; } = [];

        /// <inheritdoc/>
        public ValueTask SyncScriptCommandPermissionsAsync(Guid workspaceId, IEnumerable<string> previousTriggers, IEnumerable<ScriptCommandRegistration> currentRegistrations, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> CleanupOrphanedCommandPermissionsAsync(Guid workspaceId, IEnumerable<string> candidateTriggers, CancellationToken cancellationToken = default)
        {
            List<string> list = [.. candidateTriggers];
            this.CleanupCalls.Add((workspaceId, list));
            return ValueTask.FromResult<IReadOnlyList<string>>(list);
        }
    }

    /// <summary>In-memory key-value store.</summary>
    private sealed class InMemoryWorkspaceKeyValueStore : IWorkspaceKeyValueStore
    {
        /// <summary>Stored values.</summary>
        private readonly ConcurrentDictionary<(Guid, string, string, string), string> _values = new();

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this._values.TryGetValue((workspaceId, table, section, variable), out string? val) ? val : defaultValue);

        /// <inheritdoc/>
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
            ValueTask.FromResult(this._values.TryGetValue((workspaceId, table, section, variable), out string? val) && bool.TryParse(val, out bool b) ? b : defaultValue);

        /// <inheritdoc/>
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(this._values.TryGetValue((workspaceId, table, section, variable), out string? val) && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : defaultValue);

        /// <inheritdoc/>
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0L, CancellationToken ct = default) =>
            ValueTask.FromResult(this._values.TryGetValue((workspaceId, table, section, variable), out string? val) && long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l) ? l : defaultValue);

        /// <inheritdoc/>
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0f, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0d, CancellationToken ct = default) =>
            ValueTask.FromResult(defaultValue);

        /// <inheritdoc/>
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            this._values[(workspaceId, table, section, variable)] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1L, CancellationToken ct = default) =>
            ValueTask.FromResult(delta);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
            ValueTask.FromResult(this._values.TryRemove((workspaceId, table, section, variable), out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._values.Keys.Where(k => k.Item1 == workspaceId && k.Item2 == table && k.Item3 == section).Select(static k => k.Item4)]);
    }

    /// <summary>In-memory localizer supporting workspace overrides for built-in response templates.</summary>
    private sealed class InMemoryStreamActionsLocalizer : IStreamActionsLocalizer
    {
        /// <summary>Default response templates.</summary>
        private readonly Dictionary<(string Module, string Key), string> _defaults = new()
        {
            [("core", "responses.lurkStarted")] = "{sender} is now lurking!",
            [("core", "responses.lurkEnded")] = "Welcome back {sender}!",
            [("core", "responses.shoutoutUsage")] = "{sender}, usage: !so <streamer>",
            [("moderation", "responses.permitGranted")] = "{sender}, {1} is permitted.",
        };

        /// <summary>Workspace overrides.</summary>
        private readonly Dictionary<(Guid WorkspaceId, string Module, string Key), string> _overrides = [];

        /// <summary>Lock synchronizing access to <see cref="_readWaiters"/>.</summary>
        private readonly Lock _waiterLock = new();

        /// <summary>Pending waiters keyed by cumulative <see cref="GetResponseTemplateAsync"/> call count.</summary>
        private readonly List<(int TargetCount, TaskCompletionSource Completion)> _readWaiters = [];

        /// <summary>Cumulative number of calls to <see cref="GetResponseTemplateAsync"/>.</summary>
        private int _responseTemplateReadCount;

        /// <summary>
        /// Gets the cumulative number of calls to <see cref="GetResponseTemplateAsync"/>.
        /// </summary>
        public int ResponseTemplateReadCount => Volatile.Read(ref this._responseTemplateReadCount);

        /// <summary>
        /// Returns a task that completes once <see cref="ResponseTemplateReadCount"/> reaches at least <paramref name="targetCount"/>.
        /// </summary>
        /// <param name="targetCount">The minimum cumulative call count required.</param>
        /// <returns>A task representing the wait for the target read count.</returns>
        public Task WaitForResponseTemplateReadCountAsync(int targetCount)
        {
            if (Volatile.Read(ref this._responseTemplateReadCount) >= targetCount)
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this._waiterLock)
            {
                if (Volatile.Read(ref this._responseTemplateReadCount) >= targetCount)
                {
                    return Task.CompletedTask;
                }

                this._readWaiters.Add((targetCount, tcs));
            }

            return tcs.Task;
        }

        /// <inheritdoc/>
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc/>
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc/>
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            this.GetResponseTemplateAsync(workspaceId, module, key, cultureOverride, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(key);

        /// <inheritdoc/>
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default)
        {
            string prefixed = key.StartsWith("responses.", StringComparison.OrdinalIgnoreCase) ? key : $"responses.{key}";
            string? result = this._overrides.TryGetValue((workspaceId, module, prefixed), out string? over)
                ? over
                : this._defaults.TryGetValue((module, prefixed), out string? def) ? def : null;
            int count = Interlocked.Increment(ref this._responseTemplateReadCount);
            this.NotifyReadWaiters(count);
            return ValueTask.FromResult(result);
        }

        /// <summary>
        /// Completes pending waiters whose target count is satisfied by <paramref name="count"/>.
        /// </summary>
        /// <param name="count">The latest cumulative read count.</param>
        private void NotifyReadWaiters(int count)
        {
            List<TaskCompletionSource>? completed = null;
            lock (this._waiterLock)
            {
                for (int i = this._readWaiters.Count - 1; i >= 0; i--)
                {
                    if (count >= this._readWaiters[i].TargetCount)
                    {
                        completed ??= [];
                        completed.Add(this._readWaiters[i].Completion);
                        this._readWaiters.RemoveAt(i);
                    }
                }
            }

            if (completed is not null)
            {
                foreach (TaskCompletionSource tcs in completed)
                {
                    _ = tcs.TrySetResult();
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>(
            [
                new("bot.lurk", ["lurk"], "Marks the viewer as lurking.", "core"),
                new("bot.so", ["so", "shoutout"], "Shouts out a streamer.", "core"),
                new("bot.permit", ["permit"], "Permits a viewer to post links.", "moderation"),
            ]);

        /// <inheritdoc/>
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default)
        {
            this._overrides[(workspaceId, module, key)] = value;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._overrides.Remove((workspaceId, module, key)));

        /// <inheritdoc/>
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc/>
        public void ReloadCatalogs() { }
    }

    /// <summary>Recording audit log service.</summary>
    private sealed class RecordingAuditLogService : IAuditLogService
    {
        /// <summary>Recorded audit entries.</summary>
        public List<WorkspaceAuditLog> Entries { get; } = [];

        /// <inheritdoc/>
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this.Entries.Where(e => e.WorkspaceId == workspaceId).Take(count)]);
    }

    #endregion
}
