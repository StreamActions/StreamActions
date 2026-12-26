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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using StreamActions.Daemon;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using System.Net;
using System.Security.Claims;
using System.Xml.Linq;
using Xunit;
using SearchPage = StreamActions.Web.Components.Pages.Search;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Targeted bUnit, unit, and integration tests covering Global Search UI and providers,
/// <see cref="DataTableGrid{TItem}"/> responsive infinite scroll and mobile cards,
/// <see cref="MainLayout"/> credential/update banners and workspace switcher styling,
/// SignalR/Circuit bounds, <see cref="IPlatformUiModule.MapEndpoints"/>, and CSS design-system invariants.
/// </summary>
public sealed class ShellComponentsAndSearchTests
{
    #region GlobalSearchBar

    [Fact]
    [Trait("Member", "GlobalSearchBar")]
    public void GlobalSearchBar_WhenUnauthenticated_RendersNothing()
    {
        ClaimsPrincipal anonymous = new(new ClaimsIdentity());

        using BunitContext context = new();
        _ = context.AddAuthorization().SetNotAuthorized();
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(anonymous));

        IRenderedComponent<GlobalSearchBar> bar = context.Render<GlobalSearchBar>();

        _ = bar.FindAll("[data-global-search-bar='true']").Should().BeEmpty();
        _ = bar.Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "GlobalSearchBar")]
    public async Task GlobalSearchBar_WhenAuthenticated_ShowsLiveSuggestionsTogglesMobileOverlayAndNavigatesOnSubmit()
    {
        Guid workspaceId = Guid.NewGuid();
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "Broadcaster", IsRoot = false };
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = user.Id,
            Name = "AlphaStream",
            PrimaryPlatformId = "twitch",
        };
        AccessibleWorkspace accessible = new(workspace, true, []);

        IWorkspaceSearchProvider[] providers =
        [
            new CommandsSearchProvider(new StubCommandRepository(
                workspaceId,
                [new CustomCommand { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Trigger = "!uptime", IsEnabled = true }])),
        ];
        GlobalSearchService searchService = new(providers, new AllowAllPermissionService());

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("Broadcaster").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = context.Services.AddSingleton<IGlobalSearchService>(searchService);

        IRenderedComponent<GlobalSearchBar> bar = context.Render<GlobalSearchBar>();

        _ = bar.Find("[data-global-search-bar='true']").Should().NotBeNull();
        _ = bar.Find("[data-global-search-input='true']").Should().NotBeNull();
        _ = bar.Find("[data-search-mobile-open='true']").Should().NotBeNull();

        await bar.InvokeAsync(() => bar.Find("[data-global-search-input='true']").InputAsync(new ChangeEventArgs { Value = "uptime" }));

        _ = bar.Find("[data-global-search-suggestions='true']").Should().NotBeNull();
        AngleSharp.Dom.IElement hit = bar.Find("[data-global-search-hit='true']");
        _ = hit.TextContent.Should().Contain("!uptime");
        _ = hit.QuerySelector(".sa-breadcrumbs")?.TextContent
            .Should().Be("AlphaStream > Commands > Custom Commands > !uptime");

        await bar.ClickElementAsync("[data-search-mobile-open='true']");
        _ = bar.Find("[data-search-mobile-overlay='true']").Should().NotBeNull();
        _ = bar.Find("[data-global-search-overlay-input='true']").Should().NotBeNull();

        await bar.ClickElementAsync("[data-search-mobile-close='true']");
        _ = bar.FindAll("[data-search-mobile-overlay='true']").Should().BeEmpty();

        await bar.InvokeAsync(() => bar.Find("form.sa-search-bar-desktop-form").SubmitAsync());

        NavigationManager navigation = context.Services.GetRequiredService<NavigationManager>();
        _ = navigation.Uri.Should().EndWith("/search?q=uptime");
    }

    #endregion

    #region Search

    [Fact]
    [Trait("Member", "Search")]
    public async Task SearchPage_FiltersByCategoryPillsFormatsBreadcrumbsAndHidesRootResultsFromNonRoot()
    {
        Guid workspaceId = Guid.NewGuid();
        PanelUser nonRootUser = new() { Id = Guid.NewGuid(), DisplayName = "Editor", IsRoot = false };
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootAdmin", IsRoot = true };
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = nonRootUser.Id,
            Name = "CreatorHub",
            PrimaryPlatformId = "twitch",
        };
        AccessibleWorkspace accessible = new(workspace, true, []);

        StubGlobalSearchService stubSearch = new(
        [
            new GlobalSearchResult(
                new WorkspaceSearchResultItem(
                    "navigation",
                    "Moderation",
                    "Engagement (/moderation)",
                    "/moderation",
                    "shield",
                    "Pages",
                    8.0d,
                    ["Pages", "Engagement", "Moderation"],
                    BuiltInPermissionKeys.UiModerationManage,
                    false),
                "CreatorHub > Pages > Engagement > Moderation",
                "Pages"),
            new GlobalSearchResult(
                new WorkspaceSearchResultItem(
                    "settings",
                    "Moderation Filters & Shields",
                    "Automated link, caps, spam filters",
                    "/moderation",
                    "sliders",
                    "Settings",
                    5.0d,
                    ["Settings", "Moderation Filters & Shields"],
                    BuiltInPermissionKeys.UiModerationManage,
                    false),
                "CreatorHub > Settings > Moderation Filters & Shields",
                "Settings"),
            new GlobalSearchResult(
                new WorkspaceSearchResultItem(
                    "commands",
                    "!discord",
                    "Custom Command (Enabled)",
                    "/commands?q=%21discord",
                    "terminal",
                    "Commands",
                    9.0d,
                    ["Commands", "Custom Commands", "!discord"],
                    BuiltInPermissionKeys.UiCommandsView,
                    false),
                "CreatorHub > Commands > Custom Commands > !discord",
                "Commands"),
            new GlobalSearchResult(
                new WorkspaceSearchResultItem(
                    "settings",
                    "Global Authentication & OIDC Policy",
                    "Instance-wide login MFA and OIDC providers",
                    "/admin/auth",
                    "sliders",
                    "Root Admin",
                    7.0d,
                    ["Root Admin", "Global Authentication & OIDC Policy"],
                    null,
                    true),
                "ROOT > Root Admin > Global Authentication & OIDC Policy",
                "Root Admin"),
        ]);

        // 1. Non-Root user sees 7 standard pills, no Root Admin pill, and zero Root Admin results.
        using BunitContext nonRootContext = new();
        _ = nonRootContext.AddAuthorization().SetAuthorized("Editor").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = nonRootContext.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(nonRootUser)));
        _ = nonRootContext.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = nonRootContext.Services.AddSingleton<IGlobalSearchService>(stubSearch);

        NavigationManager nonRootNav = nonRootContext.Services.GetRequiredService<NavigationManager>();
        nonRootNav.NavigateTo(nonRootNav.GetUriWithQueryParameter("q", "mod"));

        IRenderedComponent<SearchPage> nonRootPage = nonRootContext.Render<SearchPage>();

        string[] expectedStandardPills =
        [
            "All",
            "Pages",
            "Settings",
            "Commands",
            "Viewers & Moderators",
            "Virtual Files & DataStore",
            "Permissions",
        ];
        List<string> renderedNonRootPills = [.. nonRootPage.FindAll("[data-search-filter-pill]").Select(static el => el.GetAttribute("data-search-filter-pill")!)];
        _ = renderedNonRootPills.Should().Equal(expectedStandardPills);
        _ = nonRootPage.FindAll("[data-search-filter-pill='Root Admin']").Should().BeEmpty();
        _ = nonRootPage.FindAll("[data-search-result-row='true']").Should().HaveCount(3);
        _ = nonRootPage.Markup.Should().NotContain("Global Authentication & OIDC Policy");

        List<string> breadcrumbs = [.. nonRootPage.FindAll("[data-search-breadcrumb='true']").Select(static el => el.TextContent)];
        _ = breadcrumbs.Should().Contain("CreatorHub > Pages > Engagement > Moderation");
        _ = breadcrumbs.Should().Contain("CreatorHub > Commands > Custom Commands > !discord");

        // Clicking "Commands" filter pill restricts rows to Commands only.
        await nonRootPage.ClickElementAsync("[data-search-filter-pill='Commands']");
        IReadOnlyList<AngleSharp.Dom.IElement> commandRows = nonRootPage.FindAll("[data-search-result-row='true']");
        _ = commandRows.Should().ContainSingle();
        _ = commandRows[0].TextContent.Should().Contain("!discord");

        // 2. Root user sees the Root Admin pill and ROOT > ... results when filtered.
        using BunitContext rootContext = new();
        _ = rootContext.AddAuthorization().SetAuthorized("RootAdmin").SetPolicies(AuthClaims.PanelAuthenticatedPolicy, AuthClaims.RootOnlyPolicy);
        _ = rootContext.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
        _ = rootContext.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = rootContext.Services.AddSingleton<IGlobalSearchService>(stubSearch);

        NavigationManager rootNav = rootContext.Services.GetRequiredService<NavigationManager>();
        rootNav.NavigateTo(rootNav.GetUriWithQueryParameter("q", "oidc"));

        IRenderedComponent<SearchPage> rootPage = rootContext.Render<SearchPage>();

        _ = rootPage.Find("[data-search-filter-pill='Root Admin']").Should().NotBeNull();
        await rootPage.ClickElementAsync("[data-search-filter-pill='Root Admin']");
        IReadOnlyList<AngleSharp.Dom.IElement> rootRows = rootPage.FindAll("[data-search-result-row='true']");
        _ = rootRows.Should().ContainSingle();
        _ = rootRows[0].TextContent.Should().Contain("ROOT > Root Admin > Global Authentication & OIDC Policy");
    }

    #endregion

    #region SearchProviders

    [Fact]
    [Trait("Member", "NavigationSearchProvider")]
    public async Task NavigationSearchProvider_IndexesCorePagesPlatformModulesByRoleAndRootPagesConditionally()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        StubWorkspaceStore workspaceStore = new(
        [
            new WorkspacePlatform
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                PlatformId = "twitch",
                Role = PlatformRole.SimulcastPeer,
            },
        ]);

        NavigationSearchProvider provider = new([new RoleAwarePlatformUiModule()], workspaceStore);

        // Matches core navigation ("Moderation"), simulcast peer role module ("Simulcast Feed"), and excludes Root when IncludeRootScope is false.
        IReadOnlyList<WorkspaceSearchResultItem> moderationHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "moderation", IncludeRootScope: false),
            ct);
        _ = moderationHits.Should().Contain(static hit =>
            hit.Route == "/moderation"
            && hit.Category == "Pages"
            && !hit.IsRootScope);

        IReadOnlyList<WorkspaceSearchResultItem> roleHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "simulcast", IncludeRootScope: false),
            ct);
        _ = roleHits.Should().ContainSingle(static hit =>
            hit.Title == "Simulcast Feed"
            && hit.Route == "/twitch/simulcast");

        IReadOnlyList<WorkspaceSearchResultItem> hiddenRootHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "Global Permissions", IncludeRootScope: false),
            ct);
        _ = hiddenRootHits.Should().BeEmpty();

        IReadOnlyList<WorkspaceSearchResultItem> visibleRootHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "Global Permissions", IncludeRootScope: true),
            ct);
        _ = visibleRootHits.Should().ContainSingle(static hit =>
            hit.Route == "/admin/global-permissions"
            && hit.Category == "Root Admin"
            && hit.IsRootScope);
    }

    [Fact]
    [Trait("Member", "SettingsSearchProvider")]
    public async Task SettingsSearchProvider_IndexesWorkspacePlatformAndRootSettingsBasedOnScope()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        SettingsSearchProvider provider = new();

        IReadOnlyList<WorkspaceSearchResultItem> platformSettings = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "oauth", IncludeRootScope: false),
            ct);
        _ = platformSettings.Should().ContainSingle(static hit =>
            hit.Title == "Connected Platforms & OAuth"
            && hit.Route == "/workspace/platforms"
            && hit.Category == "Settings"
            && !hit.IsRootScope);

        IReadOnlyList<WorkspaceSearchResultItem> nonRootOidc = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "oidc", IncludeRootScope: false),
            ct);
        _ = nonRootOidc.Should().BeEmpty();

        IReadOnlyList<WorkspaceSearchResultItem> rootOidc = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "oidc", IncludeRootScope: true),
            ct);
        _ = rootOidc.Should().ContainSingle(static hit =>
            hit.Route == "/admin/auth"
            && hit.Category == "Root Admin"
            && hit.IsRootScope);
    }

    [Fact]
    [Trait("Member", "CommandsSearchProvider")]
    public async Task CommandsSearchProvider_MatchesTriggerAliasesAndCountersAcrossWorkspaceCommands()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        StubCommandRepository commandRepository = new(
            workspaceId,
            [
                new CustomCommand
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspaceId,
                    Trigger = "!discord",
                    AliasesJson = "[\"!socials\",\"!community\"]",
                    IsEnabled = true,
                },
                new CustomCommand
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspaceId,
                    Trigger = "!deaths",
                    BoundCounterName = "boss_deaths_counter",
                    IsEnabled = false,
                },
            ]);

        CommandsSearchProvider provider = new(commandRepository);

        IReadOnlyList<WorkspaceSearchResultItem> triggerHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "!discord"),
            ct);
        _ = triggerHits.Should().ContainSingle(static hit =>
            hit.Title == "!discord"
            && hit.Subtitle == "Custom Command (Enabled)"
            && hit.Route == "/commands?q=%21discord"
            && hit.Category == "Commands");

        IReadOnlyList<WorkspaceSearchResultItem> aliasHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "socials"),
            ct);
        _ = aliasHits.Should().ContainSingle(static hit => hit.Title == "!discord");

        IReadOnlyList<WorkspaceSearchResultItem> counterHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "boss_deaths"),
            ct);
        _ = counterHits.Should().ContainSingle(static hit =>
            hit.Title == "!deaths"
            && hit.Subtitle == "Custom Command (Disabled)");
    }

    [Fact]
    [Trait("Member", "CommandsSearchProvider")]
    public async Task CommandsSearchProvider_MatchesCustomCommandRoutineTextWithoutSecretsAndBuiltInCommands()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();

        StubCommandRepository commandRepository = new(
            workspaceId,
            [
                new CustomCommand
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspaceId,
                    Trigger = "!community",
                    RoutineJson = CommandRoutine.FromPlainText("Join our welcoming Discord hangout!").ToJson(),
                    IsEnabled = true,
                },
                new CustomCommand
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = workspaceId,
                    Trigger = "!webhook",
                    RoutineJson = "{\"steps\":[{\"$type\":\"http.request\",\"headers\":{\"Authorization\":\"Bearer hidden_token_987\"}},{\"$type\":\"chat.send\",\"message\":\"Authorization: Bearer inline_secret_456\"}]}",
                    IsEnabled = true,
                },
            ]);

        BuiltInCommandRegistry builtInRegistry = new(
        [
            new StubBuiltInCommandHandler(
                commandId: "bot.command",
                defaultSubCommandTrigger: "command",
                optionalTopLevelTriggers: [],
                requiredPermissionKey: BuiltInPermissionKeys.UiCommandsEdit),
            new StubTopLevelBuiltInCommandHandler(),
        ]);

        CommandsSearchProvider provider = new(commandRepository, builtInRegistry);

        // 1. Custom command response/routine text matches without exposing routine text or secrets.
        IReadOnlyList<WorkspaceSearchResultItem> routineHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "hangout"),
            ct);
        _ = routineHits.Should().ContainSingle(static hit =>
            hit.Title == "!community"
            && hit.Subtitle == "Custom Command (Enabled)"
            && hit.Category == "Commands"
            && hit.Route == "/commands?q=%21community");

        IReadOnlyList<WorkspaceSearchResultItem> hiddenStepSecretHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "hidden_token_987"),
            ct);
        _ = hiddenStepSecretHits.Should().BeEmpty();

        IReadOnlyList<WorkspaceSearchResultItem> inlineSecretHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "inline_secret_456"),
            ct);
        _ = inlineSecretHits.Should().BeEmpty();

        // 2. Built-in command matches by subcommand alias, name, and description, with handler permission.
        IReadOnlyList<WorkspaceSearchResultItem> builtInSubHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "cmd"),
            ct);
        WorkspaceSearchResultItem builtInSubHit = builtInSubHits.Should().ContainSingle().Subject;
        _ = builtInSubHit.Title.Should().Be("!bot command");
        _ = builtInSubHit.Category.Should().Be("Commands");
        _ = builtInSubHit.Route.Should().Be("/commands?tab=builtin&q=%21bot%20command");
        _ = builtInSubHit.RequiredPermission.Should().Be(BuiltInPermissionKeys.UiCommandsEdit);
        _ = builtInSubHit.IsRootScope.Should().BeFalse();
        _ = builtInSubHit.BreadcrumbSegments.Should().Equal("Commands", "Built-In Commands", "!bot command");

        IReadOnlyList<WorkspaceSearchResultItem> builtInNameHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "bot.command"),
            ct);
        _ = builtInNameHits.Should().ContainSingle(static hit => hit.Title == "!bot command");

        // 3. Built-in command with top-level trigger and no explicit permission falls back to UiCommandsView.
        IReadOnlyList<WorkspaceSearchResultItem> builtInDescriptionHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "viewer poll"),
            ct);
        WorkspaceSearchResultItem builtInDescHit = builtInDescriptionHits.Should().ContainSingle().Subject;
        _ = builtInDescHit.Title.Should().Be("!poll");
        _ = builtInDescHit.Category.Should().Be("Commands");
        _ = builtInDescHit.Route.Should().Be("/commands?tab=builtin&q=%21poll");
        _ = builtInDescHit.RequiredPermission.Should().Be(BuiltInPermissionKeys.UiCommandsView);
        _ = builtInDescHit.IsRootScope.Should().BeFalse();
        _ = builtInDescHit.BreadcrumbSegments.Should().Equal("Commands", "Built-In Commands", "!poll");
    }

    [Fact]
    [Trait("Member", "ViewersAndPermissionsSearchProvider")]
    public async Task ViewersAndPermissionsSearchProvider_IndexesGroupsMembersAndRegisteredPermissionKeys()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid modGroupId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Stream",
            PrimaryPlatformId = "twitch",
        };
        InMemoryTestPermissionStore permStore = new(workspace);
        permStore.WorkspaceGroups.Add(new PermissionGroup
        {
            Id = modGroupId,
            WorkspaceId = workspaceId,
            Name = "Channel Moderators",
            MappedPlatformDesignation = "moderator",
        });
        permStore.GroupMembers.Add(new PermissionGroupMember
        {
            Id = Guid.NewGuid(),
            GroupId = modGroupId,
            PlatformId = "twitch",
            PlatformUserId = "42001",
            LastKnownUsername = "AliceMod",
        });

        PermissionRegistry registry = new();
        ViewersAndPermissionsSearchProvider provider = new(permStore, registry);

        IReadOnlyList<WorkspaceSearchResultItem> groupHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "Channel Moderators"),
            ct);
        _ = groupHits.Should().Contain(static hit =>
            hit.Title == "Channel Moderators"
            && hit.Category == "Permissions"
            && hit.Route == "/permissions");

        IReadOnlyList<WorkspaceSearchResultItem> viewerHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "AliceMod"),
            ct);
        _ = viewerHits.Should().ContainSingle(static hit =>
            hit.Title == "AliceMod"
            && hit.Category == "Viewers & Moderators"
            && hit.Subtitle!.Contains("42001", StringComparison.Ordinal));

        IReadOnlyList<WorkspaceSearchResultItem> keyHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, BuiltInPermissionKeys.UiCommandsView),
            ct);
        _ = keyHits.Should().ContainSingle(static hit =>
            hit.Subtitle == BuiltInPermissionKeys.UiCommandsView
            && hit.Category == "Permissions");
    }

    [Fact]
    [Trait("Member", "DataStoreSearchProvider")]
    public async Task DataStoreSearchProvider_IndexesVirtualTextFilesAndKeyValueEntries()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        StubScopedKeyValueStore kvStore = new(
            datastoreKeys: ["raid_count", "theme_banner"],
            virtualFileKeys: ["welcome.txt", "rules.txt"]);

        DataStoreSearchProvider provider = new(kvStore);

        IReadOnlyList<WorkspaceSearchResultItem> fileHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, ".txt"),
            ct);
        _ = fileHits.Should().HaveCount(2);
        _ = fileHits.Should().Contain(static hit =>
            hit.Title == "welcome.txt"
            && hit.Route == "/scripts"
            && hit.Category == "Virtual Files & DataStore"
            && hit.Subtitle == "Virtual Files (scripts/files)");

        IReadOnlyList<WorkspaceSearchResultItem> kvHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "raid_count"),
            ct);
        _ = kvHits.Should().ContainSingle(static hit =>
            hit.Title == "raid_count"
            && hit.Route == "/datastore"
            && hit.Category == "Virtual Files & DataStore"
            && hit.Subtitle == "DataStore (default/default)");
    }

    #endregion

    #region DataTableGrid

    [Fact]
    [Trait("Member", "DataTableGrid")]
    public void DataTableGrid_WhenShowAllAndMobileCardTemplateProvided_UsesInfiniteScrollCssRendersMobileCardsAndLocalizesControls()
    {
        IReadOnlyList<string> items = ["Alpha", "Beta", "Gamma"];
        StubStringLocalizer localizer = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["core:ui.grid.showLabel"] = "Display",
            ["core:ui.grid.entriesLabel"] = "rows",
            ["core:ui.grid.allOption"] = "Everything",
            ["core:ui.grid.searchLabel"] = "Find:",
            ["core:ui.grid.searchPlaceholder"] = "Type to filter...",
            ["core:ui.grid.showingAllFormat"] = "Displaying all {0} items",
        });

        using BunitContext context = new();
        _ = context.Services.AddSingleton<IStringLocalizer>(localizer);

        IRenderedComponent<DataTableGrid<string>> grid = context.Render<DataTableGrid<string>>(parameters => parameters
            .Add(p => p.GridId, "test-grid")
            .Add(p => p.Items, items)
            .Add(p => p.PageSize, PagedRequest.ShowAllPageSize)
            .Add(p => p.HeaderContent, builder => builder.AddMarkupContent(0, "<tr><th>Name</th></tr>"))
            .Add(p => p.RowTemplate, item => builder => builder.AddMarkupContent(0, $"<tr><td>{item}</td></tr>"))
            .Add(p => p.MobileCardTemplate, item => builder => builder.AddMarkupContent(0, $"<span class='card-val'>{item}</span>")));

        AngleSharp.Dom.IElement tableContainer = grid.Find(".sa-datatable-table-container");
        _ = tableContainer.ClassList.Should().Contain("sa-datatable-scroll-infinite");
        _ = tableContainer.GetAttribute("data-datatable-infinite-scroll").Should().Be("true");
        _ = tableContainer.GetAttribute("style").Should().BeNull();
        _ = grid.Markup.Should().NotContain("max-height");

        AngleSharp.Dom.IElement mobileCardsContainer = grid.Find(".sa-datatable-mobile-cards");
        _ = mobileCardsContainer.QuerySelectorAll(".sa-datatable-mobile-card").Should().HaveCount(3);
        _ = mobileCardsContainer.TextContent.Should().Contain("Alpha").And.Contain("Beta").And.Contain("Gamma");

        _ = grid.Find("[data-datatable-controls='true']").TextContent
            .Should().Contain("Display")
            .And.Contain("rows")
            .And.Contain("Everything")
            .And.Contain("Find:");
        _ = grid.Find("[data-datatable-search='true']").GetAttribute("placeholder").Should().Be("Type to filter...");
        _ = grid.Find("[data-datatable-status='true']").TextContent.Should().Contain("Displaying all 3 items");
    }

    #endregion

    #region MainLayout

    [Fact]
    [Trait("Member", "MainLayout")]
    public void MainLayout_PluginUpdateBanner_IsShownForRootAndHiddenForStandardUser()
    {
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        PanelUser standardUser = new() { Id = Guid.NewGuid(), DisplayName = "Member", IsRoot = false, IsGlobalAdmin = false };
        StubPluginUpdateScanner scanner = new([new AvailablePluginUpdate("sample.plugin", "1.0.0", "2.0.0")]);

        // Root/GlobalAdmin sees the update banner.
        using BunitContext rootContext = CreateMainLayoutBunitContext(
            rootUser,
            scanner: scanner);
        IRenderedComponent<MainLayout> rootLayout = rootContext.Render<MainLayout>();

        AngleSharp.Dom.IElement banner = rootLayout.Find("[data-plugin-updates-banner='true']");
        _ = banner.TextContent.Should().Contain("1 plugin update(s) available.");
        _ = banner.QuerySelector("a[href='/admin/plugins']").Should().NotBeNull();

        rootLayout.Find("[data-plugin-updates-dismiss='true']").Click();
        _ = rootLayout.FindAll("[data-plugin-updates-banner='true']").Should().BeEmpty();

        // Standard non-Root user never sees the plugin update banner.
        using BunitContext memberContext = CreateMainLayoutBunitContext(
            standardUser,
            scanner: scanner);
        IRenderedComponent<MainLayout> memberLayout = memberContext.Render<MainLayout>();

        _ = memberLayout.FindAll("[data-plugin-updates-banner='true']").Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "MainLayout")]
    public void MainLayout_RendersScopeDriftKeyRingMismatchBannersAndReauthWorkspaceOptionWithoutInlineStyles()
    {
        Guid activeWorkspaceId = Guid.NewGuid();
        Guid reauthWorkspaceId = Guid.NewGuid();
        PanelUser owner = new() { Id = Guid.NewGuid(), DisplayName = "Broadcaster", IsRoot = false };
        Workspace activeWs = new()
        {
            Id = activeWorkspaceId,
            OwnerUserId = owner.Id,
            Name = "PrimaryChan",
            PrimaryPlatformId = "twitch",
        };
        Workspace reauthWs = new()
        {
            Id = reauthWorkspaceId,
            OwnerUserId = owner.Id,
            Name = "ProtectedChan",
            PrimaryPlatformId = "twitch",
        };

        AccessibleWorkspace activeAccessible = new(activeWs, true, [], WorkspaceSessionAuthStatus.Ready);
        AccessibleWorkspace reauthAccessible = new(
            reauthWs,
            false,
            [],
            WorkspaceSessionAuthStatus.RequiresOidcReauth,
            RequiredOidcProviderSlug: "corp-sso");

        StubCredentialStore credentialStore = new(
            credentials:
            [
                new PlatformCredential
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = activeWorkspaceId,
                    PlatformId = "youtube",
                    TokenRole = TokenRole.Broadcaster,
                    Status = CredentialStatus.KeyRingMismatchRequiresReauth,
                },
                new PlatformCredential
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = activeWorkspaceId,
                    PlatformId = "twitch",
                    TokenRole = TokenRole.Broadcaster,
                    Status = CredentialStatus.Active,
                },
            ],
            tokens: new Dictionary<(Guid, string, TokenRole), (CredentialStatus, PlatformTokenPayload?)>
            {
                [(activeWorkspaceId, "twitch", TokenRole.Broadcaster)] = (
                    CredentialStatus.Active,
                    new PlatformTokenPayload("tok", Scopes: ["chat:read"])),
            });

        StubScopeDriftDetector driftDetector = new(new Dictionary<string, ScopeDriftReport>(StringComparer.OrdinalIgnoreCase)
        {
            ["twitch"] = new ScopeDriftReport(
                PlatformId: "twitch",
                GrantedScopes: ["chat:read"],
                RequiredScopes: ["chat:read", "moderator:manage:banned_users"],
                MissingScopes: ["moderator:manage:banned_users"],
                UpgradeScopesUnion: ["chat:read", "moderator:manage:banned_users"]),
        });

        MultiWorkspaceSessionContext workspaceSession = new(activeAccessible, [activeAccessible, reauthAccessible]);

        using BunitContext context = CreateMainLayoutBunitContext(
            owner,
            workspaceSession: workspaceSession,
            credentialStore: credentialStore,
            scopeDriftDetector: driftDetector);

        IRenderedComponent<MainLayout> layout = context.Render<MainLayout>();

        AngleSharp.Dom.IElement mismatchBanner = layout.Find("[data-keyring-mismatch-banner='true']");
        _ = mismatchBanner.TextContent.Should().Contain("youtube");
        _ = mismatchBanner.QuerySelector("a[href='/workspace/platforms']").Should().NotBeNull();

        AngleSharp.Dom.IElement missingScopesBanner = layout.Find("[data-missing-scopes-banner='true']");
        _ = missingScopesBanner.TextContent.Should().Contain("twitch").And.Contain("moderator:manage:banned_users");
        _ = missingScopesBanner.QuerySelector("a[href='/workspace/platforms']").Should().NotBeNull();

        AngleSharp.Dom.IElement switcher = layout.Find("[data-workspace-switcher='true']");
        AngleSharp.Dom.IElement reauthOption = switcher.QuerySelector($"option[value='{reauthWorkspaceId:D}']")!;
        _ = reauthOption.Should().NotBeNull();
        _ = reauthOption.ClassList.Should().Contain("workspace-option-reauth");
        _ = reauthOption.TextContent.Should().Contain("(reauthenticate)");
        _ = layout.FindAll("[style]").Should().BeEmpty();
        _ = layout.Markup.Should().NotContain("style=");
    }

    #endregion

    #region RuntimeWiringAndCssDesignSystem

    [Fact]
    [Trait("Member", "MapStreamActionsWeb")]
    public async Task RuntimeWiringAndCssDesignSystem_VerifiesSignalRBoundsModuleEndpointMappingCssPrimitivesAndZeroThirdPartyUiPackages()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempShellDirs dirs = new();
        TrackingPlatformUiModule trackingModule = new();

        using ShellWiringWebApplicationFactory factory = new(dirs, trackingModule);

        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        // 1. SignalR & Blazor Circuit bounds.
        IOptions<HubOptions> hubOptions = factory.Services.GetRequiredService<IOptions<HubOptions>>();
        _ = hubOptions.Value.MaximumReceiveMessageSize.Should().Be(32 * 1024);

        IOptions<CircuitOptions> circuitOptions = factory.Services.GetRequiredService<IOptions<CircuitOptions>>();
        _ = circuitOptions.Value.DisconnectedCircuitMaxRetained.Should().BeLessThanOrEqualTo(100);

        // 2. IPlatformUiModule.MapEndpoints invoked during MapStreamActionsWeb.
        _ = trackingModule.MapEndpointsCalled.Should().BeTrue();
        HttpResponseMessage moduleEndpointResp = await client.GetAsync(new Uri("/platform-module/ping", UriKind.Relative), ct);
        _ = moduleEndpointResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await moduleEndpointResp.Content.ReadAsStringAsync(ct)).Should().Be("module-ok");

        // 3. CSS design-system primitives across tokens.css, layout.css, and components.css.
        string tokensCss = await client.GetStringAsync(new Uri("/css/tokens.css", UriKind.Relative), ct);
        string layoutCss = await client.GetStringAsync(new Uri("/css/layout.css", UriKind.Relative), ct);
        string componentsCss = await client.GetStringAsync(new Uri("/css/components.css", UriKind.Relative), ct);
        string allCss = $"{tokensCss}\n{layoutCss}\n{componentsCss}";

        _ = tokensCss.Should().Contain("--sa-")
            .And.Contain("prefers-color-scheme")
            .And.Contain("44px");
        _ = layoutCss.Should().Contain("100dvh")
            .And.Contain("env(safe-area-inset-")
            .And.Contain("@container")
            .And.Contain("padding-inline");
        _ = componentsCss.Should().Contain("@media (pointer: coarse)")
            .And.Contain("margin-inline");
        _ = allCss.Should().Contain("--sa-");

        // 4. Zero third-party UI NuGet packages in StreamActions.Web.csproj.
        string repoRoot = FindRepoRoot();
        string webCsprojPath = Path.Combine(repoRoot, "StreamActions.Web", "StreamActions.Web.csproj");
        XDocument csproj = XDocument.Load(webCsprojPath);
        List<string> packageRefs =
        [
            .. csproj.Descendants("PackageReference")
                .Select(static el => el.Attribute("Include")?.Value ?? string.Empty)
                .Where(static name => !string.IsNullOrWhiteSpace(name)),
        ];

        string[] forbiddenUiPrefixes =
        [
            "MudBlazor",
            "Microsoft.FluentUI",
            "FluentUI",
            "BlazorBootstrap",
            "Bootstrap",
            "Tailwind",
            "Radzen",
            "Blazorise",
            "AntDesign",
            "Syncfusion",
            "Telerik",
        ];

        _ = packageRefs.Should().NotContain(pkg =>
            forbiddenUiPrefixes.Any(prefix => pkg.Contains(prefix, StringComparison.OrdinalIgnoreCase)));
    }

    #endregion

    /// <summary>
    /// Creates a configured <see cref="BunitContext"/> for testing <see cref="MainLayout"/> banners and workspace switcher.
    /// </summary>
    /// <param name="user">The authenticated panel user.</param>
    /// <param name="scanner">Optional plugin update scanner.</param>
    /// <param name="workspaceSession">Optional workspace session context.</param>
    /// <param name="credentialStore">Optional platform credential store.</param>
    /// <param name="scopeDriftDetector">Optional OAuth scope drift detector.</param>
    /// <returns>A configured <see cref="BunitContext"/>.</returns>
    private static BunitContext CreateMainLayoutBunitContext(
        PanelUser user,
        IPluginRepositoryUpdateScanner? scanner = null,
        IWorkspaceSessionContext? workspaceSession = null,
        IPlatformCredentialStore? credentialStore = null,
        IScopeDriftDetector? scopeDriftDetector = null)
    {
        BunitContext context = new();
        _ = user.IsRoot || user.IsGlobalAdmin
            ? context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy, AuthClaims.RootOrGlobalAdminPolicy)
            : context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);

        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(workspaceSession ?? new EmptyWorkspaceSessionContext());
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());

        if (scanner is not null)
        {
            _ = context.Services.AddSingleton(scanner);
        }

        if (credentialStore is not null)
        {
            _ = context.Services.AddSingleton(credentialStore);
        }

        if (scopeDriftDetector is not null)
        {
            _ = context.Services.AddSingleton(scopeDriftDetector);
        }

        return context;
    }

    /// <summary>
    /// Locates the repository root directory by walking upward from <see cref="AppContext.BaseDirectory"/>.
    /// </summary>
    /// <returns>The absolute repository root path.</returns>
    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "StreamActions.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate StreamActions.sln above test output directory.");
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> returning a fixed <see cref="ClaimsPrincipal"/>.
    /// </summary>
    /// <param name="principal">The claims principal to return.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="AntiforgeryStateProvider"/> returning a fixed test token.
    /// </summary>
    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        /// <inheritdoc />
        public override AntiforgeryRequestToken? GetAntiforgeryToken() =>
            new("stub-token", "__RequestVerificationToken");
    }

    /// <summary>
    /// Stub <see cref="IGlobalSearchService"/> filtering pre-seeded <see cref="GlobalSearchResult"/> entries.
    /// </summary>
    /// <param name="seededResults">The seeded search results.</param>
    private sealed class StubGlobalSearchService(IReadOnlyList<GlobalSearchResult> seededResults) : IGlobalSearchService
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<GlobalSearchResult>> SearchAsync(
            GlobalSearchRequest request,
            CancellationToken cancellationToken = default)
        {
            bool isRoot = AuthClaims.HasTrueClaim(request.User, AuthClaims.IsRootClaimType);
            string? filter = string.IsNullOrWhiteSpace(request.CategoryFilter)
                || string.Equals(request.CategoryFilter, "All", StringComparison.OrdinalIgnoreCase)
                ? null
                : request.CategoryFilter.Trim();

            IReadOnlyList<GlobalSearchResult> matches =
            [
                .. seededResults.Where(r =>
                    (!r.Item.IsRootScope || (isRoot && request.IncludeRootScope))
                    && (filter is null || string.Equals(r.CategoryBucket, filter, StringComparison.OrdinalIgnoreCase))),
            ];

            return ValueTask.FromResult(matches);
        }
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> with no workspaces.
    /// </summary>
    private sealed class EmptyWorkspaceSessionContext : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => null;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => null;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> exposing a single active workspace.
    /// </summary>
    /// <param name="workspace">The active accessible workspace.</param>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => workspace;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> exposing multiple accessible workspaces.
    /// </summary>
    /// <param name="activeWorkspace">The currently active workspace.</param>
    /// <param name="accessibleWorkspaces">All accessible workspaces.</param>
    private sealed class MultiWorkspaceSessionContext(
        AccessibleWorkspace activeWorkspace,
        IReadOnlyList<AccessibleWorkspace> accessibleWorkspaces) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => activeWorkspace.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => activeWorkspace;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => accessibleWorkspaces;

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> backed by an in-memory instance.
    /// </summary>
    /// <param name="initial">Initial settings snapshot.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the current settings snapshot.
        /// </summary>
        private InstanceSettings _current = initial;

        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._current);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this._current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IPluginRepositoryUpdateScanner"/> returning fixed available updates.
    /// </summary>
    /// <param name="updates">The available updates to return.</param>
    private sealed class StubPluginUpdateScanner(IReadOnlyList<AvailablePluginUpdate> updates) : IPluginRepositoryUpdateScanner
    {
        /// <inheritdoc />
        public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PluginUpdateAvailabilitySnapshot(updates, DateTimeOffset.UtcNow));
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing every permission check.
    /// </summary>
    private sealed class AllowAllPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "AllowAll"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="ICommandRepository"/> returning seeded custom commands for one workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="commands">The custom commands to return.</param>
    private sealed class StubCommandRepository(Guid workspaceId, IReadOnlyList<CustomCommand> commands) : ICommandRepository
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>(id == workspaceId ? commands : []);

        /// <inheritdoc />
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid id, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<CustomCommand?>(null);

        /// <inheritdoc />
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DeleteAsync(Guid id, Guid commandId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IBuiltInCommandHandler"/> with configurable metadata and subcommand aliases for search tests.
    /// </summary>
    /// <param name="commandId">The canonical command identifier.</param>
    /// <param name="defaultSubCommandTrigger">The default subcommand trigger.</param>
    /// <param name="optionalTopLevelTriggers">Optional top-level triggers.</param>
    /// <param name="requiredPermissionKey">Optional permission key required by the handler.</param>
    [Command("command", Aliases = ["cmd"], Description = "Manages workspace commands.")]
    private sealed class StubBuiltInCommandHandler(
        string commandId,
        string defaultSubCommandTrigger,
        IReadOnlyList<string> optionalTopLevelTriggers,
        string? requiredPermissionKey) : IBuiltInCommandHandler
    {
        /// <inheritdoc />
        public string CommandId => commandId;

        /// <inheritdoc />
        public string DefaultSubCommandTrigger => defaultSubCommandTrigger;

        /// <inheritdoc />
        public IReadOnlyList<string> OptionalTopLevelTriggers => optionalTopLevelTriggers;

        /// <inheritdoc />
        public string? RequiredPermissionKey => requiredPermissionKey;

        /// <inheritdoc />
        public ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IBuiltInCommandHandler"/> exposing a top-level trigger without a custom permission key.
    /// </summary>
    [Command("poll", Description = "Starts a viewer poll in chat.")]
    private sealed class StubTopLevelBuiltInCommandHandler : IBuiltInCommandHandler
    {
        /// <summary>
        /// Top-level trigger list exposed by this handler.
        /// </summary>
        private static readonly IReadOnlyList<string> _topLevelTriggers = ["poll"];

        /// <inheritdoc />
        public string CommandId => "bot.poll";

        /// <inheritdoc />
        public string DefaultSubCommandTrigger => "poll";

        /// <inheritdoc />
        public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

        /// <inheritdoc />
        public ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> returning fixed workspace platforms.
    /// </summary>
    /// <param name="platforms">The workspace platforms to return.</param>
    private sealed class StubWorkspaceStore(IReadOnlyList<WorkspacePlatform> platforms) : IWorkspaceStore
    {
        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(platforms);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Role-aware <see cref="IPlatformUiModule"/> returning distinct navigation items for <see cref="PlatformRole.SimulcastPeer"/>.
    /// </summary>
    private sealed class RoleAwarePlatformUiModule : IPlatformUiModule
    {
        /// <inheritdoc />
        public string PlatformId => "twitch";

        /// <inheritdoc />
        public string DisplayName => "Twitch";

        /// <inheritdoc />
        public IReadOnlyList<UiNavCategory> NavCategories =>
        [
            new UiNavCategory("twitch-primary", "Twitch Primary", Items: [new UiNavItem("Primary Dashboard", "/twitch/primary")]),
        ];

        /// <inheritdoc />
        public IReadOnlyList<UiNavCategory> GetNavigationCategories(PlatformRole activeRole) =>
            activeRole == PlatformRole.SimulcastPeer
                ? [new UiNavCategory("twitch-simulcast", "Twitch Simulcast", Items: [new UiNavItem("Simulcast Feed", "/twitch/simulcast")])]
                : this.NavCategories;
    }

    /// <summary>
    /// Custom <see cref="WebApplicationFactory{TEntryPoint}"/> configuring isolated directories and a tracking <see cref="IPlatformUiModule"/>.
    /// </summary>
    /// <param name="dirs">The temporary isolated directories.</param>
    /// <param name="trackingModule">The tracking platform UI module.</param>
    private sealed class ShellWiringWebApplicationFactory(
        TempShellDirs dirs,
        TrackingPlatformUiModule trackingModule) : WebApplicationFactory<Program>
    {
        /// <inheritdoc />
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.UseStaticWebAssets();
            _ = builder.UseSetting("NoWeb", "false");
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", dirs.ConfigDir);
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", dirs.DataDir);
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", dirs.LogDir);
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", dirs.PluginsDir);
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", dirs.BackupDir);
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", $"wiring-test-{Guid.NewGuid():N}");
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");
            _ = builder.ConfigureServices(services =>
                _ = services.AddSingleton<IPlatformUiModule>(trackingModule));
        }
    }

    /// <summary>
    /// Tracking <see cref="IPlatformUiModule"/> verifying <see cref="IPlatformUiModule.MapEndpoints"/> invocation.
    /// </summary>
    private sealed class TrackingPlatformUiModule : IPlatformUiModule
    {
        /// <summary>
        /// Gets a value indicating whether <see cref="MapEndpoints"/> was invoked.
        /// </summary>
        public bool MapEndpointsCalled { get; private set; }

        /// <inheritdoc />
        public string PlatformId => "tracking";

        /// <inheritdoc />
        public string DisplayName => "Tracking Module";

        /// <inheritdoc />
        public IReadOnlyList<UiNavCategory> NavCategories => [];

        /// <inheritdoc />
        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            this.MapEndpointsCalled = true;
            _ = endpoints.MapGet("/platform-module/ping", static () => Results.Text("module-ok"));
        }
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> supporting workspace groups and group members for search tests.
    /// </summary>
    /// <param name="ws">The workspace associated with this store.</param>
    private sealed class InMemoryTestPermissionStore(Workspace ws) : IPermissionStore
    {
        /// <summary>
        /// Gets the workspace permission groups.
        /// </summary>
        public List<PermissionGroup> WorkspaceGroups { get; } = [];

        /// <summary>
        /// Gets the permission group members.
        /// </summary>
        public List<PermissionGroupMember> GroupMembers { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>(workspaceId == ws.Id ? this.WorkspaceGroups : []);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc />
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(workspaceId == ws.Id ? ws : null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc />
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc />
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc />
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([.. this.GroupMembers.Where(m => m.GroupId == groupId)]);

        /// <inheritdoc />
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceKeyValueStore"/> returning distinct keys for datastore vs virtual script files.
    /// </summary>
    /// <param name="datastoreKeys">Keys returned for <c>default/default</c>.</param>
    /// <param name="virtualFileKeys">Keys returned for <c>scripts/files</c>.</param>
    private sealed class StubScopedKeyValueStore(
        IReadOnlyList<string> datastoreKeys,
        IReadOnlyList<string> virtualFileKeys) : IWorkspaceKeyValueStore
    {
        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);

        /// <inheritdoc />
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);

        /// <inheritdoc />
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);

        /// <inheritdoc />
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);

        /// <inheritdoc />
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);

        /// <inheritdoc />
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);

        /// <inheritdoc />
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) => ValueTask.FromResult(delta);

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
            string.Equals(table, "scripts", StringComparison.Ordinal) && string.Equals(section, "files", StringComparison.Ordinal)
                ? ValueTask.FromResult(virtualFileKeys)
                : string.Equals(table, "default", StringComparison.Ordinal) && string.Equals(section, "default", StringComparison.Ordinal)
                    ? ValueTask.FromResult(datastoreKeys)
                    : ValueTask.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>
    /// Stub <see cref="IStringLocalizer"/> resolving dictionary entries for component localization tests.
    /// </summary>
    /// <param name="entries">The dictionary of localized values.</param>
    private sealed class StubStringLocalizer(IReadOnlyDictionary<string, string> entries) : IStringLocalizer
    {
        /// <inheritdoc />
        public LocalizedString this[string name] =>
            entries.TryGetValue(name, out string? value)
                ? new(name, value, resourceNotFound: false)
                : new(name, name, resourceNotFound: true);

        /// <inheritdoc />
        public LocalizedString this[string name, params object[] arguments] => this[name];

        /// <inheritdoc />
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    /// <summary>
    /// Stub <see cref="IPlatformCredentialStore"/> returning seeded credentials and decrypted token payloads.
    /// </summary>
    /// <param name="credentials">The credential metadata records.</param>
    /// <param name="tokens">The decrypted token lookup map.</param>
    private sealed class StubCredentialStore(
        IReadOnlyList<PlatformCredential> credentials,
        IReadOnlyDictionary<(Guid, string, TokenRole), (CredentialStatus, PlatformTokenPayload?)> tokens) : IPlatformCredentialStore
    {
        /// <inheritdoc />
        public ValueTask<PlatformCredential?> GetCredentialRecordAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(credentials.FirstOrDefault(c =>
                c.WorkspaceId == workspaceId
                && string.Equals(c.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                && c.TokenRole == tokenRole));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PlatformCredential>> GetCredentialsForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([.. credentials.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PlatformCredential>> GetAllCredentialsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(credentials);

        /// <inheritdoc />
        public ValueTask<(bool Found, CredentialStatus Status, PlatformTokenPayload? Payload)> TryGetTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default)
        {
            if (workspaceId.HasValue && tokens.TryGetValue((workspaceId.Value, platformId, tokenRole), out (CredentialStatus Status, PlatformTokenPayload? Payload) entry))
            {
                return ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((true, entry.Status, entry.Payload));
            }

            return ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((false, CredentialStatus.Active, null));
        }

        /// <inheritdoc />
        public ValueTask<PlatformCredential> SaveTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, PlatformTokenPayload payload, CredentialStatus status = CredentialStatus.Active, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> UpdateStatusAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CredentialStatus status, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> DeleteTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IScopeDriftDetector"/> returning configured <see cref="ScopeDriftReport"/> instances per platform.
    /// </summary>
    /// <param name="reports">Reports keyed by platform identifier.</param>
    private sealed class StubScopeDriftDetector(IReadOnlyDictionary<string, ScopeDriftReport> reports) : IScopeDriftDetector
    {
        /// <inheritdoc />
        public IReadOnlyList<string> GetRequiredScopes(string platformId, IEnumerable<string>? additionalRequiredScopes = null) =>
            reports.TryGetValue(platformId, out ScopeDriftReport? report) ? report.RequiredScopes : [];

        /// <inheritdoc />
        public ScopeDriftReport DetectDrift(string platformId, PlatformTokenPayload? tokenPayload, IEnumerable<string>? additionalRequiredScopes = null) =>
            this.DetectDrift(platformId, tokenPayload?.Scopes, additionalRequiredScopes);

        /// <inheritdoc />
        public ScopeDriftReport DetectDrift(string platformId, IReadOnlyCollection<string>? grantedScopes, IEnumerable<string>? additionalRequiredScopes = null) =>
            reports.TryGetValue(platformId, out ScopeDriftReport? report)
                ? report
                : new ScopeDriftReport(platformId, [], [], [], []);
    }

    /// <summary>
    /// Temporary isolated directory tree for <see cref="WebApplicationFactory{TEntryPoint}"/> integration tests.
    /// </summary>
    private sealed class TempShellDirs : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TempShellDirs"/> class.
        /// </summary>
        public TempShellDirs()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-shell-wiring-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        /// <summary>
        /// Gets the temporary root directory.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Gets the configuration directory.
        /// </summary>
        public string ConfigDir { get; }

        /// <summary>
        /// Gets the data directory.
        /// </summary>
        public string DataDir { get; }

        /// <summary>
        /// Gets the log directory.
        /// </summary>
        public string LogDir { get; }

        /// <summary>
        /// Gets the plugins directory.
        /// </summary>
        public string PluginsDir { get; }

        /// <summary>
        /// Gets the backup directory.
        /// </summary>
        public string BackupDir { get; }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Directory.Exists(this.Root))
            {
                try
                {
                    Directory.Delete(this.Root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
