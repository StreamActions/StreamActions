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
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Localization;
using StreamActions.Core.Migration;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Navigation;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using System.Security.Claims;
using System.Text;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit and unit tests covering <see cref="MigrationWizard"/>, navigation registration,
/// search catalog discovery, and real <c>core.json</c> localization resolution.
/// </summary>
public sealed class MigrationWizardTests
{
    #region Authorization

    /// <summary>
    /// Verifies that an operator lacking <see cref="BuiltInPermissionKeys.UiWorkspaceMigration"/>
    /// sees the unauthorized banner and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "MigrationWizard")]
    public void MigrationWizard_WhenPermissionMissing_ShowsUnauthorizedBanner()
    {
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(workspaceId, "MigrationStudio", "migrationstudio");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "ViewerOp" };

        using BunitContext context = new();
        ConfigureBunitAuth(context, user, accessible, new StubPermissionService([]));

        IRenderedComponent<MigrationWizard> component = context.Render<MigrationWizard>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-unauthorized='true']").TextContent
                .Should().Contain(BuiltInPermissionKeys.UiWorkspaceMigration);
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region NavigationAndSearch

    /// <summary>
    /// Verifies that <see cref="ShellNavigationCatalog"/> includes <c>/workspace/migration</c>
    /// gated by <see cref="BuiltInPermissionKeys.UiWorkspaceMigration"/> and
    /// <see cref="SettingsSearchProvider"/> discovers it for neutral keywords.
    /// </summary>
    [Fact]
    [Trait("Member", "MigrationWizard")]
    public async Task NavigationCatalogAndSearchProvider_IncludeWorkspaceMigrationRoute()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        UiNavCategory workspaceCategory = ShellNavigationCatalog.CoreCategories
            .Should().ContainSingle(static c => c.Id == "workspace")
            .Subject;

        _ = workspaceCategory.Items.Should().ContainSingle(static item =>
            item.Route == "/workspace/migration"
            && item.Title == "Bot Migration"
            && item.Icon == "upload"
            && item.SortOrder == 75
            && item.RequiredPermission == BuiltInPermissionKeys.UiWorkspaceMigration
            && item.TitleKey == "ui.nav.workspaceMigration");

        SettingsSearchProvider searchProvider = new();
        IReadOnlyList<WorkspaceSearchResultItem> results = await searchProvider.SearchAsync(
            new WorkspaceSearchQuery(Guid.NewGuid(), "migration", IncludeRootScope: false),
            ct);

        _ = results.Should().ContainSingle(static r =>
            r.Route == "/workspace/migration"
            && r.RequiredPermission == BuiltInPermissionKeys.UiWorkspaceMigration
            && !r.IsRootScope);
    }

    #endregion

    #region Localization

    /// <summary>
    /// Verifies that a real <see cref="StreamActionsLocalizer"/> backed by <c>StreamActions.Core/locales</c>
    /// resolves <c>ui.nav.workspaceMigration</c> and <c>ui.migration.*</c> keys.
    /// </summary>
    [Fact]
    [Trait("Member", "MigrationWizard")]
    public async Task StreamActionsLocalizer_ResolvesWorkspaceMigrationKeysFromCoreJson()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string localesDir = LocateCoreLocalesDirectory();
        await using ServiceProvider sp = BuildRealLocalizerProvider(localesDir);
        IStreamActionsLocalizer localizer = sp.GetRequiredService<IStreamActionsLocalizer>();

        string navLabel = await localizer.GetUiStringAsync(null, "core", "ui.nav.workspaceMigration", cancellationToken: ct);
        string heading = await localizer.GetUiStringAsync(null, "core", "ui.migration.heading", cancellationToken: ct);
        string previewButton = await localizer.GetUiStringAsync(null, "core", "ui.migration.previewButton", cancellationToken: ct);
        string commitButton = await localizer.GetUiStringAsync(null, "core", "ui.migration.commitButton", cancellationToken: ct);
        string conflictSkip = await localizer.GetUiStringAsync(null, "core", "ui.migration.conflictSkip", cancellationToken: ct);
        string conflictOverwrite = await localizer.GetUiStringAsync(null, "core", "ui.migration.conflictOverwrite", cancellationToken: ct);

        _ = navLabel.Should().Be("Bot Migration");
        _ = heading.Should().Be("Bot Migration Wizard");
        _ = previewButton.Should().Be("Preview Import (Dry Run)");
        _ = commitButton.Should().Be("Commit Import");
        _ = conflictSkip.Should().Be("Skip Existing");
        _ = conflictOverwrite.Should().Be("Overwrite Existing");
    }

    #endregion

    #region FullWorkflow

    /// <summary>
    /// Verifies the full 4-step workflow using a file upload via <see cref="InputFile"/>,
    /// AST diff tab toggling, conflict resolution changes, security warning review cards
    /// (secret redaction, C# review acknowledgement, privileged slash command overrides),
    /// exact <see cref="BotMigrationCommitOptions"/> forwarding, and zero inline styles across all steps.
    /// </summary>
    [Fact]
    [Trait("Member", "MigrationWizard")]
    public async Task MigrationWizard_FileUploadReviewSecurityAndCommit_ForwardsExactOptionsWithoutLeakingSecrets()
    {
        const string secretPlaintext = "super-sensitive-api-secret-xyz-987";
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(workspaceId, "UploadStudio", "uploadstudio");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "BroadcasterOp" };

        BotMigrationPlan stubPlan = CreateRichPreviewPlan(secretPlaintext);
        StubBotMigrationService migrationService = new(stubPlan);

        using BunitContext context = new();
        ConfigureBunitAuth(context, user, accessible, new StubPermissionService([BuiltInPermissionKeys.UiWorkspaceMigration]));
        _ = context.Services.AddSingleton<IBotMigrationService>(migrationService);

        IRenderedComponent<MigrationWizard> component = context.Render<MigrationWizard>();

        // Step 1: Source & Input (file upload)
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-source-section='true']").Should().NotBeNull();
            _ = component.Find("[data-migration-step-compact='true']").TextContent.Should().Contain("Step 1 of 4");
            _ = component.Find("[data-migration-connection-string='true']").GetAttribute("type").Should().Be("password");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-migration-source-select='true']", nameof(LegacyBotSource.Nightbot));
        IRenderedComponent<InputFile> inputFile = component.FindComponent<InputFile>();
        byte[] jsonBytes = Encoding.UTF8.GetBytes("{\"commands\":[]}");
        await component.InvokeAsync(() => inputFile.UploadFiles(
            InputFileContent.CreateFromBinary(jsonBytes, "nightbot-export.json", contentType: "application/json")));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-primary-filename='true']").TextContent.Should().Contain("nightbot-export.json");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-migration-preview-btn='true']");

        // Step 2: Review & {tag} AST Conversion Diff
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-review-section='true']").Should().NotBeNull();
            _ = component.Find("[data-migration-step-compact='true']").TextContent.Should().Contain("Step 2 of 4");
            _ = component.Find("[data-migration-count-commands='true']").TextContent.Trim().Should().Be("3");
            _ = component.Find("[data-migration-count-secrets='true']").TextContent.Trim().Should().Be("1");
            _ = component.Find("[data-migration-ast-diff='true']").TextContent.Should().Contain("$(touser)");
            _ = component.Find("[data-migration-ast-diff='true']").TextContent.Should().Contain("{target}");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        _ = migrationService.LastPreviewRequest.Should().NotBeNull();
        _ = migrationService.LastPreviewRequest.Source.Should().Be(LegacyBotSource.Nightbot);
        _ = migrationService.LastPreviewRequest.PrimaryFileName.Should().Be("nightbot-export.json");
        _ = migrationService.LastPreviewRequest.PrimaryStream.Should().NotBeNull();

        // Toggle AST diff tab to Converted and back
        await component.ClickElementAsync("[data-migration-diff-tab='converted']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-diff-tab='converted']").GetAttribute("aria-selected").Should().Be("true");
            _ = component.Find("[data-migration-diff-pane='original']").ClassList.Should().Contain("sa-migration-diff-pane-hidden-mobile");
            _ = component.Find("[data-migration-diff-pane='converted']").ClassList.Should().NotContain("sa-migration-diff-pane-hidden-mobile");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Change conflict resolution to OverwriteExisting and exclude one category
        await component.ChangeElementAsync("[data-migration-conflict-select='true']", nameof(BotMigrationConflictResolution.OverwriteExisting));
        await component.ChangeElementAsync("[data-migration-cat-quotes='true']", false);

        // Proceed to Step 3: Security Warnings & Slash Commands
        await component.ClickElementAsync("[data-migration-next-security-btn='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-security-section='true']").Should().NotBeNull();
            _ = component.Find("[data-migration-step-compact='true']").TextContent.Should().Contain("Step 3 of 4");
            _ = component.Find("[data-migration-secret-redacted='weather_api_key']").TextContent.Should().Be("[REDACTED]");
            _ = component.Markup.Should().NotContain(secretPlaintext);
            _ = component.Find("[data-migration-csharp-card='action:csharp-1']").Should().NotBeNull();
            _ = component.Find("[data-migration-slash-card='command:title']").Should().NotBeNull();
            _ = component.Find("[data-migration-slash-card='command:banuser']").Should().NotBeNull();
            _ = component.Find("[data-migration-slash-card='command:slowmode']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Edit allowed host patterns for secret
        await component.ChangeElementAsync("[data-migration-secret-hosts='weather_api_key']", "api.weather.example, cdn.weather.example");

        // Acknowledge C# review card
        await component.ClickElementAsync("[data-migration-ack-csharp='action:csharp-1']");
        component.WaitForAssertion(() =>
            _ = component.Find("[data-migration-csharp-acked='action:csharp-1']").TextContent.Should().Be("Acknowledged"),
            BunitInteractionExtensions.DefaultWaitTimeout);

        // Toggle privileged slash commands: keep title as plain, promote banuser, exclude slowmode
        await component.ClickElementAsync("[data-migration-keep-plain-cmd='command:title']");
        await component.ClickElementAsync("[data-migration-promote-cmd='command:banuser']");
        await component.ClickElementAsync("[data-migration-exclude-cmd='command:slowmode']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-slash-state='command:title']").TextContent.Should().Be("Plain Command");
            _ = component.Find("[data-migration-slash-state='command:banuser']").TextContent.Should().Be("Action Block");
            _ = component.Find("[data-migration-slash-state='command:slowmode']").TextContent.Should().Be("Excluded");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Proceed to Step 4: Commit & Results
        await component.ClickElementAsync("[data-migration-next-commit-btn='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-commit-section='true']").Should().NotBeNull();
            _ = component.Find("[data-migration-step-compact='true']").TextContent.Should().Contain("Step 4 of 4");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-migration-commit-btn='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-results='true']").Should().NotBeNull();
            _ = component.Find("[data-migration-result-commands='true']").TextContent.Should().Contain("Imported: 2 / Skipped: 1");
            _ = component.Find("[data-migration-result-secrets='true']").TextContent.Should().Contain("Imported: 1 / Skipped: 0");
            _ = component.Markup.Should().NotContain(secretPlaintext);
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        BotMigrationCommitOptions? captured = migrationService.LastCommitOptions;
        _ = captured.Should().NotBeNull();
        _ = captured.ConflictResolution.Should().Be(BotMigrationConflictResolution.OverwriteExisting);
        _ = captured.ImportQuotes.Should().BeFalse();
        _ = captured.ImportCommands.Should().BeTrue();
        _ = captured.ExcludedItemKeys.Should().NotBeNull().And.Contain("command:slowmode");
        _ = captured.SecretHostPatternOverrides.Should().NotBeNull()
            .And.ContainKey("weather_api_key");
        _ = captured.SecretHostPatternOverrides["weather_api_key"]
            .Should().Equal("api.weather.example", "cdn.weather.example");
        _ = captured.CommandPromotionOverrides.Should().NotBeNull()
            .And.Contain("command:title", false)
            .And.Contain("command:banuser", true);
        _ = migrationService.LastCommitWorkspaceId.Should().Be(workspaceId);
    }

    /// <summary>
    /// Verifies pasting a Streamer.bot <c>SBAE...</c> export string directly into the raw text payload input
    /// invokes <see cref="IBotMigrationService.PreviewAsync"/> with <see cref="BotMigrationRequest.RawTextPayload"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "MigrationWizard")]
    public async Task MigrationWizard_StreamerBotRawPayloadPaste_SubmitsRawTextPayloadForPreview()
    {
        const string sbaePayload = "SBAEfakeBase64PayloadForStubPreview==";
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(workspaceId, "PasteStudio", "pastestudio");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "BroadcasterOp" };

        StubBotMigrationService migrationService = new(CreateMinimalPreviewPlan());

        using BunitContext context = new();
        ConfigureBunitAuth(context, user, accessible, new StubPermissionService([BuiltInPermissionKeys.UiWorkspaceMigration]));
        _ = context.Services.AddSingleton<IBotMigrationService>(migrationService);

        IRenderedComponent<MigrationWizard> component = context.Render<MigrationWizard>();
        component.WaitForAssertion(() =>
            _ = component.Find("[data-migration-source-section='true']").Should().NotBeNull(),
            BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-migration-source-select='true']", nameof(LegacyBotSource.StreamerBot));
        await component.ChangeElementAsync("[data-migration-raw-payload='true']", sbaePayload);
        await component.ClickElementAsync("[data-migration-preview-btn='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-migration-review-section='true']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        _ = migrationService.LastPreviewRequest.Should().NotBeNull();
        _ = migrationService.LastPreviewRequest.Source.Should().Be(LegacyBotSource.StreamerBot);
        _ = migrationService.LastPreviewRequest.RawTextPayload.Should().Be(sbaePayload);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Creates a minimal workspace instance for tests.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="name">The workspace display name.</param>
    /// <param name="slug">The canonically lowercase workspace slug.</param>
    /// <returns>The created <see cref="Workspace"/>.</returns>
    private static Workspace CreateWorkspace(Guid workspaceId, string name, string slug) => new()
    {
        Id = workspaceId,
        Name = name,
        Slug = slug,
        PrimaryPlatformId = "twitch",
        BotCulture = "en-US",
    };

    /// <summary>
    /// Configures bUnit authorization, session, settings, and permission services.
    /// </summary>
    /// <param name="context">The bUnit context.</param>
    /// <param name="user">The authenticated panel user.</param>
    /// <param name="accessible">The active workspace wrapper.</param>
    /// <param name="permissionService">The permission service stub.</param>
    private static void ConfigureBunitAuth(
        BunitContext context,
        PanelUser user,
        AccessibleWorkspace accessible,
        IPermissionService permissionService)
    {
        _ = context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = context.Services.AddSingleton(permissionService);
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
    }

    /// <summary>
    /// Builds a rich preview plan covering commands, secrets, C# review diagnostics, and privileged slash commands.
    /// </summary>
    /// <param name="secretPlaintext">Secret value that must never appear in rendered DOM.</param>
    /// <returns>The stub <see cref="BotMigrationPlan"/>.</returns>
    private static BotMigrationPlan CreateRichPreviewPlan(string secretPlaintext) => new(
        Source: LegacyBotSource.Nightbot,
        SourceLabel: "Nightbot (JSON)",
        Commands:
        [
            new ImportedCommandPlan(
                ItemKey: "command:title",
                Trigger: "title",
                ResponseTemplate: "{target} updated stream title",
                Aliases: ["t"],
                PromoteToActionBlock: true,
                RequiredActionPermissionKey: BuiltInPermissionKeys.ActionObsSetTextGdi,
                BroadcasterOnly: false,
                OriginalTemplate: "$(touser) updated stream title"),
            new ImportedCommandPlan(
                ItemKey: "command:banuser",
                Trigger: "banuser",
                ResponseTemplate: "/ban {target}",
                Aliases: [],
                PromoteToActionBlock: false,
                RequiredActionPermissionKey: BuiltInPermissionKeys.ModerationTimeout,
                BroadcasterOnly: true,
                OriginalTemplate: "/ban $(touser)"),
            new ImportedCommandPlan(
                ItemKey: "command:slowmode",
                Trigger: "slowmode",
                ResponseTemplate: "/slow 30",
                Aliases: [],
                PromoteToActionBlock: true,
                RequiredActionPermissionKey: BuiltInPermissionKeys.ModerationTimeout,
                BroadcasterOnly: false,
                OriginalTemplate: "/slow 30"),
        ],
        Timers:
        [
            new ImportedTimerPlan(
                ItemKey: "timer:discord",
                PoolName: "Community",
                MessageTemplate: "Join {channel} Discord!",
                IntervalSeconds: 600,
                OriginalTemplate: "Join $(channel) Discord!"),
        ],
        Counters: [new ImportedCounterPlan("counter:deaths", "deaths", 7)],
        Quotes: [new ImportedQuotePlan("quote:1", "Always test your imports.", "Mod")],
        Secrets:
        [
            new ImportedSecretPlan(
                ItemKey: "secret:weather_api_key",
                SecretName: "weather_api_key",
                PlaintextValue: secretPlaintext,
                AllowedHostPatterns: ["api.weather.example"],
                SourceCommandTrigger: "weather"),
        ],
        Viewers: [],
        Ranks: [],
        KeyValues: [],
        ActionBlocks: [],
        Diagnostics:
        [
            new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.StreamerBotCSharpReview,
                "Execute C# Code sub-action requires manual broadcaster review before enabling.",
                SourceKey: "action:csharp-1",
                SourceFragment: "CPH.SendMessage(\"hello\");"),
            new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Warning,
                BotMigrationDiagnosticCode.PrivilegedSlashCommand,
                "Slash command requires explicit permission review.",
                SourceKey: "command:banuser"),
            new BotMigrationDiagnostic(
                MigrationDiagnosticSeverity.Info,
                BotMigrationDiagnosticCode.LegacyTagNotice,
                "Converted $(touser) to {target}.",
                SourceKey: "command:title"),
        ],
        SkippedTables: []);

    /// <summary>
    /// Builds a minimal preview plan for raw text paste verification.
    /// </summary>
    /// <returns>The stub <see cref="BotMigrationPlan"/>.</returns>
    private static BotMigrationPlan CreateMinimalPreviewPlan() => new(
        Source: LegacyBotSource.StreamerBot,
        SourceLabel: "Streamer.bot (SBAE)",
        Commands: [],
        Timers: [],
        Counters: [],
        Quotes: [],
        Secrets: [],
        Viewers: [],
        Ranks: [],
        KeyValues: [],
        ActionBlocks: [],
        Diagnostics: [],
        SkippedTables: []);

    /// <summary>
    /// Locates the repository's <c>StreamActions.Core/locales</c> directory from the test runner base path.
    /// </summary>
    /// <returns>The absolute path to the locales directory.</returns>
    private static string LocateCoreLocalesDirectory()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "StreamActions.Core", "locales");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate StreamActions.Core/locales from AppContext.BaseDirectory.");
    }

    /// <summary>
    /// Builds a real <see cref="StreamActionsLocalizer"/> service provider backed by <paramref name="localesDirectory"/>.
    /// </summary>
    /// <param name="localesDirectory">The locales directory path.</param>
    /// <returns>The built <see cref="ServiceProvider"/>.</returns>
    private static ServiceProvider BuildRealLocalizerProvider(string localesDirectory)
    {
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        _ = services.AddSingleton(Options.Create(new CoreLocalizationOptions
        {
            LocalesDirectory = localesDirectory,
            DefaultCulture = "en-US",
        }));
        _ = services.AddSingleton(static sp => new StreamActionsLocalizer(
            sp.GetRequiredService<HybridCache>(),
            sp.GetRequiredService<IOptions<CoreLocalizationOptions>>(),
            NullLogger<StreamActionsLocalizer>.Instance));
        _ = services.AddSingleton<IStreamActionsLocalizer>(static sp => sp.GetRequiredService<StreamActionsLocalizer>());
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Stub <see cref="IBotMigrationService"/> recording preview requests and commit options.
    /// </summary>
    /// <param name="planToReturn">The plan returned by <see cref="PreviewAsync"/>.</param>
    private sealed class StubBotMigrationService(BotMigrationPlan planToReturn) : IBotMigrationService
    {
        /// <summary>
        /// Gets the last preview request received.
        /// </summary>
        public BotMigrationRequest? LastPreviewRequest { get; private set; }

        /// <summary>
        /// Gets the workspace identifier passed to the last commit call.
        /// </summary>
        public Guid? LastCommitWorkspaceId { get; private set; }

        /// <summary>
        /// Gets the options passed to the last commit call.
        /// </summary>
        public BotMigrationCommitOptions? LastCommitOptions { get; private set; }

        /// <inheritdoc />
        public ValueTask<BotMigrationPlan> PreviewAsync(
            BotMigrationRequest request,
            CancellationToken cancellationToken = default)
        {
            this.LastPreviewRequest = request;
            return ValueTask.FromResult(planToReturn);
        }

        /// <inheritdoc />
        public ValueTask<BotMigrationCommitResult> CommitAsync(
            Guid workspaceId,
            BotMigrationPlan plan,
            BotMigrationCommitOptions options,
            CancellationToken cancellationToken = default)
        {
            this.LastCommitWorkspaceId = workspaceId;
            this.LastCommitOptions = options;
            return ValueTask.FromResult(new BotMigrationCommitResult(
                CommandsImported: 2,
                CommandsSkipped: 1,
                TimersImported: 1,
                TimersSkipped: 0,
                CountersImported: 1,
                CountersSkipped: 0,
                QuotesImported: 0,
                QuotesSkipped: 1,
                SecretsImported: 1,
                SecretsSkipped: 0,
                ViewersImported: 0,
                ViewersSkipped: 0,
                RanksImported: 0,
                RanksSkipped: 0,
                KeyValuesImported: 0,
                KeyValuesSkipped: 0,
                ActionBlocksImported: 0,
                ActionBlocksSkipped: 0,
                Diagnostics: []));
        }
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> returning a fixed principal.
    /// </summary>
    /// <param name="principal">The claims principal.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> exposing one active workspace.
    /// </summary>
    /// <param name="active">The active accessible workspace.</param>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace active) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => active.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => active;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [active];

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(active.Workspace.Id == workspaceId);
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> returning fixed settings.
    /// </summary>
    /// <param name="settings">Initial settings instance.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Permission service stub granting a fixed set of permission keys.
    /// </summary>
    /// <param name="allowedKeys">Allowed permission keys.</param>
    private sealed class StubPermissionService(IReadOnlyCollection<string> allowedKeys) : IPermissionService
    {
        /// <summary>
        /// Allowed permission key set.
        /// </summary>
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool ok = this._allowed.Contains(permissionKey);
            return ValueTask.FromResult(new PermissionEvaluationResult(ok, ok ? PermissionState.Allow : PermissionState.Deny, "Stub"));
        }

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(
            Guid workspaceId,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(
            Guid workspaceId,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    #endregion
}
