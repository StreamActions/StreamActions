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
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Security;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="Moderation"/>.
/// </summary>
public sealed class ModerationPageTests
{
    #region ModerationPage

    /// <summary>
    /// Verifies that <see cref="Moderation"/> displays an unauthorized notice and hides management controls when <see cref="BuiltInPermissionKeys.UiModerationManage"/> is denied.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public void Moderation_WhenManagePermissionDenied_ShowsUnauthorizedNoticeAndHidesControls()
    {
        using TestModerationHarness harness = new(allowManagePermission: false);
        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        _ = component.Find("[data-moderation-unauthorized='true']").TextContent
            .Should().Contain(BuiltInPermissionKeys.UiModerationManage);
        _ = component.FindAll("[data-moderation-settings-section='true']").Should().BeEmpty();
        _ = component.FindAll("[data-filter-rules-section='true']").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that running the live Test Filter dry-run displays the Unicode-normalized text and matched filter rule details.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_TestFilterDryRun_DisplaysNormalizedTextAndMatchedRule()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);

        ModerationFilterRule rule = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Free Nitro",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "free nitro",
            IsEnabled = true,
            Priority = 1,
        };
        _ = await harness.Store.UpsertFilterRuleAsync(rule, ct);

        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        // Full-width/obfuscated homoglyph input normalizes to "free nitro".
        await component.Find("[data-sim-text='true']").ChangeAsync(new ChangeEventArgs { Value = "Claim ｆｒｅｅ ｎｉｔｒｏ now!" });
        await component.Find("[data-test-filter-btn='true']").ClickAsync(new MouseEventArgs());

        _ = component.Find("[data-sim-result='true']").Should().NotBeNull();
        _ = component.Find("[data-sim-verdict='true']").TextContent.Should().Be("Blocked");
        _ = component.Find("[data-sim-normalized-text='true']").TextContent.Should().Contain("free nitro");
        _ = component.Find("[data-sim-matched-rule='true']").TextContent.Should().Be("No Free Nitro");
        _ = component.Find("[data-sim-category='true']").TextContent.Should().Be(nameof(ModerationFilterCategory.BannedPhrases));
        _ = component.Find("[data-sim-matched-text='true']").TextContent.Should().Contain("free nitro");
    }

    /// <summary>
    /// Verifies that adding a valid filter rule persists it and renders it in the filter rules table.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_AddValidFilterRule_PersistsRuleAndRendersInGrid()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);
        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        await component.Find("[data-rule-name='true']").ChangeAsync(new ChangeEventArgs { Value = "Block Spoilers" });
        await component.Find("[data-rule-category='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(ModerationFilterCategory.BannedPhrases) });
        await component.Find("[data-rule-type='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(ModerationFilterRuleType.Phrase) });
        await component.Find("[data-rule-pattern='true']").ChangeAsync(new ChangeEventArgs { Value = "secret ending" });
        await component.Find("[data-rule-priority='true']").ChangeAsync(new ChangeEventArgs { Value = "5" });
        await component.Find("[data-save-filter-rule='true']").ClickAsync(new MouseEventArgs());

        IReadOnlyList<ModerationFilterRule> rules = await harness.Store.GetFilterRulesAsync(harness.WorkspaceId, ct);
        _ = rules.Should().ContainSingle(static r => r.Name == "Block Spoilers" && r.Pattern == "secret ending" && r.Priority == 5);
        _ = component.FindAll("[data-rule-validation-error='true']").Should().BeEmpty();
        _ = component.Markup.Should().Contain("Block Spoilers");
        _ = component.Markup.Should().Contain("secret ending");
    }

    /// <summary>
    /// Verifies that submitting a backtracking regex filter rule displays an inline validation error and does not persist the rule.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_AddBacktrackingRegexFilterRule_ShowsInlineValidationErrorAndRejectsSave()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);
        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        await component.Find("[data-rule-name='true']").ChangeAsync(new ChangeEventArgs { Value = "Unsafe Backreference" });
        await component.Find("[data-rule-category='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(ModerationFilterCategory.Regex) });
        await component.Find("[data-rule-type='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(ModerationFilterRuleType.Regex) });
        await component.Find("[data-rule-pattern='true']").ChangeAsync(new ChangeEventArgs { Value = @"(a+)\1" });
        await component.Find("[data-save-filter-rule='true']").ClickAsync(new MouseEventArgs());

        _ = component.Find("[data-rule-validation-error='true']").TextContent
            .Should().ContainEquivalentOf("backtracking");

        IReadOnlyList<ModerationFilterRule> rules = await harness.Store.GetFilterRulesAsync(harness.WorkspaceId, ct);
        _ = rules.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that enabling and disabling Emergency Lockdown updates the status badge and persists lockdown state.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_ToggleLockdown_UpdatesStatusBadgeAndLockdownState()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);
        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        _ = component.Find("[data-lockdown-status-badge='true']").TextContent.Should().Be("Inactive");

        await component.Find("[data-lockdown-policy='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(LockdownPolicy.TimeoutAllNonExempt) });
        await component.Find("[data-lockdown-timeout='true']").ChangeAsync(new ChangeEventArgs { Value = "120" });
        await component.Find("[data-lockdown-reason='true']").ChangeAsync(new ChangeEventArgs { Value = "Raid incoming" });
        await component.Find("[data-lockdown-enable='true']").ClickAsync(new MouseEventArgs());

        _ = component.Find("[data-lockdown-status-badge='true']").TextContent.Should().Be("Active");
        LockdownStatus enabledStatus = await harness.LockdownService.GetStatusAsync(harness.WorkspaceId, ct);
        _ = enabledStatus.IsActive.Should().BeTrue();
        _ = enabledStatus.Policy.Should().Be(LockdownPolicy.TimeoutAllNonExempt);
        _ = enabledStatus.TimeoutSeconds.Should().Be(120);
        _ = enabledStatus.Reason.Should().Be("Raid incoming");

        await component.Find("[data-lockdown-disable='true']").ClickAsync(new MouseEventArgs());

        _ = component.Find("[data-lockdown-status-badge='true']").TextContent.Should().Be("Inactive");
        LockdownStatus disabledStatus = await harness.LockdownService.GetStatusAsync(harness.WorkspaceId, ct);
        _ = disabledStatus.IsActive.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that saving settings persists <see cref="WorkspaceModerationSettings.ClearStrikesOnManualUnbanOrUntimeout"/> and <see cref="WorkspaceModerationSettings.DefaultWarningDeliveryMode"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_SaveSettings_PersistsClearStrikesAndDefaultWarningDeliveryMode()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);
        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        await component.Find("[data-mod-clear-strikes-on-unban='true']").ChangeAsync(new ChangeEventArgs { Value = false });
        await component.Find("[data-mod-default-warning-mode='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(WarningDeliveryMode.Silent) });
        await component.Find("[data-mod-link-filter-mode='true']").ChangeAsync(new ChangeEventArgs { Value = nameof(LinkFilterMode.Basic) });
        await component.Find("[data-mod-allowed-domains='true']").ChangeAsync(new ChangeEventArgs { Value = "twitch.tv, clips.twitch.tv" });
        await component.Find("[data-save-moderation-settings='true']").ClickAsync(new MouseEventArgs());

        WorkspaceModerationSettings? saved = await harness.Store.GetSettingsAsync(harness.WorkspaceId, ct);
        _ = saved.Should().NotBeNull();
        _ = saved.ClearStrikesOnManualUnbanOrUntimeout.Should().BeFalse();
        _ = saved.DefaultWarningDeliveryMode.Should().Be(WarningDeliveryMode.Silent);
        _ = saved.LinkFilterMode.Should().Be(LinkFilterMode.Basic);
        _ = saved.AllowedDomainsJson.Should().Contain("twitch.tv").And.Contain("clips.twitch.tv");
    }

    /// <summary>
    /// Verifies that changing <see cref="LinkFilterMode"/> in <see cref="Moderation"/> persists across all modes and invalidates the moderation cache for dry-run simulation.
    /// </summary>
    /// <param name="mode">The link filter mode to select.</param>
    /// <param name="sampleText">The sample text to simulate.</param>
    /// <param name="expectedVerdict">The expected simulation verdict (<c>Allowed</c> or <c>Blocked</c>).</param>
    [Theory]
    [Trait("Member", "Moderation")]
    [InlineData(LinkFilterMode.Basic, "check foo.notatld", "Blocked")]
    [InlineData(LinkFilterMode.Moderate, "check foo.notatld", "Allowed")]
    [InlineData(LinkFilterMode.Moderate, "bypass example[.]com", "Allowed")]
    [InlineData(LinkFilterMode.Strict, "bypass example[.]com", "Blocked")]
    public async Task Moderation_SaveLinkFilterMode_PersistsAndUpdatesSimulationBehavior(
        LinkFilterMode mode,
        string sampleText,
        string expectedVerdict)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);
        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        await component.Find("[data-mod-link-filter-mode='true']").ChangeAsync(new ChangeEventArgs { Value = mode.ToString() });
        await component.Find("[data-save-moderation-settings='true']").ClickAsync(new MouseEventArgs());

        WorkspaceModerationSettings? saved = await harness.Store.GetSettingsAsync(harness.WorkspaceId, ct);
        _ = saved.Should().NotBeNull();
        _ = saved.LinkFilterMode.Should().Be(mode);

        await component.Find("[data-sim-text='true']").ChangeAsync(new ChangeEventArgs { Value = sampleText });
        await component.Find("[data-test-filter-btn='true']").ClickAsync(new MouseEventArgs());

        _ = component.Find("[data-sim-verdict='true']").TextContent.Should().Be(expectedVerdict);
    }

    /// <summary>
    /// Verifies that clicking "Clear Strikes" forgives a user's accumulated moderation strikes.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_ClearStrikesButton_ResetsUserStrikes()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestModerationHarness harness = new(allowManagePermission: true);

        Guid recordId = Guid.NewGuid();
        _ = await harness.Store.UpsertUserRecordAsync(new UserModerationRecord
        {
            Id = recordId,
            WorkspaceId = harness.WorkspaceId,
            PlatformId = "twitch",
            PlatformUserId = "user-99",
            Username = "repeat_offender",
            FilterCategory = ModerationFilterCategory.BannedPhrases,
            StrikeCount = 3,
            LastActionType = ModerationActionType.Timeout,
            LastOffenseAtUtc = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            UpdatedAtUtc = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
        }, ct);

        IRenderedComponent<Moderation> component = harness.Context.Render<Moderation>();

        _ = component.Find($"[data-strike-count='{recordId}']").TextContent.Should().Be("3");

        await component.Find($"[data-clear-strikes='{recordId}']").ClickAsync(new MouseEventArgs());

        _ = component.Find($"[data-strike-count='{recordId}']").TextContent.Should().Be("0");
        UserModerationRecord? reloaded = await harness.Store.GetUserRecordAsync(
            harness.WorkspaceId,
            "twitch",
            "user-99",
            ModerationFilterCategory.BannedPhrases,
            ct);
        _ = reloaded.Should().NotBeNull();
        _ = reloaded.StrikeCount.Should().Be(0);
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness wiring real in-memory moderation services and configurable permission evaluation.
    /// </summary>
    private sealed class TestModerationHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestModerationHarness"/> class.
        /// </summary>
        /// <param name="allowManagePermission">Whether <see cref="BuiltInPermissionKeys.UiModerationManage"/> is granted.</param>
        public TestModerationHarness(bool allowManagePermission)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Moderation Channel",
                PrimaryPlatformId = "twitch",
            };

            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.Store = new InMemoryModerationStore();
            this.PermitService = new PermitService(this.Store);
            this.LockdownService = new LockdownService(this.Store, eventBus: this.EventBus);
            this.RaidBurstShieldService = new RaidBurstShieldService(
                this.Store,
                new InMemoryAnnouncementQueueService(),
                this.LockdownService,
                eventBus: this.EventBus);
            this.BlocklistSubscriptionService = new StubBlocklistSubscriptionService();
            this.ModerationService = new ModerationService(
                this.Store,
                this.PermitService,
                new ModerationPolicyEvaluator(),
                new ModerationEnforcementExecutor(new StubOutboundChatDispatcher()),
                lockdownService: this.LockdownService,
                raidBurstShieldService: this.RaidBurstShieldService,
                eventBus: this.EventBus);

            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<IModerationStore>(this.Store);
            _ = this.Context.Services.AddSingleton<IModerationService>(this.ModerationService);
            _ = this.Context.Services.AddSingleton<ILockdownService>(this.LockdownService);
            _ = this.Context.Services.AddSingleton<IRaidBurstShieldService>(this.RaidBurstShieldService);
            _ = this.Context.Services.AddSingleton<IPermitService>(this.PermitService);
            _ = this.Context.Services.AddSingleton<IBlocklistSubscriptionService>(this.BlocklistSubscriptionService);
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(allowManagePermission));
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
        /// Gets the bUnit test context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the event bus instance.
        /// </summary>
        public InMemoryEventBus EventBus { get; }

        /// <summary>
        /// Gets the in-memory moderation store.
        /// </summary>
        public InMemoryModerationStore Store { get; }

        /// <summary>
        /// Gets the permit service instance.
        /// </summary>
        public PermitService PermitService { get; }

        /// <summary>
        /// Gets the lockdown service instance.
        /// </summary>
        public LockdownService LockdownService { get; }

        /// <summary>
        /// Gets the raid burst shield service instance.
        /// </summary>
        public RaidBurstShieldService RaidBurstShieldService { get; }

        /// <summary>
        /// Gets the moderation service instance.
        /// </summary>
        public ModerationService ModerationService { get; }

        /// <summary>
        /// Gets the stub blocklist subscription service instance.
        /// </summary>
        public IBlocklistSubscriptionService BlocklistSubscriptionService { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// Stub workspace session context exposing a single active workspace.
    /// </summary>
    /// <param name="workspace">The active accessible workspace.</param>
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
    /// Stub permission service returning a configured allow/deny outcome for <see cref="BuiltInPermissionKeys.UiModerationManage"/>.
    /// </summary>
    /// <param name="allowManagePermission">Whether moderation management is allowed.</param>
    private sealed class StubPermissionService(bool allowManagePermission) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowManagePermission
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed in test.")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied in test."));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowManagePermission);

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Stub outbound chat dispatcher for <see cref="ModerationEnforcementExecutor"/>.
    /// </summary>
    private sealed class StubOutboundChatDispatcher : IOutboundChatDispatcher
    {
        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub blocklist subscription service for <see cref="ModerationPageTests"/>.
    /// </summary>
    private sealed class StubBlocklistSubscriptionService : IBlocklistSubscriptionService
    {
        /// <inheritdoc/>
        public ValueTask<BlocklistSyncResult> SyncSubscriptionAsync(Guid subscriptionId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BlocklistSyncResult(true, 200, false, 0, null, null));

        /// <inheritdoc/>
        public ValueTask<int> SyncDueSubscriptionsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<BlocklistMatch?> FindMatchAsync(Guid workspaceId, string normalizedText, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<BlocklistMatch?>(null);
    }
}
