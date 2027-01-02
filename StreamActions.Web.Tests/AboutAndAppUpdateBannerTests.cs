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
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Updates;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Navigation;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit and unit tests covering <see cref="About"/>, the per-admin application update banner in <see cref="MainLayout"/>,
/// <see cref="AdminSettings"/> app update preferences, and <see cref="ShellNavigationCatalog"/> integration.
/// </summary>
public sealed class AboutAndAppUpdateBannerTests
{
    #region ShellNavigationCatalog

    /// <summary>
    /// Verifies that <see cref="ShellNavigationCatalog"/> exposes <c>/about</c> to all authenticated users under the account category.
    /// </summary>
    [Fact]
    [Trait("Member", "ShellNavigationCatalog")]
    public void ShellNavigationCatalog_ExposesAboutRouteForAllAuthenticatedUsers()
    {
        UiNavCategory accountCategory = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "account")
            .Subject;

        _ = accountCategory.Items.Should().Contain(static item =>
            item.Route == "/about"
            && item.RequiredPermission == null
            && item.TitleKey == "ui.nav.about");
    }

    #endregion

    #region About

    /// <summary>
    /// Verifies that <see cref="About"/> allows anonymous access, displays project metadata, hides admin update status,
    /// and never invokes <see cref="IAppUpdateScanner"/> for an unauthenticated principal.
    /// </summary>
    [Fact]
    [Trait("Member", "About")]
    public void About_WhenUnauthenticated_AllowsAnonymousAndHidesAdminUpdates()
    {
        _ = typeof(About).Should().BeDecoratedWith<AllowAnonymousAttribute>();
        _ = typeof(About).Should().NotBeDecoratedWith<AuthorizeAttribute>();

        AppUpdateAvailabilitySnapshot availableSnapshot = new(
            "1.0.0",
            "v2.5.0",
            new Uri("https://github.com/StreamActions/StreamActions/releases/tag/v2.5.0"),
            IsUpdateAvailable: true,
            new DateTimeOffset(2026, 7, 1, 14, 0, 0, TimeSpan.Zero));
        StubAppUpdateScanner scanner = new(availableSnapshot, availableSnapshot);

        using BunitContext context = new();
        _ = context.AddAuthorization();
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(new ClaimsPrincipal(new ClaimsIdentity())));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<IAppUpdateScanner>(scanner);
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<About> page = context.Render<About>();

        _ = page.Find("[data-about-project-name='true']").TextContent.Should().Contain("StreamActions");
        _ = page.Find("[data-about-repo-link='true']").GetAttribute("href").Should().Be("https://github.com/StreamActions/StreamActions");
        _ = page.Find("[data-about-license='true']").TextContent.Should().Contain("AGPL-3.0-or-later (with Plugin Linking Exception)");
        _ = page.Find("[data-about-copyright='true']").TextContent.Should().Contain("© 2019–2027 StreamActions Team");
        _ = page.FindAll("[data-about-admin-updates='true']").Should().BeEmpty();
        _ = page.FindAll("[data-about-check-updates='true']").Should().BeEmpty();
        _ = page.FindAll("[data-about-update-callout='true']").Should().BeEmpty();
        _ = page.Markup.Should().NotContain("v2.5.0").And.NotContain("1.0.0").And.NotContain("style=");
        _ = scanner.GetLatestSnapshotCallCount.Should().Be(0);
    }

    /// <summary>
    /// Verifies that non-admin authenticated users see only project metadata on <c>/about</c> and never version or update status.
    /// </summary>
    [Fact]
    [Trait("Member", "About")]
    public void About_WhenNonAdminUser_HidesVersionAndUpdateStatus()
    {
        PanelUser standardUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Editor",
            IsRoot = false,
            IsGlobalAdmin = false,
        };
        AppUpdateAvailabilitySnapshot availableSnapshot = new(
            "1.0.0",
            "v2.5.0",
            new Uri("https://github.com/StreamActions/StreamActions/releases/tag/v2.5.0"),
            IsUpdateAvailable: true,
            new DateTimeOffset(2026, 7, 1, 14, 0, 0, TimeSpan.Zero));

        using BunitContext context = CreateAboutContext(standardUser, new StubAppUpdateScanner(availableSnapshot, availableSnapshot));
        IRenderedComponent<About> page = context.Render<About>();

        _ = page.Find("[data-about-project-name='true']").TextContent.Should().Contain("StreamActions");
        _ = page.Find("[data-about-repo-link='true']").GetAttribute("href").Should().Be("https://github.com/StreamActions/StreamActions");
        _ = page.Find("[data-about-license='true']").TextContent.Should().Contain("AGPL-3.0-or-later (with Plugin Linking Exception)");
        _ = page.Find("[data-about-copyright='true']").TextContent.Should().Contain("© 2019–2027 StreamActions Team");
        _ = page.FindAll("[data-about-admin-updates='true']").Should().BeEmpty();
        _ = page.FindAll("[data-about-check-updates='true']").Should().BeEmpty();
        _ = page.FindAll("[data-about-update-callout='true']").Should().BeEmpty();
        _ = page.Markup.Should().NotContain("v2.5.0").And.NotContain("1.0.0").And.NotContain(".NET");
        _ = page.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that administrators see version metadata, a prominent multi-cue update callout,
    /// a validated release link, and a working manual update check button.
    /// </summary>
    [Fact]
    [Trait("Member", "About")]
    public async Task About_WhenAdminUser_ShowsProminentUpdateCalloutAndRunsManualCheck()
    {
        PanelUser adminUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "GlobalAdmin",
            IsRoot = false,
            IsGlobalAdmin = true,
        };
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 15, 30, 0, TimeSpan.Zero));
        AppUpdateAvailabilitySnapshot initialSnapshot = new(
            "1.0.0",
            LatestVersionTag: null,
            ReleaseUrl: null,
            IsUpdateAvailable: false,
            LastCheckedAtUtc: null);
        AppUpdateAvailabilitySnapshot refreshedSnapshot = new(
            "1.0.0",
            "v1.8.0",
            new Uri("https://github.com/StreamActions/StreamActions/releases/tag/v1.8.0"),
            IsUpdateAvailable: true,
            timeProvider.GetUtcNow());
        StubAppUpdateScanner scanner = new(initialSnapshot, refreshedSnapshot);

        using BunitContext context = CreateAboutContext(adminUser, scanner, timeProvider);
        IRenderedComponent<About> page = context.Render<About>();

        _ = page.Find("[data-about-admin-updates='true']").Should().NotBeNull();
        _ = page.Find("[data-about-installed-version='true']").TextContent.Should().Contain("1.0.0");
        _ = page.FindAll("[data-about-update-callout='true']").Should().BeEmpty();

        await page.ClickElementAsync("[data-about-check-updates='true']");

        _ = scanner.ScanNowCallCount.Should().Be(1);
        IElement callout = page.Find("[data-about-update-callout='true']");
        _ = callout.QuerySelector("svg").Should().NotBeNull();
        _ = callout.QuerySelector("strong").Should().NotBeNull();
        _ = page.Find("[data-about-update-pill='true']").TextContent.Should().Contain("Update available");
        _ = page.Find("[data-about-callout-pill='true']").TextContent.Should().Contain("Update available");
        _ = page.Find("[data-about-latest-version='true']").TextContent.Should().Contain("v1.8.0");
        _ = page.Find("[data-about-release-link='true']").GetAttribute("href")
            .Should().Be("https://github.com/StreamActions/StreamActions/releases/tag/v1.8.0");
        _ = page.Find("[data-about-last-checked='true']").TextContent.Should().Contain("2026-07-01 15:30 UTC");
        _ = page.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that an invalid release URL supplied by a scanner implementation is never rendered as an anchor.
    /// </summary>
    [Fact]
    [Trait("Member", "About")]
    public void About_WhenReleaseUrlInvalid_OmitsReleaseLink()
    {
        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Root",
            IsRoot = true,
            IsGlobalAdmin = true,
        };
        AppUpdateAvailabilitySnapshot badUrlSnapshot = new(
            "1.0.0",
            "v1.9.0",
            new Uri("https://evil.example/releases/tag/v1.9.0"),
            IsUpdateAvailable: true,
            new DateTimeOffset(2026, 7, 1, 15, 30, 0, TimeSpan.Zero));

        using BunitContext context = CreateAboutContext(rootUser, new StubAppUpdateScanner(badUrlSnapshot, badUrlSnapshot));
        IRenderedComponent<About> page = context.Render<About>();

        _ = page.Find("[data-about-update-callout='true']").Should().NotBeNull();
        _ = page.FindAll("[data-about-release-link='true']").Should().BeEmpty();
        _ = page.FindAll("[data-about-latest-release-link='true']").Should().BeEmpty();
    }

    #endregion

    #region MainLayout

    /// <summary>
    /// Verifies that the app-update banner is shown only to administrators, links to <c>/about</c> and GitHub Releases,
    /// persists dismissal per administrator, and reappears for subsequent releases.
    /// </summary>
    [Fact]
    [Trait("Member", "MainLayout")]
    public async Task MainLayout_AppUpdateBanner_PersistsDismissalPerAdminAndReappearsForNextRelease()
    {
        PanelUser adminOne = new() { Id = Guid.NewGuid(), DisplayName = "AdminOne", IsRoot = false, IsGlobalAdmin = true };
        PanelUser adminTwo = new() { Id = Guid.NewGuid(), DisplayName = "AdminTwo", IsRoot = true, IsGlobalAdmin = true };
        PanelUser viewer = new() { Id = Guid.NewGuid(), DisplayName = "Editor", IsRoot = false, IsGlobalAdmin = false };
        InMemoryPanelUserStore userStore = new([adminOne, adminTwo, viewer]);
        StubInstanceSettingsService settingsService = new(new InstanceSettings { InstanceName = "StreamActions" });

        AppUpdateAvailabilitySnapshot v150 = new(
            "1.0.0",
            "v1.5.0",
            new Uri("https://github.com/StreamActions/StreamActions/releases/tag/v1.5.0"),
            IsUpdateAvailable: true,
            new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        AppUpdateAvailabilitySnapshot v200 = new(
            "1.0.0",
            "v2.0.0",
            new Uri("https://github.com/StreamActions/StreamActions/releases/tag/v2.0.0"),
            IsUpdateAvailable: true,
            new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));

        StubAppUpdateScanner scanner = new(v150, v150);

        // Non-admin never sees the app-update banner.
        using (BunitContext viewerContext = CreateMainLayoutContext(viewer, userStore, settingsService, scanner))
        {
            IRenderedComponent<MainLayout> viewerLayout = viewerContext.Render<MainLayout>();
            _ = viewerLayout.FindAll("[data-app-update-banner='true']").Should().BeEmpty();
        }

        // First admin sees banner with links and dismisses v1.5.0.
        using (BunitContext adminOneContext = CreateMainLayoutContext(adminOne, userStore, settingsService, scanner))
        {
            IRenderedComponent<MainLayout> layout = adminOneContext.Render<MainLayout>();
            IElement stack = layout.Find("[data-banners-stack='true']");
            IElement banner = stack.QuerySelector("[data-app-update-banner='true']")!;
            _ = banner.Should().NotBeNull();
            _ = banner.QuerySelector("[data-app-update-details-link='true']")?.GetAttribute("href").Should().Be("/about");
            _ = banner.QuerySelector("[data-app-update-release-link='true']")?.GetAttribute("href")
                .Should().Be("https://github.com/StreamActions/StreamActions/releases/tag/v1.5.0");

            await layout.ClickElementAsync("[data-app-update-dismiss='true']");
            _ = layout.FindAll("[data-app-update-banner='true']").Should().BeEmpty();
        }

        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        _ = (await userStore.GetByIdAsync(adminOne.Id, ct))!.DismissedAppUpdateVersion.Should().Be("v1.5.0");
        _ = (await userStore.GetByIdAsync(adminTwo.Id, ct))!.DismissedAppUpdateVersion.Should().BeNull();

        // Reloading for adminOne keeps v1.5.0 dismissed.
        using (BunitContext adminOneReload = CreateMainLayoutContext(adminOne, userStore, settingsService, scanner))
        {
            IRenderedComponent<MainLayout> layout = adminOneReload.Render<MainLayout>();
            _ = layout.FindAll("[data-app-update-banner='true']").Should().BeEmpty();
        }

        // Second admin still sees the banner because dismissal is per-admin.
        using (BunitContext adminTwoContext = CreateMainLayoutContext(adminTwo, userStore, settingsService, scanner))
        {
            IRenderedComponent<MainLayout> layout = adminTwoContext.Render<MainLayout>();
            _ = layout.Find("[data-app-update-banner='true']").GetAttribute("data-app-update-version").Should().Be("v1.5.0");
        }

        // When a newer release arrives, the banner reappears for adminOne.
        scanner.SetSnapshot(v200);
        using (BunitContext adminOneNextRelease = CreateMainLayoutContext(adminOne, userStore, settingsService, scanner))
        {
            IRenderedComponent<MainLayout> layout = adminOneNextRelease.Render<MainLayout>();
            _ = layout.Find("[data-app-update-banner='true']").GetAttribute("data-app-update-version").Should().Be("v2.0.0");
        }
    }

    #endregion

    #region MainLayoutFooter

    /// <summary>
    /// Verifies that <see cref="MainLayout"/> renders a top-level footer landmark with source and About links
    /// and no inline styles when viewed by an unauthenticated user.
    /// </summary>
    [Fact]
    [Trait("Member", "MainLayout")]
    public void MainLayout_WhenUnauthenticated_RendersTopLevelFooterWithoutInlineStyles()
    {
        using BunitContext context = new();
        _ = context.AddAuthorization();
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(new ClaimsPrincipal(new ClaimsIdentity())));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new EmptyWorkspaceSessionContext());

        IRenderedComponent<MainLayout> layout = context.Render<MainLayout>(parameters =>
            parameters.Add(static p => p.Body, static builder => builder.AddMarkupContent(0, "<p>Anonymous page</p>")));

        IElement footer = layout.Find("footer");
        _ = footer.GetAttribute("aria-label").Should().Be("Site footer");
        _ = footer.ParentElement.Should().NotBeNull();
        _ = GetAncestorTagNames(footer).Should().NotIntersectWith(["MAIN", "ARTICLE", "SECTION", "ASIDE", "NAV"]);

        IElement aboutLink = (IElement)footer.QuerySelector("[data-footer-about-link='true']").Should().NotBeNull().And.Subject;
        _ = aboutLink.GetAttribute("href").Should().Be("/about");
        _ = aboutLink.TextContent.Trim().Should().Be("About");

        IElement sourceLink = (IElement)footer.QuerySelector("[data-source-link='true']").Should().NotBeNull().And.Subject;
        _ = sourceLink.GetAttribute("href").Should().Be("https://github.com/StreamActions/StreamActions");
        _ = sourceLink.GetAttribute("target").Should().Be("_blank");
        _ = sourceLink.GetAttribute("rel").Should().Be("noopener noreferrer");
        _ = sourceLink.TextContent.Trim().Should().Be("Source Code");

        _ = footer.QuerySelector("[data-footer-license='true']")?.TextContent.Trim().Should().Be("AGPL-3.0-or-later");
        _ = layout.Markup.Should().NotContain("style=");
    }

    #endregion

    #region AdminSettings

    /// <summary>
    /// Verifies that <see cref="AdminSettings"/> validates interval bounds and persists app update check settings.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public async Task AdminSettings_ValidatesAndPersistsAppUpdateScanSettings()
    {
        PanelUser adminUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Root",
            IsRoot = true,
            IsGlobalAdmin = true,
        };
        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            AppUpdateAutoScanEnabled = true,
            AppUpdateScanIntervalMinutes = 360,
        });

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("Root").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(adminUser)));
        _ = context.Services.AddSingleton<IMfaPolicyService>(new StubMfaPolicyService());
        _ = context.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminSettings> page = context.Render<AdminSettings>();
        page.WaitForAssertion(() => _ = page.Find("[data-admin-app-updates-section='true']").Should().NotBeNull());

        await page.ChangeElementAsync("[data-admin-app-update-interval='true']", "5");
        await page.ClickElementAsync("[data-admin-save-app-updates='true']");
        _ = page.Find("[data-admin-app-update-validation-error='true']").TextContent.Should().Contain("15");
        _ = settingsService.Current.AppUpdateScanIntervalMinutes.Should().Be(360);

        await page.ChangeElementAsync("[data-admin-app-update-auto-scan='true']", false);
        await page.ChangeElementAsync("[data-admin-app-update-interval='true']", "720");
        await page.ClickElementAsync("[data-admin-save-app-updates='true']");

        _ = settingsService.Current.AppUpdateAutoScanEnabled.Should().BeFalse();
        _ = settingsService.Current.AppUpdateScanIntervalMinutes.Should().Be(720);
    }

    #endregion

    /// <summary>
    /// Collects upper-case ancestor tag names for landmark nesting assertions.
    /// </summary>
    /// <param name="element">The element whose ancestors are inspected.</param>
    /// <returns>The ancestor tag names from parent up to the document root.</returns>
    private static List<string> GetAncestorTagNames(IElement element)
    {
        List<string> tags = [];
        for (IElement? current = element.ParentElement; current is not null; current = current.ParentElement)
        {
            tags.Add(current.TagName);
        }

        return tags;
    }

    /// <summary>
    /// Creates a bUnit test context configured for rendering <see cref="About"/>.
    /// </summary>
    /// <param name="user">The authenticated panel user.</param>
    /// <param name="scanner">The update scanner stub.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <returns>The configured <see cref="BunitContext"/>.</returns>
    private static BunitContext CreateAboutContext(
        PanelUser user,
        IAppUpdateScanner scanner,
        TimeProvider? timeProvider = null)
    {
        BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized(user.DisplayName);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton(scanner);
        _ = context.Services.AddSingleton(timeProvider ?? TimeProvider.System);
        return context;
    }

    /// <summary>
    /// Creates a bUnit test context configured for rendering <see cref="MainLayout"/>.
    /// </summary>
    /// <param name="user">The authenticated panel user.</param>
    /// <param name="userStore">The panel user store.</param>
    /// <param name="settingsService">The instance settings service.</param>
    /// <param name="scanner">The app update scanner.</param>
    /// <returns>The configured <see cref="BunitContext"/>.</returns>
    private static BunitContext CreateMainLayoutContext(
        PanelUser user,
        IPanelUserStore userStore,
        IInstanceSettingsService settingsService,
        IAppUpdateScanner scanner)
    {
        BunitContext context = new();
        _ = user.IsRoot || user.IsGlobalAdmin
            ? context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.PanelAuthenticatedPolicy)
            : context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);

        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton(userStore);
        _ = context.Services.AddSingleton(settingsService);
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new EmptyWorkspaceSessionContext());
        _ = context.Services.AddSingleton(scanner);
        return context;
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> returning a fixed principal.
    /// </summary>
    /// <param name="principal">The principal to return.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc/>
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="IAppUpdateScanner"/> returning controllable snapshots and counting manual scans.
    /// </summary>
    /// <param name="initialSnapshot">The initial cached snapshot.</param>
    /// <param name="scanSnapshot">The snapshot returned by <see cref="ScanNowAsync"/>.</param>
    private sealed class StubAppUpdateScanner(
        AppUpdateAvailabilitySnapshot initialSnapshot,
        AppUpdateAvailabilitySnapshot scanSnapshot) : IAppUpdateScanner
    {
        /// <summary>
        /// Active cached snapshot.
        /// </summary>
        private AppUpdateAvailabilitySnapshot _snapshot = initialSnapshot;

        /// <summary>
        /// Gets the number of cached snapshot reads.
        /// </summary>
        public int GetLatestSnapshotCallCount { get; private set; }

        /// <summary>
        /// Gets the number of manual scan invocations.
        /// </summary>
        public int ScanNowCallCount { get; private set; }

        /// <summary>
        /// Updates the cached snapshot directly for test progression.
        /// </summary>
        /// <param name="next">The next snapshot to serve.</param>
        public void SetSnapshot(AppUpdateAvailabilitySnapshot next) => this._snapshot = next;

        /// <inheritdoc/>
        public ValueTask<AppUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default)
        {
            this.GetLatestSnapshotCallCount++;
            return ValueTask.FromResult(this._snapshot);
        }

        /// <inheritdoc/>
        public ValueTask<AppUpdateAvailabilitySnapshot> ScanNowAsync(CancellationToken cancellationToken = default)
        {
            this.ScanNowCallCount++;
            this._snapshot = scanSnapshot;
            return ValueTask.FromResult(this._snapshot);
        }
    }

    /// <summary>
    /// In-memory <see cref="IInstanceSettingsService"/> stub.
    /// </summary>
    /// <param name="initial">The initial settings instance.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the current settings instance.
        /// </summary>
        public InstanceSettings Current { get; private set; } = initial;

        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Current);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="IPanelUserStore"/> supporting per-admin preference updates.
    /// </summary>
    /// <param name="users">Initial panel users.</param>
    [SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "Required by IPanelUserStore interface contract.")]
    private sealed class InMemoryPanelUserStore(IEnumerable<PanelUser> users) : IPanelUserStore
    {
        /// <summary>
        /// Stored users keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, PanelUser> _users = users.ToDictionary(static u => u.Id);

        /// <inheritdoc/>
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._users.Count > 0);

        /// <inheritdoc/>
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._users.Values.Any(static u => u.IsRoot));

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._users.GetValueOrDefault(userId));

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>([.. this._users.Values]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        /// <inheritdoc/>
        public ValueTask<PanelUser> CreateUserAsync(PanelUser user, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default)
        {
            this._users[user.Id] = user;
            return ValueTask.FromResult(user);
        }

        /// <inheritdoc/>
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser user, CancellationToken cancellationToken = default)
        {
            this._users[user.Id] = user;
            return ValueTask.FromResult(user);
        }

        /// <inheritdoc/>
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(identity);

        /// <inheritdoc/>
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        /// <inheritdoc/>
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IMfaPolicyService"/> permitting optional step-up MFA in tests.
    /// </summary>
    [SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "Required by IMfaPolicyService interface contract.")]
    private sealed class StubMfaPolicyService : IMfaPolicyService
    {
        /// <summary>
        /// Shared permissive effective MFA policy.
        /// </summary>
        private static readonly EffectiveMfaPolicy _policy = new(
            MfaMethodAvailability.Allowed,
            MfaMethodAvailability.Allowed,
            PanelLoginMfaRequirement.Optional,
            StepUpSudoPolicy.Optional);

        /// <inheritdoc/>
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) =>
            _policy;

        /// <inheritdoc/>
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_policy);

        /// <inheritdoc/>
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_policy);

        /// <inheritdoc/>
        public ValueTask<bool> IsLoginMfaRequiredAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceSessionContext"/> stub with no accessible workspaces.
    /// </summary>
    [SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "Required by IWorkspaceSessionContext interface contract.")]
    private sealed class EmptyWorkspaceSessionContext : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => null;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => null;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [];

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
