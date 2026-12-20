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
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Scripting;
using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Automation;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Security;
using System.Security.Claims;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit component and page tests for <see cref="ActionBlockConditionEditor"/>, <see cref="ScriptEditorModal"/>,
/// <see cref="ScriptsEditor"/>, <see cref="ActionBlockRoutineEditor"/>, <see cref="ActionBlocksEditor"/>,
/// and <see cref="TaskManager"/>.
/// </summary>
public sealed class ActionBlocksScriptsTaskManagerTests
{
    #region ActionBlockConditionEditor

    /// <summary>
    /// Verifies that <see cref="ActionBlockConditionEditor"/> supports structured clause editing with all 12 operators,
    /// predicate suggestions, indent levels 0..4, and live freeform validation diagnostics with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "ActionBlockConditionEditor")]
    public async Task ActionBlockConditionEditor_DualMode_SupportsAllOperatorsAndFreeformValidation()
    {
        using BunitContext context = new();
        _ = context.Services.AddSingleton<ITagRegistry>(CoreTagRegistryFactory.CreateDefaultRegistry());

        ActionBlockConditionGroup? latest = new([]);
        IReadOnlyList<ActionBlockPredicateDescriptor> predicates =
        [
            new("Stream.IsOnline", "Stream Is Online", ["Core", "Stream"], ActionInputKind.Boolean, "True when live"),
        ];

        IRenderedComponent<ActionBlockConditionEditor> component = context.Render<ActionBlockConditionEditor>(parameters => parameters
            .Add(p => p.Value, latest)
            .Add(p => p.ValueChanged, updated => latest = updated)
            .Add(p => p.Predicates, predicates));

        _ = component.FindAll("[style]").Should().BeEmpty();

        await component.ClickElementAsync("[data-condition-add-clause='true']");
        _ = latest.Should().NotBeNull();
        _ = latest.Clauses.Should().ContainSingle();

        IReadOnlyList<AngleSharp.Dom.IElement> operatorOptions = component.FindAll("[data-condition-operator='0'] option");
        _ = operatorOptions.Should().HaveCount(12);

        await component.ChangeElementAsync("[data-condition-predicate-select='0']", "Stream.IsOnline");
        await component.ChangeElementAsync("[data-condition-operator='0']", nameof(ActionBlockComparisonOperator.MatchesRegex));
        await component.ChangeElementAsync("[data-condition-combinator='0']", nameof(ActionBlockLogicalCombinator.Or));
        await component.ChangeElementAsync("[data-condition-indent='0']", "3");

        _ = latest.Clauses[0].LeftExpression.Should().Be("Stream.IsOnline");
        _ = latest.Clauses[0].Operator.Should().Be(ActionBlockComparisonOperator.MatchesRegex);
        _ = latest.Clauses[0].CombinatorWithNext.Should().Be(ActionBlockLogicalCombinator.Or);
        _ = latest.Clauses[0].IndentLevel.Should().Be(3);

        // Switch to Freeform mode -> empty expression shows live validation diagnostic.
        await component.ClickElementAsync("[data-condition-mode-freeform='true']");
        _ = component.FindAll("[data-condition-diagnostics='true']").Should().ContainSingle();

        await component.InvokeAsync(() => component.Find("[data-condition-freeform-input='true']").Input("Stream.IsOnline == true"));
        _ = component.FindAll("[data-condition-diagnostics='true']").Should().BeEmpty();
        _ = component.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region ScriptsEditorAndModal

    /// <summary>
    /// Verifies that <see cref="ScriptsEditor"/> and <see cref="ScriptEditorModal"/> manage VFS scripts, sync command
    /// permissions, gate persistent resident loading on <c>feature.scripting.clearscript.persistent</c>, and dismiss on Escape.
    /// </summary>
    [Fact]
    [Trait("Member", "ScriptsEditor")]
    public async Task ScriptsEditor_CreateEditToggleDeleteAndPersistentPolicyGate_WorkEndToEnd()
    {
        using TestAutomationHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiScriptsView,
                BuiltInPermissionKeys.UiCommandsScriptEdit,
                BuiltInPermissionKeys.FeatureScriptingClearScript,
            ]);

        IRenderedComponent<ScriptsEditor> component = harness.Context.Render<ScriptsEditor>();
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.Find("[data-create-script='true']").Should().NotBeNull();
            _ = component.Find("[data-scripts-persistent-blocked-notice='true']").TextContent.Should().Contain("blocked by root policy");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Open Create modal and verify textarea baseline + progressive hook + persistent policy block.
        await component.ClickElementAsync("[data-create-script='true']");
        AngleSharp.Dom.IElement textarea = component.Find("textarea.sa-code-textarea[data-script-code-editor='true'][data-progressive-monaco='true']");
        _ = textarea.Should().NotBeNull();
        _ = component.Find("[data-script-persistent-toggle='true']").HasAttribute("disabled").Should().BeTrue();
        _ = component.Find("[data-script-persistent-blocked='true']").TextContent.Should().Contain("blocked by root policy");

        await component.ChangeElementAsync("[data-script-path-input='true']", "scripts/heist.js");
        await component.InvokeAsync(() => component.Find("[data-script-code-editor='true']").Input("$.say('heist');"));
        await component.ClickElementAsync("[data-add-script-command='true']");
        await component.ChangeElementAsync("[data-script-command-trigger='0']", "!heist");
        await component.ChangeElementAsync("[data-script-command-global-cooldown='0']", "30");
        await component.ClickElementAsync("[data-script-modal-save='true']");

        _ = harness.ScriptStore.Scripts.Should().ContainSingle(static s => s.Path == "scripts/heist.js");
        Guid scriptId = harness.ScriptStore.Scripts[0].Id;
        _ = harness.PermissionTracker.SyncCalls.Should().ContainSingle();
        _ = harness.PermissionTracker.SyncCalls[0].CurrentRegistrations.Should().ContainSingle(static c => c.Trigger == "!heist");

        // Escape dismisses modal when opened for edit.
        await component.ClickElementAsync($"[data-edit-script='{scriptId}']");
        _ = component.FindAll("[data-script-editor-modal='true']").Should().ContainSingle();
        await component.InvokeAsync(() => component.Find("[data-script-editor-modal='true']").KeyDown(new KeyboardEventArgs { Key = "Escape" }));
        _ = component.FindAll("[data-script-editor-modal='true']").Should().BeEmpty();

        // Toggle disabled and delete with confirmation.
        await component.ClickElementAsync($"[data-toggle-script='{scriptId}']");
        _ = harness.ScriptStore.Scripts.Single().IsEnabled.Should().BeFalse();

        await component.ClickElementAsync($"[data-delete-script='{scriptId}']");
        _ = component.Find("[data-confirm-delete-script-dialog='true']").Should().NotBeNull();
        await component.ClickElementAsync($"[data-confirm-delete-script='{scriptId}']");
        _ = harness.ScriptStore.Scripts.Should().BeEmpty();
        _ = harness.PermissionTracker.CleanupCalls.Should().ContainSingle();
    }

    #endregion

    #region ActionBlocksEditorAndRoutineEditor

    /// <summary>
    /// Verifies that <see cref="ActionBlocksEditor"/> and <see cref="ActionBlockRoutineEditor"/> support bidirectional
    /// Profile/Task creation, schedule timezone preview + offline schedule gate, Action Picker tree/sheet,
    /// SendMessage template diagnostics, RunJs inline modal, and Test / Run Now dry-run traces.
    /// </summary>
    [Fact]
    [Trait("Member", "ActionBlocksEditor")]
    public async Task ActionBlocksEditor_BidirectionalBindingSchedulesPickerAndDryRun_WorksEndToEnd()
    {
        using TestAutomationHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiActionBlocksView,
                BuiltInPermissionKeys.UiActionBlocksManage,
                BuiltInPermissionKeys.UiCommandsScriptEdit,
                BuiltInPermissionKeys.FeatureScriptingClearScript,
                BuiltInPermissionKeys.FeatureScriptingClearScriptPersistent,
            ]);

        WorkspaceScript existingScript = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = harness.WorkspaceId,
            Path = "scripts/helper.js",
            Code = "$.say('hi');",
        };
        _ = await harness.ScriptStore.UpsertAsync(existingScript, Xunit.TestContext.Current.CancellationToken);

        IRenderedComponent<ActionBlocksEditor> component = harness.Context.Render<ActionBlocksEditor>();
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.Find("[data-create-profile='true']").Should().NotBeNull();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Create a scheduled Profile -> verify Cron validation, timezone preview, and offline-schedule root block notice.
        await component.ClickElementAsync("[data-create-profile='true']");
        await component.ChangeElementAsync("[data-profile-name='true']", "Friday Alert");
        await component.ChangeElementAsync("[data-profile-trigger='true']", BuiltInTriggerIds.TimerOrCron);
        _ = component.Find("[data-offline-schedule-blocked='true']").TextContent.Should().Contain("blocked by root policy");

        await component.ChangeElementAsync("[data-profile-schedule-mode='true']", nameof(ProfileTriggerScheduleMode.Cron));
        await component.InvokeAsync(() => component.Find("[data-profile-cron-expression='true']").Input("bad-cron"));
        _ = component.Find("[data-cron-validation='error']").Should().NotBeNull();

        await component.InvokeAsync(() => component.Find("[data-profile-cron-expression='true']").Input("0 18 * * 5"));
        _ = component.Find("[data-cron-validation='valid']").Should().NotBeNull();
        _ = component.Find("[data-schedule-utc-preview='true']").TextContent.Should().Contain("UTC");

        // Bidirectional Profile -> Create New Attached Task auto-populates trigger OutputParameters and switches to Task editor.
        await component.ChangeElementAsync("[data-new-attached-task-name='true']", "Friday Task");
        await component.ClickElementAsync("[data-create-attached-task='true']");
        _ = component.Find("[data-task-editor='true']").Should().NotBeNull();
        _ = component.FindAll("[data-task-input-param-row='firedAtUtc']").Should().ContainSingle();

        // Add SendMessage step via Action Picker -> verify live TemplateParser diagnostics.
        await component.ClickElementAsync("[data-add-action-toggle='true']");
        _ = component.Find("[data-action-picker-tree='true']").Should().NotBeNull();
        _ = component.Find("[data-action-picker-sheet='true']").Should().NotBeNull();
        await component.ClickElementAsync("[data-action-picker-sheet-category='Chat']");
        _ = component.Find("[data-action-picker-breadcrumbs='true']").TextContent.Should().Contain("Chat");
        await component.ClickElementAsync("[data-action-picker-back='true']");
        await component.InvokeAsync(() => component.Find("[data-action-picker-search='true']").Input("Send Message"));
        await component.ClickElementAsync("[data-picker-add-action='builtin:chat.send']");

        await component.InvokeAsync(() => component.Find("[data-send-message-input]").Input("Hello {unknown_tag_xyz}"));
        _ = component.Find("[data-send-template-diagnostics]").Should().NotBeNull();

        // Run Test / Run Now dry-run debugger panel.
        await component.ClickElementAsync("[data-dry-run-execute='true']");
        _ = component.Find("[data-dry-run-trace='true']").Should().NotBeNull();
        _ = component.Find("[data-dry-run-status-badge='true']").TextContent.Should().Contain("Succeeded");
        _ = component.Find("[data-dry-run-chat-outputs='true']").Should().NotBeNull();
        _ = harness.FlowRunner.LastRequest.Should().NotBeNull();
        _ = harness.FlowRunner.LastRequest.DryRun.Should().BeTrue();
        _ = component.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="ActionBlockRoutineEditor"/> displays the <see cref="OutboundTargetScope.SpecificPlatform"/>
    /// helper hint and renders <see cref="ActionExecutionTrace.DryRunInterceptions"/> entries in the DryRun panel.
    /// </summary>
    [Fact]
    [Trait("Member", "ActionBlockRoutineEditor")]
    public async Task ActionBlockRoutineEditor_SpecificPlatformHintAndDryRunInterceptions_RendersCorrectly()
    {
        using TestAutomationHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiActionBlocksView,
                BuiltInPermissionKeys.UiActionBlocksManage,
            ]);

        Guid stepId = Guid.CreateVersion7();
        WorkspaceActionBlockTask task = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Interception Preview Task",
            Blocks =
            [
                new SendMessageActionBlock("/me cheers", TargetScope: OutboundTargetScope.OriginPlatform) { Id = stepId },
            ],
        };

        IRenderedComponent<ActionBlockRoutineEditor> component = harness.Context.Render<ActionBlockRoutineEditor>(parameters => parameters
            .Add(p => p.TaskModel, task)
            .Add(p => p.WorkspaceId, harness.WorkspaceId)
            .Add(p => p.PlatformId, "youtube")
            .Add(p => p.CanEdit, true));

        _ = component.FindAll($"[data-send-specific-platform-hint='{stepId}']").Should().BeEmpty();

        await component.ChangeElementAsync($"[data-send-scope='{stepId}']", nameof(OutboundTargetScope.SpecificPlatform));
        string hintText = component.Find($"[data-send-specific-platform-hint='{stepId}']").TextContent;
        _ = hintText.Should().Contain("Platform Override").And.Contain("twitch");

        await component.ClickElementAsync("[data-dry-run-execute='true']");

        AngleSharp.Dom.IElement list = component.Find("[data-dry-run-interceptions='true']");
        _ = list.Should().NotBeNull();
        IReadOnlyList<AngleSharp.Dom.IElement> items = component.FindAll("[data-dry-run-interception-item='true']");
        _ = items.Should().HaveCount(4);

        _ = items[0].QuerySelector("[data-dry-run-interception-action='true']")!.TextContent.Trim().Should().Be("Allow");
        _ = items[1].QuerySelector("[data-dry-run-interception-action='true']")!.TextContent.Trim().Should().Be("Modify");
        _ = items[1].QuerySelector("[data-dry-run-interception-resulting='true']")!.TextContent.Should().Contain("\u0001ACTION cheers\u0001");
        _ = items[2].QuerySelector("[data-dry-run-interception-action='true']")!.TextContent.Trim().Should().Be("Cancel");
        _ = items[2].QuerySelector("[data-dry-run-interception-summary='true']")!.TextContent.Should().Contain("[DryRun]");
        _ = items[3].QuerySelector("[data-dry-run-interception-action='true']")!.TextContent.Trim().Should().Be("Reject");
        _ = items[3].QuerySelector("[data-dry-run-interception-summary='true']")!.TextContent.Should().Contain("simulcast");
        _ = component.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region TaskManager

    /// <summary>
    /// Verifies that <see cref="TaskManager"/> renders Workspace and Global All-Workspaces telemetry,
    /// highlights high-CPU/timeout/shed/burst badges, and performs confirmed surgical terminations.
    /// </summary>
    [Fact]
    [Trait("Member", "TaskManager")]
    public async Task TaskManager_WorkspaceAndGlobalScopes_DisplaysMetricsAndTerminatesConfirmed()
    {
        using TestAutomationHarness harness = new(
            grantedPermissions:
            [
                BuiltInPermissionKeys.UiTaskManagerView,
                BuiltInPermissionKeys.UiTaskManagerTerminate,
            ],
            isRoot: true);

        Guid execId = Guid.CreateVersion7();
        Guid scriptId = Guid.CreateVersion7();
        harness.ExecutionTracker.Flows.Add(new RunningActionFlowInfo(
            execId,
            harness.WorkspaceId,
            Guid.CreateVersion7(),
            "Raid Celebration",
            Guid.CreateVersion7(),
            "On Raid",
            1,
            "Delay 5000ms",
            DateTimeOffset.UtcNow,
            15));
        harness.ExecutionTracker.Scripts.Add(new LoadedScriptInstanceInfo(
            Guid.CreateVersion7(),
            harness.WorkspaceId,
            scriptId,
            "scripts/spin.js",
            ScriptLifecycleMode.PermanentResident,
            UsedHeapBytes: 4 * 1024 * 1024,
            WorkspaceRamQuotaBytes: 16 * 1024 * 1024,
            CumulativeRuntime: TimeSpan.FromSeconds(12),
            Exports: ["runSpin"],
            BoundEvents: ["chatMessage"],
            LoadedAtUtc: DateTimeOffset.UtcNow,
            LastActivityAtUtc: DateTimeOffset.UtcNow,
            BurstReclaimCount: 2,
            MemoryPressureShedCount: 1,
            WorkspaceBurstRamQuotaBytes: 8 * 1024 * 1024,
            RecentActiveCpuPercent: 92.5,
            TimeoutCount: 3));
        harness.ExecutionTracker.GlobalSummary = new GlobalClearScriptRuntimeSummary(
            4 * 1024 * 1024,
            64 * 1024 * 1024,
            512 * 1024 * 1024,
            1024 * 1024 * 1024,
            IsUnderMemoryPressure: true,
            TotalShedCount: 1,
            LastEvaluatedAtUtc: DateTimeOffset.UtcNow);

        IRenderedComponent<TaskManager> component = harness.Context.Render<TaskManager>();
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.Find("[data-workspace-ram-usage='true']").TextContent.Should().Contain("4.00 MB");
            _ = component.Find($"[data-script-cpu-badge='{scriptId}']").TextContent.Should().Contain("High CPU");
            _ = component.Find($"[data-script-timeout-badge='{scriptId}']").TextContent.Should().Contain("3 timeouts");
            _ = component.Find($"[data-script-shed-badge='{scriptId}']").TextContent.Should().Contain("1 shed");
            _ = component.Find($"[data-script-burst-reclaim-badge='{scriptId}']").TextContent.Should().Contain("2 burst GC");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Terminate individual flow with confirmation.
        await component.ClickElementAsync($"[data-terminate-flow='{execId}']");
        await component.ClickElementAsync("[data-task-manager-confirm-action='true']");
        _ = harness.ExecutionTracker.TerminatedFlowIds.Should().Contain(execId);

        // Switch to Global All-Workspaces view and Terminate All for workspace.
        await component.ClickElementAsync("[data-task-manager-scope-global='true']");
        _ = component.Find("[data-global-memory-pressure-badge='true']").TextContent.Should().Contain("Memory Pressure Active");
        await component.ClickElementAsync($"[data-terminate-all-workspace='{harness.WorkspaceId}']");
        await component.ClickElementAsync("[data-task-manager-confirm-action='true']");
        _ = harness.ExecutionTracker.TerminatedWorkspaces.Should().Contain(harness.WorkspaceId);
    }

    #endregion

    #region TestHarness

    /// <summary>
    /// Self-contained bUnit test harness for Automation and Task Manager components.
    /// </summary>
    private sealed class TestAutomationHarness : IDisposable
    {
        /// <summary>Gets the bUnit context.</summary>
        public BunitContext Context { get; } = new();

        /// <summary>Gets the active workspace identifier.</summary>
        public Guid WorkspaceId { get; } = Guid.CreateVersion7();

        /// <summary>Gets the in-memory Action Block store.</summary>
        public InMemoryActionBlockStore ActionBlockStore { get; } = new();

        /// <summary>Gets the in-memory workspace script store.</summary>
        public InMemoryWorkspaceScriptStore ScriptStore { get; } = new();

        /// <summary>Gets the tracking command permission tracker.</summary>
        public TrackingCommandPermissionTracker PermissionTracker { get; } = new();

        /// <summary>Gets the stub flow runner.</summary>
        public StubActionFlowRunner FlowRunner { get; } = new();

        /// <summary>Gets the stub runtime execution tracker.</summary>
        public StubRuntimeExecutionTracker ExecutionTracker { get; } = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="TestAutomationHarness"/> class.
        /// </summary>
        public TestAutomationHarness(IReadOnlyCollection<string> grantedPermissions, bool isRoot = false)
        {
            Workspace workspace = new()
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.CreateVersion7(),
                Name = "Automation Channel",
                Slug = "automation-channel",
                PrimaryPlatformId = "twitch",
                TimeZoneId = "America/New_York",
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

            _ = this.Context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(accessible));
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(grantedPermissions));
            _ = this.Context.Services.AddSingleton<IActionBlockStore>(this.ActionBlockStore);
            _ = this.Context.Services.AddSingleton<IWorkspaceScriptStore>(this.ScriptStore);
            _ = this.Context.Services.AddSingleton<IWorkspaceCommandPermissionTracker>(this.PermissionTracker);
            _ = this.Context.Services.AddSingleton<IActionFlowRunner>(this.FlowRunner);
            _ = this.Context.Services.AddSingleton<IRuntimeExecutionTracker>(this.ExecutionTracker);
            _ = this.Context.Services.AddSingleton<ITagRegistry>(CoreTagRegistryFactory.CreateDefaultRegistry());
            _ = this.Context.Services.AddSingleton<IActionBlockCatalog>(new ActionBlockCatalog(
                CoreActionBlockCatalogFactory.CreateDefaultActions(),
                CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
                [new CoreActionBlockPredicateProvider()]));
        }

        /// <inheritdoc/>
        public void Dispose() => this.Context.Dispose();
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

    /// <summary>Stub permission service checking a configured allowlist.</summary>
    private sealed class StubPermissionService(IReadOnlyCollection<string> granted) : IPermissionService
    {
        /// <summary>Allowed permission keys.</summary>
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

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>In-memory Action Block store for tests.</summary>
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

    /// <summary>In-memory script store for tests.</summary>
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

    /// <summary>Recording command permission tracker.</summary>
    private sealed class TrackingCommandPermissionTracker : IWorkspaceCommandPermissionTracker
    {
        /// <summary>Recorded sync calls.</summary>
        public List<(Guid WorkspaceId, IReadOnlyList<string> PreviousTriggers, IReadOnlyList<ScriptCommandRegistration> CurrentRegistrations)> SyncCalls { get; } = [];

        /// <summary>Recorded cleanup calls.</summary>
        public List<(Guid WorkspaceId, IReadOnlyList<string> CandidateTriggers)> CleanupCalls { get; } = [];

        /// <inheritdoc/>
        public ValueTask SyncScriptCommandPermissionsAsync(Guid workspaceId, IEnumerable<string> previousTriggers, IEnumerable<ScriptCommandRegistration> currentRegistrations, CancellationToken cancellationToken = default)
        {
            this.SyncCalls.Add((workspaceId, [.. previousTriggers], [.. currentRegistrations]));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> CleanupOrphanedCommandPermissionsAsync(Guid workspaceId, IEnumerable<string> candidateTriggers, CancellationToken cancellationToken = default)
        {
            List<string> candidates = [.. candidateTriggers];
            this.CleanupCalls.Add((workspaceId, candidates));
            return ValueTask.FromResult<IReadOnlyList<string>>(candidates);
        }
    }

    /// <summary>Stub flow runner recording dry-run requests.</summary>
    private sealed class StubActionFlowRunner : IActionFlowRunner
    {
        /// <summary>Most recent request.</summary>
        public ActionExecutionRequest? LastRequest { get; private set; }

        /// <inheritdoc/>
        public ValueTask<ActionExecutionTrace> ExecuteAsync(ActionExecutionRequest request, CancellationToken cancellationToken = default)
        {
            this.LastRequest = request;
            ActionExecutionTrace trace = new(
                Guid.CreateVersion7(),
                Succeeded: true,
                TotalExecutedSteps: 1,
                TotalDuration: TimeSpan.FromMilliseconds(4.2),
                Steps:
                [
                    new ActionStepTraceEntry(0, Guid.NewGuid(), "SendMessageActionBlock", request.TaskOverride?.Id ?? Guid.Empty, 0, ActionStepExecutionStatus.Executed, TimeSpan.FromMilliseconds(4.2), new Dictionary<string, string?>()),
                ],
                FinalVariables: new Dictionary<string, string> { ["firedAtUtc"] = "2026-12-12T00:00:00Z" },
                DryRunOutboundMessages:
                [
                    new OutboundChatMessage(request.WorkspaceId, request.PlatformId, "ch1", "Dry run preview"),
                ],
                DryRunInterceptions:
                [
                    new DryRunOutboundInterceptionPreview(request.PlatformId, "ch1", "hello", OutboundChatInterceptionAction.Allow),
                    new DryRunOutboundInterceptionPreview("twitch", "tw-1", "/me cheers", OutboundChatInterceptionAction.Modify, "\u0001ACTION cheers\u0001", "Converted /me"),
                    new DryRunOutboundInterceptionPreview("twitch", "tw-1", "/ban troll", OutboundChatInterceptionAction.Cancel, null, "[DryRun] Would redirect '/ban' to Twitch Helix"),
                    new DryRunOutboundInterceptionPreview("twitch", "tw-1", "/raid other", OutboundChatInterceptionAction.Reject, null, "Rejected during simulcast"),
                ]);
            return ValueTask.FromResult(trace);
        }
    }

    /// <summary>Stub runtime execution tracker for Task Manager tests.</summary>
    private sealed class StubRuntimeExecutionTracker : IRuntimeExecutionTracker
    {
        /// <summary>Tracked flows.</summary>
        public List<RunningActionFlowInfo> Flows { get; } = [];

        /// <summary>Tracked scripts.</summary>
        public List<LoadedScriptInstanceInfo> Scripts { get; } = [];

        /// <summary>Terminated flow IDs.</summary>
        public List<Guid> TerminatedFlowIds { get; } = [];

        /// <summary>Terminated workspace IDs.</summary>
        public List<Guid> TerminatedWorkspaces { get; } = [];

        /// <summary>Global summary.</summary>
        public GlobalClearScriptRuntimeSummary GlobalSummary { get; set; } = new(0, 0, 0, 0, false, 0, DateTimeOffset.MinValue);

        /// <inheritdoc/>
        public void RegisterFlow(RunningActionFlowInfo info, Action cancelAction) { }

        /// <inheritdoc/>
        public void UpdateFlowStep(Guid executionId, int currentStepIndex, string currentStepName) { }

        /// <inheritdoc/>
        public void UnregisterFlow(Guid executionId) { }

        /// <inheritdoc/>
        public void RegisterScriptIsolate(Guid workspaceId, Guid scriptId, Func<LoadedScriptInstanceInfo?> snapshotProvider, Func<CancellationToken, ValueTask> terminateAsync) { }

        /// <inheritdoc/>
        public void UnregisterScriptIsolate(Guid workspaceId, Guid scriptId) { }

        /// <inheritdoc/>
        public IReadOnlyList<RunningActionFlowInfo> GetRunningFlows(Guid? workspaceId = null) =>
            [.. this.Flows.Where(f => !workspaceId.HasValue || f.WorkspaceId == workspaceId.Value)];

        /// <inheritdoc/>
        public IReadOnlyList<LoadedScriptInstanceInfo> GetLoadedScripts(Guid? workspaceId = null) =>
            [.. this.Scripts.Where(s => !workspaceId.HasValue || s.WorkspaceId == workspaceId.Value)];

        /// <inheritdoc/>
        public IReadOnlyList<WorkspaceRuntimeSummary> GetWorkspaceSummaries() =>
            [.. this.Scripts.Select(s => s.WorkspaceId).Union(this.Flows.Select(f => f.WorkspaceId))
                .Select(wsId => new WorkspaceRuntimeSummary(
                    wsId,
                    this.Scripts.Where(s => s.WorkspaceId == wsId).Sum(static s => s.UsedHeapBytes),
                    16 * 1024 * 1024,
                    this.Flows.Count(f => f.WorkspaceId == wsId),
                    this.Scripts.Count(s => s.WorkspaceId == wsId),
                    8 * 1024 * 1024,
                    this.Scripts.Where(s => s.WorkspaceId == wsId).Sum(static s => s.BurstReclaimCount),
                    this.Scripts.Where(s => s.WorkspaceId == wsId).Sum(static s => s.MemoryPressureShedCount),
                    this.Scripts.Where(s => s.WorkspaceId == wsId).Sum(static s => s.RecentActiveCpuPercent),
                    this.Scripts.Where(s => s.WorkspaceId == wsId).Sum(static s => s.TimeoutCount)))];

        /// <inheritdoc/>
        public void RecordScriptBurstReclaim(Guid workspaceId, Guid scriptId) { }

        /// <inheritdoc/>
        public void RecordScriptMemoryPressureShed(Guid workspaceId, Guid scriptId, string reason) { }

        /// <inheritdoc/>
        public void RecordScriptTimeout(Guid workspaceId, Guid scriptId, DateTimeOffset occurredAtUtc) { }

        /// <inheritdoc/>
        public void UpdateGlobalClearScriptSummary(GlobalClearScriptRuntimeSummary summary) => this.GlobalSummary = summary;

        /// <inheritdoc/>
        public GlobalClearScriptRuntimeSummary GetGlobalClearScriptSummary() => this.GlobalSummary;

        /// <inheritdoc/>
        public ValueTask<bool> TerminateFlowAsync(Guid executionId, CancellationToken cancellationToken = default)
        {
            this.TerminatedFlowIds.Add(executionId);
            _ = this.Flows.RemoveAll(f => f.ExecutionId == executionId);
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<bool> TerminateScriptAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default)
        {
            _ = this.Scripts.RemoveAll(s => s.WorkspaceId == workspaceId && s.ScriptId == scriptId);
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<int> TerminateAllForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.TerminatedWorkspaces.Add(workspaceId);
            int count = this.Flows.RemoveAll(f => f.WorkspaceId == workspaceId)
                + this.Scripts.RemoveAll(s => s.WorkspaceId == workspaceId);
            return ValueTask.FromResult(count);
        }
    }

    #endregion
}
