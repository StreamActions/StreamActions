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

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Overlays;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Http;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Quotes;
using StreamActions.Core.Raffles;
using StreamActions.Core.Scripting;
using StreamActions.Core.Security;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Polls;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Web.Portal;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json;
using DaemonProgram = StreamActions.Daemon.Program;

namespace StreamActions.Web.E2E.Tests.Infrastructure;

/// <summary>
/// xUnit collection definition sharing a single <see cref="PlaywrightWebAppFixture"/> Kestrel server and Playwright browser across E2E tests.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "xUnit CollectionDefinition convention.")]
[CollectionDefinition(Name)]
public sealed class E2ECollection : ICollectionFixture<PlaywrightWebAppFixture>
{
    /// <summary>
    /// The xUnit collection name used by browser E2E test classes.
    /// </summary>
    public const string Name = "E2E";
}

/// <summary>
/// Hosts the real StreamActions web application on an ephemeral in-process Kestrel loopback endpoint
/// with seeded SQLite data, a test-only cookie sign-in endpoint, and a shared headless Playwright <see cref="IBrowser"/>.
/// </summary>
public sealed class PlaywrightWebAppFixture : WebApplicationFactory<DaemonProgram>, IAsyncLifetime
{
    /// <summary>
    /// Name of the cookie storing the user's explicit UI theme preference.
    /// </summary>
    private const string _themeCookieName = "StreamActions.Theme";

    /// <summary>
    /// Name of the cookie storing the user's explicit UI culture override.
    /// </summary>
    private const string _cultureCookieName = "StreamActions.Culture";

    /// <summary>
    /// Playwright route pattern matching outbound YouTube privacy-enhanced embed requests.
    /// </summary>
    private const string _youTubeEmbedRoutePattern = "https://www.youtube-nocookie.com/**";

    /// <summary>
    /// Minimal placeholder HTML document returned for stubbed YouTube embed requests during E2E tests.
    /// </summary>
    private const string _youTubeEmbedPlaceholderHtml = "<!DOCTYPE html><html lang=\"en\"><head><title>Embedded Player</title></head><body></body></html>";

    /// <summary>
    /// Test-only HTTP GET route that issues an authenticated <see cref="AuthClaims.AuthCookieName"/> session cookie.
    /// </summary>
    private const string _signInRoute = "/__e2e/signin";

    /// <summary>
    /// Test-only HTTP GET route that issues an authenticated <see cref="ViewerSessionCookieHelper.CookieName"/> cookie.
    /// </summary>
    private const string _viewerSignInRoute = "/__e2e/viewer-signin";

    /// <summary>
    /// Seeded canonical viewer platform identifier.
    /// </summary>
    private const string _seededViewerPlatformId = "twitch";

    /// <summary>
    /// Seeded canonical viewer platform-specific user identifier.
    /// </summary>
    private const string _seededViewerPlatformUserId = "e2e-viewer-1";

    /// <summary>
    /// Seeded canonical viewer login handle.
    /// </summary>
    private const string _seededViewerLogin = "e2e_viewer";

    /// <summary>
    /// Seeded canonical viewer display name.
    /// </summary>
    private const string _seededViewerDisplayName = "E2E Viewer";

    /// <summary>
    /// Seeded write-only workspace secret name.
    /// </summary>
    public const string SeededSecretName = "e2e_api_key";

    /// <summary>
    /// Seeded write-only workspace secret plaintext value that must never appear in rendered DOM HTML.
    /// </summary>
    public const string SeededSecretPlaintext = "e2e-never-expose-plaintext-secret-9f4c";

    /// <summary>
    /// Isolated temporary directory hierarchy for test configuration, SQLite database, logs, plugins, and backups.
    /// </summary>
    private readonly TempE2EDirectories _dirs = new();

    /// <summary>
    /// Shared Playwright runtime instance.
    /// </summary>
    private IPlaywright? _playwright;

    /// <summary>
    /// Shared headless Playwright browser instance.
    /// </summary>
    private IBrowser? _browser;

    /// <summary>
    /// Seeded root panel user account.
    /// </summary>
    private PanelUser? _rootUser;

    /// <summary>
    /// Seeded primary Twitch workspace owned by <see cref="_rootUser"/>.
    /// </summary>
    private Workspace? _workspace;

    /// <summary>
    /// Seeded canonical viewer profile identifier for public portal E2E contexts.
    /// </summary>
    private Guid _seededViewerProfileId;

    /// <summary>
    /// Seeded browser-source overlay for E2E studio and renderer verification.
    /// </summary>
    private WorkspaceOverlay? _seededOverlay;

    /// <summary>
    /// Gets the seeded <see cref="WorkspaceOverlay"/> used by E2E overlay studio and renderer tests.
    /// </summary>
    public WorkspaceOverlay SeededOverlay =>
        this._seededOverlay ?? throw new InvalidOperationException("The E2E overlay has not been seeded.");

    /// <summary>
    /// Gets the one-time raw <c>overlay:view</c> verifier token bound to <see cref="SeededOverlay"/>.
    /// </summary>
    public string SeededOverlayViewRawToken
    {
        get =>
        field ?? throw new InvalidOperationException("The E2E overlay view token has not been seeded."); private set;
    }

    /// <summary>
    /// Gets the seeded Bits Cup snapshot for <see cref="SeededWorkspace"/>.
    /// </summary>
    public CupStateSnapshot SeededBitsCup
    {
        get =>
        field ?? throw new InvalidOperationException("The E2E Bits Cup has not been seeded."); private set;
    }

    /// <summary>
    /// Gets the seeded queued announcement item identifier.
    /// </summary>
    public Guid SeededQueuedAnnouncementId { get; private set; }

    /// <summary>
    /// Gets the seeded pending-review announcement item identifier.
    /// </summary>
    public Guid SeededPendingReviewAnnouncementId { get; private set; }

    /// <summary>
    /// Gets the seeded moderation-held announcement item identifier.
    /// </summary>
    public Guid SeededHeldModerationAnnouncementId { get; private set; }

    /// <summary>
    /// Gets the configured Playwright browser engine used for E2E test execution.
    /// </summary>
    public PlaywrightBrowserEngine BrowserEngine { get; private set; } = PlaywrightBrowserEngine.Chromium;

    /// <summary>
    /// Gets the live Kestrel loopback base URI for Playwright navigation.
    /// </summary>
    public Uri BaseUri { get => field ?? throw new InvalidOperationException("The E2E Kestrel server has not been started."); private set; }

    /// <summary>
    /// Gets the seeded root <see cref="PanelUser"/> used for authenticated E2E browser contexts.
    /// </summary>
    public PanelUser RootUser => this._rootUser ?? throw new InvalidOperationException("The E2E root user has not been seeded.");

    /// <summary>
    /// Gets the seeded active <see cref="PanelUserSession"/> used for authenticated E2E browser contexts.
    /// </summary>
    public PanelUserSession RootSession { get => field ?? throw new InvalidOperationException("The E2E root session has not been seeded."); private set; }

    /// <summary>
    /// Gets the seeded <see cref="Workspace"/> with a primary Twitch platform attachment and built-in permission groups.
    /// </summary>
    public Workspace SeededWorkspace => this._workspace ?? throw new InvalidOperationException("The E2E workspace has not been seeded.");

    /// <summary>
    /// Gets the normalized URL slug of <see cref="SeededWorkspace"/> for Public Viewer Portal routes.
    /// </summary>
    public string WorkspaceSlug => this.SeededWorkspace.Slug;

    /// <summary>
    /// Gets the canonical <see cref="WorkspaceViewerProfile"/> identifier seeded for Public Viewer Portal E2E tests.
    /// </summary>
    public Guid SeededViewerProfileId =>
        this._seededViewerProfileId != Guid.Empty
            ? this._seededViewerProfileId
            : throw new InvalidOperationException("The E2E viewer profile has not been seeded.");

    /// <summary>
    /// Starts the in-process Kestrel server, seeds deterministic SQLite test data, and launches the configured headless Playwright browser.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous startup operation.</returns>
    public async ValueTask InitializeAsync()
    {
        this.UseKestrel(0);
        this.StartServer();

        IServer server = this.Services.GetRequiredService<IServer>();
        IServerAddressesFeature? addressesFeature = server.Features.Get<IServerAddressesFeature>();
        string? rawAddress = addressesFeature?.Addresses.FirstOrDefault() ?? this.ClientOptions.BaseAddress?.ToString();
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            throw new InvalidOperationException("Unable to determine the bound Kestrel server address.");
        }

        Uri parsedUri = new(rawAddress, UriKind.Absolute);
        this.BaseUri = new UriBuilder(parsedUri) { Host = "127.0.0.1" }.Uri;

        await this.SeedTestDataAsync().ConfigureAwait(false);

        this.BrowserEngine = PlaywrightBrowserSelection.ResolveBrowserEngine();
        this._playwright = await Playwright.CreateAsync().ConfigureAwait(false);
        IBrowserType browserType = PlaywrightBrowserSelection.GetBrowserType(this._playwright, this.BrowserEngine);
        string browserCliName = PlaywrightBrowserSelection.ToCliName(this.BrowserEngine);

        try
        {
            this._browser = await browserType.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
            }).ConfigureAwait(false);
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Playwright browser '{browserCliName}' is not installed locally. Install it with 'playwright.ps1 install {browserCliName}' (or 'npx playwright install {browserCliName}').",
                ex);
        }
    }

    /// <summary>
    /// Disposes the Playwright browser, Playwright runtime, Kestrel host, and temporary directories.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous cleanup operation.</returns>
    public override async ValueTask DisposeAsync()
    {
        if (this._browser is not null)
        {
            await this._browser.CloseAsync().ConfigureAwait(false);
            this._browser = null;
        }

        this._playwright?.Dispose();
        this._playwright = null;

        await base.DisposeAsync().ConfigureAwait(false);
        this._dirs.Dispose();
    }

    /// <summary>
    /// Creates an isolated <see cref="IBrowserContext"/> configured with viewport dimensions, touch capability,
    /// optional theme/culture cookies, and optional authenticated session cookies.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch"><see langword="true"/> to enable touch emulation and coarse-pointer behavior; otherwise, <see langword="false"/>.</param>
    /// <param name="theme">Optional theme cookie value (<c>"light"</c>, <c>"dark"</c>, or <c>"system"</c>).</param>
    /// <param name="culture">Optional BCP-47 culture cookie value (for example, <c>"ar"</c> or <c>"en-US"</c>).</param>
    /// <param name="authenticated"><see langword="true"/> to sign the browser context in as the seeded root user via the test-only sign-in endpoint.</param>
    /// <returns>A configured <see cref="IBrowserContext"/> ready for page creation and navigation.</returns>
    public Task<IBrowserContext> CreateContextAsync(
        int width,
        int height,
        bool hasTouch = false,
        string? theme = null,
        string? culture = null,
        bool authenticated = false) =>
        this.CreateBrowserContextCoreAsync(
            width,
            height,
            hasTouch,
            theme,
            culture,
            authenticated ? _signInRoute : null);

    /// <summary>
    /// Creates an isolated <see cref="IBrowserContext"/> for Public Viewer Portal testing, optionally signing in
    /// as the seeded canonical viewer via the test-only <c>StreamActions.Viewer</c> cookie endpoint.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch"><see langword="true"/> to enable touch emulation and coarse-pointer behavior; otherwise, <see langword="false"/>.</param>
    /// <param name="theme">Optional theme cookie value (<c>"light"</c>, <c>"dark"</c>, or <c>"system"</c>).</param>
    /// <param name="culture">Optional BCP-47 culture cookie value (for example, <c>"ar"</c> or <c>"en-US"</c>).</param>
    /// <param name="signedInViewer"><see langword="true"/> to sign the browser context in as the seeded canonical viewer via <see cref="_viewerSignInRoute"/>.</param>
    /// <returns>A configured <see cref="IBrowserContext"/> ready for Public Viewer Portal navigation.</returns>
    public Task<IBrowserContext> CreateViewerContextAsync(
        int width,
        int height,
        bool hasTouch = false,
        string? theme = null,
        string? culture = null,
        bool signedInViewer = false) =>
        this.CreateBrowserContextCoreAsync(
            width,
            height,
            hasTouch,
            theme,
            culture,
            signedInViewer ? _viewerSignInRoute : null);

    /// <summary>
    /// Shared implementation creating an isolated <see cref="IBrowserContext"/> with viewport, touch, preference cookies,
    /// and an optional test sign-in route invocation.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch"><see langword="true"/> to enable touch emulation; otherwise, <see langword="false"/>.</param>
    /// <param name="theme">Optional theme cookie value.</param>
    /// <param name="culture">Optional culture cookie value.</param>
    /// <param name="signInRoute">Optional test-only sign-in route to invoke.</param>
    /// <returns>A configured <see cref="IBrowserContext"/>.</returns>
    private async Task<IBrowserContext> CreateBrowserContextCoreAsync(
        int width,
        int height,
        bool hasTouch,
        string? theme,
        string? culture,
        string? signInRoute)
    {
        IBrowser browser = this._browser ?? throw new InvalidOperationException("The Playwright browser has not been initialized.");

        BrowserNewContextOptions options = new()
        {
            ViewportSize = new ViewportSize
            {
                Width = width,
                Height = height,
            },
            HasTouch = hasTouch,
            Locale = string.IsNullOrWhiteSpace(culture) ? "en-US" : culture,
        };

        IBrowserContext context = await browser.NewContextAsync(options).ConfigureAwait(false);

        _ = await context.RouteAsync(
            _youTubeEmbedRoutePattern,
            route => route.FulfillAsync(new RouteFulfillOptions
            {
                Status = StatusCodes.Status200OK,
                ContentType = "text/html; charset=utf-8",
                Body = _youTubeEmbedPlaceholderHtml,
            })).ConfigureAwait(false);

        List<Cookie> cookies = [];
        string baseUrl = this.BaseUri.ToString();

        if (!string.IsNullOrWhiteSpace(theme))
        {
            cookies.Add(new Cookie
            {
                Name = _themeCookieName,
                Value = theme,
                Url = baseUrl,
                SameSite = SameSiteAttribute.Lax,
            });
        }

        if (!string.IsNullOrWhiteSpace(culture))
        {
            cookies.Add(new Cookie
            {
                Name = _cultureCookieName,
                Value = culture,
                Url = baseUrl,
                SameSite = SameSiteAttribute.Lax,
            });
        }

        if (cookies.Count > 0)
        {
            await context.AddCookiesAsync(cookies).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(signInRoute))
        {
            Uri signInUri = new(this.BaseUri, signInRoute);
            IAPIResponse response = await context.APIRequest.GetAsync(signInUri.ToString()).ConfigureAwait(false);
            if (!response.Ok)
            {
                throw new InvalidOperationException($"Test sign-in endpoint '{signInRoute}' returned HTTP {response.Status}.");
            }
        }

        return context;
    }

    /// <summary>
    /// Builds an absolute URI on the running Kestrel test server for a relative application route.
    /// </summary>
    /// <param name="relativePath">The relative route path (for example, <c>/permissions</c>).</param>
    /// <returns>The absolute <see cref="Uri"/> targeting the test server.</returns>
    public Uri BuildUri(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return new Uri(this.BaseUri, relativePath);
    }

    /// <summary>
    /// Configures the web host for isolated Kestrel E2E execution and registers the test-only authentication filter.
    /// </summary>
    /// <param name="builder">The web host builder.</param>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.UseEnvironment("Testing");
        _ = builder.UseStaticWebAssets();
        _ = builder.UseUrls("http://127.0.0.1:0");
        _ = builder.UseSetting("NoWeb", "false");
        _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", this._dirs.ConfigDir);
        _ = builder.UseSetting("Bootstrap:Paths:DataDir", this._dirs.DataDir);
        _ = builder.UseSetting("Bootstrap:Paths:LogDir", this._dirs.LogDir);
        _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", this._dirs.PluginsDir);
        _ = builder.UseSetting("Bootstrap:Paths:BackupDir", this._dirs.BackupDir);
        _ = builder.UseSetting("Bootstrap:Node:InstanceId", $"e2e-test-{Guid.NewGuid():N}");
        _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");
        _ = builder.ConfigureServices(services =>
        {
            _ = services.AddSingleton<IStartupFilter>(new E2EAuthStartupFilter(this));
            _ = services.RemoveAll<ITwitchManagementClient>();
            _ = services.AddSingleton<ITwitchManagementClient>(new StubE2ETwitchManagementClient());
        });
    }

    /// <summary>
    /// Seeds deterministic instance settings, root user, active session, Twitch workspace, and permission groups into the SQLite store.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous seeding operation.</returns>
    private async Task SeedTestDataAsync()
    {
        IInstanceSettingsService settingsService = this.Services.GetRequiredService<IInstanceSettingsService>();
        InstanceSettings settings = await settingsService.GetAsync().ConfigureAwait(false);
        settings.InstanceName = "StreamActions E2E";
        settings.DefaultTheme = UiThemeMode.Light;
        settings.DefaultUiCulture = "en-US";
        settings.AllowOpenRegistration = false;
        await settingsService.UpdateAsync(settings).ConfigureAwait(false);

        IPanelUserStore userStore = this.Services.GetRequiredService<IPanelUserStore>();
        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "E2E Root Admin",
            IsRoot = true,
            IsGlobalAdmin = true,
            PreferredTheme = null,
            PreferredCulture = null,
        };
        UserLoginIdentity rootIdentity = new()
        {
            Id = Guid.NewGuid(),
            PanelUserId = rootUser.Id,
            ProviderId = "twitch",
            ProviderUserId = "e2e-root-twitch-1",
            ProviderUsername = "e2e_root_admin",
        };
        this._rootUser = await userStore.CreateUserAsync(rootUser, rootIdentity).ConfigureAwait(false);

        IPanelSessionService sessionService = this.Services.GetRequiredService<IPanelSessionService>();
        this.RootSession = await sessionService.CreateSessionAsync(
            this._rootUser.Id,
            "twitch",
            remoteIpAddress: "127.0.0.1",
            userAgent: "Playwright-E2E").ConfigureAwait(false);

        IWorkspaceStore workspaceStore = this.Services.GetRequiredService<IWorkspaceStore>();
        Guid workspaceId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = this._rootUser.Id,
            Name = "E2E Twitch Channel",
            Slug = "e2e-twitch-channel",
            PrimaryPlatformId = "twitch",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
            BotCulture = "en-US",
        };
        WorkspacePlatform twitchPlatform = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformChannelId = "e2e-root-twitch-1",
            Role = PlatformRole.Primary,
        };
        this._workspace = await workspaceStore.CreateWorkspaceAsync(workspace, twitchPlatform).ConfigureAwait(false);

        IPermissionStore permissionStore = this.Services.GetRequiredService<IPermissionStore>();
        PermissionGroup globalDefaultGroup = await permissionStore.SeedDefaultGlobalGroupAsync(
            [BuiltInPermissionKeys.FeatureScriptingClearScript]).ConfigureAwait(false);
        await permissionStore.AssignWorkspaceToGlobalGroupAsync(this._workspace.Id, globalDefaultGroup.Id).ConfigureAwait(false);

        await this.SeedManagementAndAutomationSamplesAsync(this._workspace.Id).ConfigureAwait(false);
    }

    /// <summary>
    /// Seeds lightweight deterministic management and automation records so E2E audits exercise populated grids, cards, and charts.
    /// </summary>
    /// <param name="workspaceId">The seeded workspace identifier.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous seeding operation.</returns>
    private async Task SeedManagementAndAutomationSamplesAsync(Guid workspaceId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        ICommandRepository commandRepository = this.Services.GetRequiredService<ICommandRepository>();
        await commandRepository.UpsertAsync(new CustomCommand
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Trigger = "hello",
            AliasesJson = "[\"hi\"]",
            GlobalCooldownSeconds = 5,
            UserCooldownSeconds = 10,
            RoutineJson = CommandRoutine.FromPlainText("Hello {sender}!").ToJson(),
            IsEnabled = true,
        }).ConfigureAwait(false);

        IActionBlockStore actionBlockStore = this.Services.GetRequiredService<IActionBlockStore>();
        WorkspaceActionBlockTask sampleTask = await actionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Welcome Shoutout",
            IsEnabled = true,
            Blocks = [new SendMessageActionBlock("Welcome to the stream, {sender}!")],
            UpdatedAtUtc = now,
        }).ConfigureAwait(false);

        _ = await actionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Welcome Command Profile",
            IsEnabled = true,
            Trigger = new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.ChatCommand,
                CommandTrigger = "welcome",
            },
            AttachedTaskId = sampleTask.Id,
            UpdatedAtUtc = now,
        }).ConfigureAwait(false);

        IWorkspaceScriptStore scriptStore = this.Services.GetRequiredService<IWorkspaceScriptStore>();
        WorkspaceScript sampleScript = await scriptStore.UpsertAsync(new WorkspaceScript
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Path = "scripts/commands/e2e_sample.js",
            Code = "$.say('E2E sample script');",
            IsEnabled = true,
            UpdatedAtUtc = now,
        }).ConfigureAwait(false);

        IRuntimeExecutionTracker executionTracker = this.Services.GetRequiredService<IRuntimeExecutionTracker>();
        executionTracker.RegisterFlow(
            new RunningActionFlowInfo(
                Guid.CreateVersion7(),
                workspaceId,
                sampleTask.Id,
                sampleTask.Name,
                null,
                "Welcome Command Profile",
                0,
                "Send Message",
                now,
                30),
            static () => { });

        LoadedScriptInstanceInfo sampleIsolate = new(
            Guid.CreateVersion7(),
            workspaceId,
            sampleScript.Id,
            sampleScript.Path,
            ScriptLifecycleMode.EventOnDemand,
            256 * 1024,
            16 * 1024 * 1024,
            TimeSpan.FromMilliseconds(42),
            ["runSample"],
            ["chatMessage"],
            now,
            now);
        executionTracker.RegisterScriptIsolate(
            workspaceId,
            sampleScript.Id,
            () => sampleIsolate,
            static _ => ValueTask.CompletedTask);

        ITimerRepository timerRepository = this.Services.GetRequiredService<ITimerRepository>();
        _ = await timerRepository.UpsertAsync(new WorkspaceTimer
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PoolName = "General",
            SelectionMode = TimerSelectionMode.Sequential,
            IntervalSeconds = 300,
            MinChatLinesThreshold = 5,
            StreamStatusRequirement = StreamStatusRequirement.Both,
            RoutineJson = CommandRoutine.FromPlainText("Remember to follow the channel!").ToJson(),
            IsEnabled = true,
        }).ConfigureAwait(false);

        ICountdownTimerService countdownTimerService = this.Services.GetRequiredService<ICountdownTimerService>();
        IReadOnlyList<CountdownTimerSnapshot> existingCountdownTimers = await countdownTimerService
            .ListTimersAsync(workspaceId)
            .ConfigureAwait(false);
        if (existingCountdownTimers.Count == 0)
        {
            _ = await countdownTimerService.CreateTimerAsync(new CreateCountdownTimerRequest(
                WorkspaceId: workspaceId,
                Name: "E2E Subathon Timer",
                TimerSlug: "e2e-subathon",
                InitialDurationSeconds: 1800,
                MaxTotalDurationSeconds: 7200,
                DisplayTemplate: "Time Left: {timeleft}",
                ZeroMode: CountdownTimerZeroMode.StopOnZero,
                AllowIncreaseWhilePaused: true,
                DefaultExternalAppIncreaseSeconds: 60)).ConfigureAwait(false);
        }

        IVerifierTokenService verifierTokenService = this.Services.GetRequiredService<IVerifierTokenService>();
        IReadOnlyList<VerifierTokenSummary> existingTokens = await verifierTokenService
            .ListTokensAsync(workspaceId)
            .ConfigureAwait(false);
        if (existingTokens.Count == 0)
        {
            _ = await verifierTokenService.CreateTokenAsync(new CreateVerifierTokenRequest(
                WorkspaceId: workspaceId,
                Name: "E2E External Trigger Token",
                Scopes: [VerifierTokenScopes.ApiTriggersInvoke, VerifierTokenScopes.ApiTimersTrigger])).ConfigureAwait(false);
        }

        IQuoteService quoteService = this.Services.GetRequiredService<IQuoteService>();
        _ = await quoteService.AddQuoteAsync(
            workspaceId,
            "Stay hydrated during stream!",
            "E2E Streamer",
            "twitch",
            "Just Chatting").ConfigureAwait(false);

        ILoyaltyStoreService loyaltyStoreService = this.Services.GetRequiredService<ILoyaltyStoreService>();
        _ = await loyaltyStoreService.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Slug = "hydrate",
            Title = "Hydration Check",
            Description = "Remind the streamer to drink water.",
            ItemType = LoyaltyStoreItemType.CustomRoutine,
            CostPoints = 100,
            RoutineJson = CommandRoutine.FromPlainText("{sender} redeemed Hydration Check!").ToJson(),
            IsEnabled = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        }).ConfigureAwait(false);

        IModerationStore moderationStore = this.Services.GetRequiredService<IModerationStore>();
        _ = await moderationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Sample Phrase Rule",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "sampleblockedphrase",
            IsEnabled = true,
            Priority = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        }).ConfigureAwait(false);

        IPollService pollService = this.Services.GetRequiredService<IPollService>();
        WorkspacePoll draftPoll = await pollService.CreateDraftAsync(new PollDraft(
            WorkspaceId: workspaceId,
            Title: "Next Stream Game?",
            IsPrimary: true,
            DisplayType: PollDisplayType.DonutChart,
            Options: ["Valorant", "Minecraft", "Just Chatting"])).ConfigureAwait(false);
        WorkspacePoll openPoll = await pollService.OpenAsync(
            workspaceId,
            draftPoll.Id,
            setAsPrimary: true).ConfigureAwait(false);

        List<WorkspacePollOption> orderedOptions = [.. openPoll.Options.OrderBy(static o => o.OptionNumber)];
        if (orderedOptions.Count >= 2)
        {
            _ = await pollService.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(
                workspaceId,
                openPoll.Id,
                [orderedOptions[0].Id],
                "twitch",
                "e2e-voter-1",
                "E2EVoterOne",
                IsNonChatChannel: true)).ConfigureAwait(false);

            _ = await pollService.CastVoteByOptionIdsAsync(new PollVoteByOptionIdsRequest(
                workspaceId,
                openPoll.Id,
                [orderedOptions[1].Id],
                "twitch",
                "e2e-voter-2",
                "E2EVoterTwo",
                IsNonChatChannel: true)).ConfigureAwait(false);
        }

        IViewerProfileStore viewerProfileStore = this.Services.GetRequiredService<IViewerProfileStore>();
        _ = await viewerProfileStore.GetOrCreateProfileAsync(
            workspaceId,
            _seededViewerPlatformId,
            _seededViewerPlatformUserId,
            _seededViewerLogin,
            _seededViewerDisplayName).ConfigureAwait(false);
        _ = await viewerProfileStore.SetPointsAsync(
            workspaceId,
            _seededViewerPlatformId,
            _seededViewerPlatformUserId,
            1500).ConfigureAwait(false);
        await viewerProfileStore.AddWatchTimeAndXpAsync(
            workspaceId,
            _seededViewerPlatformId,
            _seededViewerPlatformUserId,
            watchTimeSecondsDelta: 5400,
            chatXpDelta: 650).ConfigureAwait(false);
        Guid? viewerProfileId = await viewerProfileStore.ResolveProfileIdAsync(
            workspaceId,
            _seededViewerPlatformId,
            _seededViewerPlatformUserId).ConfigureAwait(false);
        this._seededViewerProfileId = viewerProfileId ?? throw new InvalidOperationException("Failed to resolve seeded viewer profile identifier.");

        _ = await viewerProfileStore.GetOrCreateProfileAsync(
            workspaceId,
            "twitch",
            "e2e-viewer-2",
            "e2e_viewer_two",
            "E2E Viewer Two").ConfigureAwait(false);
        _ = await viewerProfileStore.SetPointsAsync(
            workspaceId,
            "twitch",
            "e2e-viewer-2",
            900).ConfigureAwait(false);
        await viewerProfileStore.AddWatchTimeAndXpAsync(
            workspaceId,
            "twitch",
            "e2e-viewer-2",
            watchTimeSecondsDelta: 3600,
            chatXpDelta: 320).ConfigureAwait(false);

        IViewerQueueService viewerQueueService = this.Services.GetRequiredService<IViewerQueueService>();
        WorkspaceViewerQueue draftQueue = await viewerQueueService.CreateDraftAsync(new ViewerQueueDraft(
            WorkspaceId: workspaceId,
            Title: "Viewer Games Lobby",
            Slug: "viewer-games-lobby",
            IsPrimary: true,
            MaxSize: 20,
            EntryCostPoints: 0)).ConfigureAwait(false);
        WorkspaceViewerQueue openQueue = await viewerQueueService.OpenAsync(
            workspaceId,
            draftQueue.Id,
            setAsPrimary: true).ConfigureAwait(false);
        _ = await viewerQueueService.JoinAsync(new ViewerQueueJoinRequest(
            WorkspaceId: workspaceId,
            QueueId: openQueue.Id,
            PlatformId: "twitch",
            PlatformUserId: "e2e-viewer-2",
            DisplayName: "E2E Viewer Two",
            Note: "Ready to play",
            IsNonChatChannel: true)).ConfigureAwait(false);

        IRaffleService raffleService = this.Services.GetRequiredService<IRaffleService>();
        WorkspaceRaffle draftRaffle = await raffleService.CreateDraftAsync(new RaffleDraft(
            WorkspaceId: workspaceId,
            Title: "E2E Community Giveaway",
            Slug: "e2e-community-giveaway",
            IsPrimary: true,
            Keyword: "!enter",
            EntryCostPoints: 10,
            MaxEntriesPerViewer: 3)).ConfigureAwait(false);
        WorkspaceRaffle openRaffle = await raffleService.OpenAsync(
            workspaceId,
            draftRaffle.Id,
            setAsPrimary: true).ConfigureAwait(false);
        _ = await raffleService.EnterAsync(new RaffleEnterRequest(
            WorkspaceId: workspaceId,
            RaffleId: openRaffle.Id,
            PlatformId: "twitch",
            PlatformUserId: "e2e-viewer-2",
            DisplayName: "E2E Viewer Two",
            RequestedEntries: 1,
            IsNonChatChannel: true)).ConfigureAwait(false);

        ISongRequestStore songRequestStore = this.Services.GetRequiredService<ISongRequestStore>();
        _ = await songRequestStore.AddQueueItemAsync(new WorkspaceSongQueueItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = "dQw4w9WgXcQ",
            Title = "E2E Playing Track",
            ChannelId = "UC-e2e-channel-1",
            ChannelTitle = "E2E Music",
            DurationSeconds = 212,
            RequesterViewerProfileId = this._seededViewerProfileId,
            RequesterPlatformId = _seededViewerPlatformId,
            RequesterPlatformUserId = _seededViewerPlatformUserId,
            RequesterDisplayName = _seededViewerDisplayName,
            PriorityTier = 0,
            Position = 1,
            Status = SongQueueItemStatus.Playing,
            RequestedAtUtc = now.AddMinutes(-5),
            StartedAtUtc = now.AddMinutes(-2),
        }).ConfigureAwait(false);
        _ = await songRequestStore.AddQueueItemAsync(new WorkspaceSongQueueItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = "9bZkp7q19f0",
            Title = "E2E Queued Track",
            ChannelId = "UC-e2e-channel-2",
            ChannelTitle = "E2E Beats",
            DurationSeconds = 185,
            RequesterPlatformId = "twitch",
            RequesterPlatformUserId = "e2e-viewer-2",
            RequesterDisplayName = "E2E Viewer Two",
            PriorityTier = 1,
            Position = 2,
            Status = SongQueueItemStatus.Queued,
            RequestedAtUtc = now.AddMinutes(-1),
        }).ConfigureAwait(false);

        IExternalHttpAllowlistService allowlistService = this.Services.GetRequiredService<IExternalHttpAllowlistService>();
        _ = await allowlistService.UpsertAsync(new ExternalHttpAllowlistEntry
        {
            Id = Guid.CreateVersion7(),
            Label = "E2E Local Webhook Relay",
            Scheme = Uri.UriSchemeHttp,
            Authority = "127.0.0.1:8080",
            AbsolutePath = "/hooks/e2e",
            AuthorizedWorkspaceIdsJson = JsonSerializer.Serialize(new[] { workspaceId }),
            AllowSecrets = false,
            IsEnabled = true,
        }).ConfigureAwait(false);

        ISecretVault secretVault = this.Services.GetRequiredService<ISecretVault>();
        await secretVault.SetSecretAsync(
            workspaceId,
            SeededSecretName,
            SeededSecretPlaintext,
            ["api.example.com"],
            expiresAtUtc: now.AddDays(30)).ConfigureAwait(false);

        IWorkspaceKeyValueStore keyValueStore = this.Services.GetRequiredService<IWorkspaceKeyValueStore>();
        await keyValueStore.SetAsync(
            workspaceId,
            "files",
            "default",
            "e2e_notes.txt",
            "First E2E line\nSecond E2E line").ConfigureAwait(false);
        await keyValueStore.SetAsync(
            workspaceId,
            "e2e_kv",
            "default",
            "sample_key",
            "sample_value").ConfigureAwait(false);

        IAuditLogService auditLogService = this.Services.GetRequiredService<IAuditLogService>();
        await auditLogService.RecordAsync(new WorkspaceAuditLog
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            ActorUserId = this.RootUser.Id,
            ActorDisplayName = this.RootUser.DisplayName,
            Source = AuditSource.WebUI,
            ActionType = "command.edited",
            EntityId = "hello",
            BeforeJsonRedacted = "{\"trigger\":\"hello\",\"cooldownSeconds\":5}",
            AfterJsonRedacted = "{\"trigger\":\"hello\",\"cooldownSeconds\":10}",
            TimestampUtc = now,
        }).ConfigureAwait(false);

        IWorkspaceOverlayService overlayService = this.Services.GetRequiredService<IWorkspaceOverlayService>();
        Guid alertComponentId = Guid.CreateVersion7();
        Guid labelComponentId = Guid.CreateVersion7();
        OverlaySaveResult overlayResult = await overlayService.CreateAsync(new OverlayCreateRequest(
            WorkspaceId: workspaceId,
            Name: "E2E Primary Overlay",
            Slug: "e2e-primary-overlay",
            Width: 1920,
            Height: 1080,
            ScalingMode: OverlayScalingMode.ProportionalFit,
            Definition: new OverlayDefinitionDocument
            {
                Components =
                [
                    new OverlayComponentDefinition
                    {
                        Id = alertComponentId,
                        ComponentType = "alert_box",
                        Name = "Main Alert Box",
                        X = 640,
                        Y = 120,
                        Width = 640,
                        Height = 280,
                        ZIndex = 2,
                        IsVisible = true,
                        TextTemplate = "{bold}{display_name}{/bold} {message}",
                    },
                    new OverlayComponentDefinition
                    {
                        Id = labelComponentId,
                        ComponentType = "text_label",
                        Name = "Channel Header",
                        X = 48,
                        Y = 48,
                        Width = 420,
                        Height = 80,
                        ZIndex = 1,
                        IsVisible = true,
                        TextTemplate = "Live on {channel}",
                    },
                ],
            })).ConfigureAwait(false);

        this._seededOverlay = overlayResult.Overlay ?? throw new InvalidOperationException("Failed to seed E2E overlay.");

        VerifierTokenCreationResult overlayToken = await verifierTokenService.CreateTokenAsync(new CreateVerifierTokenRequest(
            WorkspaceId: workspaceId,
            Name: "E2E Overlay View Token",
            Scopes: [VerifierTokenScopes.OverlayView],
            OverlayId: this._seededOverlay.Id)).ConfigureAwait(false);
        this.SeededOverlayViewRawToken = overlayToken.RawToken;

        IOverlayCupService cupService = this.Services.GetRequiredService<IOverlayCupService>();
        _ = await cupService.ConfigureCupAsync(new CupConfigureRequest(
            WorkspaceId: workspaceId,
            CupSlugOrId: "e2e-bits-cup",
            OverlayId: this._seededOverlay.Id,
            MaxActiveBodies: 120,
            ContainerPreset: "pint")).ConfigureAwait(false);
        _ = await cupService.DropTokensAsync(new CupDropRequest(
            WorkspaceId: workspaceId,
            CupSlugOrId: "e2e-bits-cup",
            Tokens: [new CupTokenVisual(ProviderIconKey: "builtin:bit", Label: "100")],
            ActorDisplayName: "E2ECheerer",
            Amount: 100,
            SourcePlatform: "twitch")).ConfigureAwait(false);
        this.SeededBitsCup = await cupService.GetCupStateAsync(workspaceId, "e2e-bits-cup").ConfigureAwait(false)
            ?? throw new InvalidOperationException("Failed to seed E2E Bits Cup.");

        IAnnouncementQueueService queueService = this.Services.GetRequiredService<IAnnouncementQueueService>();
        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield).ConfigureAwait(false);
        await queueService.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(
            WorkspaceId: workspaceId,
            PreAirReviewEnabled: true,
            PreAirReviewDelaySeconds: 3600,
            PreAirReviewCategories: ["resub"],
            ModerationHoldTtlSeconds: 7200,
            ChannelName: "default")).ConfigureAwait(false);

        AnnouncementEnqueueResult queuedResult = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            WorkspaceId: workspaceId,
            PlatformId: "twitch",
            ChannelId: "e2e-root-twitch-1",
            EventCategory: "follow",
            ChannelName: "default",
            ActorDisplayName: "E2EFollower",
            OverlayMessage: "E2EFollower followed!",
            ChatMessageText: "Welcome E2EFollower!")).ConfigureAwait(false);
        this.SeededQueuedAnnouncementId = queuedResult.ItemId;

        AnnouncementEnqueueResult reviewResult = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            WorkspaceId: workspaceId,
            PlatformId: "twitch",
            ChannelId: "e2e-root-twitch-1",
            EventCategory: "resub",
            ChannelName: "default",
            ActorDisplayName: "E2ESubscriber",
            ViewerMessageText: "Great stream!",
            OverlayMessage: "E2ESubscriber resubscribed!")).ConfigureAwait(false);
        this.SeededPendingReviewAnnouncementId = reviewResult.ItemId;

        AnnouncementEnqueueResult heldResult = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            WorkspaceId: workspaceId,
            PlatformId: "twitch",
            ChannelId: "e2e-root-twitch-1",
            EventCategory: "cheer",
            ChannelName: "default",
            ActorDisplayName: "E2EHeldViewer",
            ViewerMessageText: "Hold this test message",
            OverlayMessage: "E2EHeldViewer cheered 100!",
            IsModerationHeld: true,
            ModerationHoldReason: "Blocked phrase",
            MatchedModerationRule: "Sample Phrase Rule",
            ModerationFilterCategory: "BannedPhrases",
            NormalizedMatchedText: "test phrase")).ConfigureAwait(false);
        this.SeededHeldModerationAnnouncementId = heldResult.ItemId;
    }

    /// <summary>
    /// Handles requests to the test-only sign-in endpoint by issuing a real cookie-authenticated session for <see cref="RootUser"/>.
    /// </summary>
    /// <param name="httpContext">The incoming HTTP context.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous sign-in response.</returns>
    private async Task HandleSignInRequestAsync(HttpContext httpContext)
    {
        ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(
            this.RootUser,
            authProvider: "twitch",
            mfaElevatedUntilUtc: DateTimeOffset.UtcNow.AddHours(2),
            mfaVerified: true,
            sessionId: this.RootSession.Id);

        await httpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = true,
            }).ConfigureAwait(false);

        httpContext.Response.Cookies.Append(
            AuthClaims.WorkspaceCookieName,
            this.SeededWorkspace.Id.ToString("D"),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                IsEssential = true,
                Path = "/",
            });

        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        await httpContext.Response.WriteAsync("ok", httpContext.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles requests to the test-only viewer sign-in endpoint by writing an isolated <see cref="ViewerSessionCookieHelper.CookieName"/> cookie
    /// for the seeded canonical viewer profile.
    /// </summary>
    /// <param name="httpContext">The incoming HTTP context.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous sign-in response.</returns>
    private async Task HandleViewerSignInRequestAsync(HttpContext httpContext)
    {
        ViewerSessionCookieHelper cookieHelper = httpContext.RequestServices.GetRequiredService<ViewerSessionCookieHelper>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ViewerSessionCookiePayload payload = new(
            WorkspaceId: this.SeededWorkspace.Id,
            ViewerProfileId: this.SeededViewerProfileId,
            PlatformId: _seededViewerPlatformId,
            PlatformUserId: _seededViewerPlatformUserId,
            Login: _seededViewerLogin,
            DisplayName: _seededViewerDisplayName,
            Designations: PlatformUserDesignations.Everyone,
            IssuedAtUtc: now,
            ExpiresAtUtc: now.Add(ViewerSessionCookieHelper.DefaultSessionLifetime));

        cookieHelper.WriteCookie(httpContext, payload);
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        await httpContext.Response.WriteAsync("ok", httpContext.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Startup filter that intercepts <see cref="_signInRoute"/> and <see cref="_viewerSignInRoute"/> exclusively in the E2E test host
    /// to establish authenticated panel or viewer cookies without external OAuth calls.
    /// </summary>
    /// <param name="fixture">The owning <see cref="PlaywrightWebAppFixture"/>.</param>
    private sealed class E2EAuthStartupFilter(PlaywrightWebAppFixture fixture) : IStartupFilter
    {
        /// <summary>
        /// The owning fixture instance.
        /// </summary>
        private readonly PlaywrightWebAppFixture _fixture = fixture;

        /// <summary>
        /// Wraps the application pipeline with the test-only sign-in middleware.
        /// </summary>
        /// <param name="next">The downstream pipeline builder delegate.</param>
        /// <returns>An action configuring the complete <see cref="IApplicationBuilder"/>.</returns>
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                _ = app.Use(async (httpContext, pipelineNext) =>
                {
                    if (HttpMethods.IsGet(httpContext.Request.Method))
                    {
                        if (string.Equals(httpContext.Request.Path.Value, _signInRoute, StringComparison.Ordinal))
                        {
                            await this._fixture.HandleSignInRequestAsync(httpContext).ConfigureAwait(false);
                            return;
                        }

                        if (string.Equals(httpContext.Request.Path.Value, _viewerSignInRoute, StringComparison.Ordinal))
                        {
                            await this._fixture.HandleViewerSignInRequestAsync(httpContext).ConfigureAwait(false);
                            return;
                        }
                    }

                    await pipelineNext(httpContext).ConfigureAwait(false);
                });

                next(app);
            };
    }

    /// <summary>
    /// Manages isolated temporary filesystem directories for an E2E test server instance.
    /// </summary>
    private sealed class TempE2EDirectories : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TempE2EDirectories"/> class with unique temporary paths.
        /// </summary>
        public TempE2EDirectories()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-e2e-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        /// <summary>
        /// Gets the temporary root directory path.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Gets the temporary configuration directory path.
        /// </summary>
        public string ConfigDir { get; }

        /// <summary>
        /// Gets the temporary data directory path.
        /// </summary>
        public string DataDir { get; }

        /// <summary>
        /// Gets the temporary log directory path.
        /// </summary>
        public string LogDir { get; }

        /// <summary>
        /// Gets the temporary plugins directory path.
        /// </summary>
        public string PluginsDir { get; }

        /// <summary>
        /// Gets the temporary backups directory path.
        /// </summary>
        public string BackupDir { get; }

        /// <summary>
        /// Deletes the temporary directory tree if it still exists on disk.
        /// </summary>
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

    /// <summary>
    /// Deterministic in-memory <see cref="ITwitchManagementClient"/> for E2E browser testing without external Twitch Helix calls.
    /// </summary>
    private sealed class StubE2ETwitchManagementClient : ITwitchManagementClient
    {
        /// <summary>
        /// Deterministic identifier for the primary sample custom reward.
        /// </summary>
        private static readonly Guid _songRequestRewardId = Guid.Parse("11111111-1111-4111-8111-111111111111");

        /// <summary>
        /// Deterministic identifier for the secondary sample custom reward.
        /// </summary>
        private static readonly Guid _hydrateRewardId = Guid.Parse("22222222-2222-4222-8222-222222222222");

        /// <summary>
        /// Deterministic identifier for the sample unfulfilled redemption.
        /// </summary>
        private static readonly Guid _unfulfilledRedemptionId = Guid.Parse("33333333-3333-4333-8333-333333333333");

        /// <summary>
        /// Deterministic identifier for the sample fulfilled redemption.
        /// </summary>
        private static readonly Guid _fulfilledRedemptionId = Guid.Parse("44444444-4444-4444-8444-444444444444");

        /// <summary>
        /// Deterministic identifier for the sample prediction.
        /// </summary>
        private static readonly Guid _predictionId = Guid.Parse("55555555-5555-4555-8555-555555555555");

        /// <summary>
        /// Deterministic identifier for the Blue prediction outcome.
        /// </summary>
        private static readonly Guid _blueOutcomeId = Guid.Parse("66666666-6666-4666-8666-666666666666");

        /// <summary>
        /// Deterministic identifier for the Pink prediction outcome.
        /// </summary>
        private static readonly Guid _pinkOutcomeId = Guid.Parse("77777777-7777-4777-8777-777777777777");

        /// <summary>
        /// Deterministic connection and shard summary returned to Twitch UI components.
        /// </summary>
        private static readonly TwitchConnectionSummary _connectionSummary = new(
            IsConnected: true,
            BroadcasterId: "e2e-root-twitch-1",
            BroadcasterLogin: "e2e_root_admin",
            Shards: [new EventSubShardSnapshot("e2e-shard-1", 12, 12, 30, true, 0)],
            ShardSplitThreshold: 90,
            MaxSubscriptionsPerShard: 100,
            MaxConnectionsPerCredentialPair: 3);

        /// <summary>
        /// Deterministic sample custom rewards list.
        /// </summary>
        private static readonly IReadOnlyList<ChannelPointsReward> _rewards =
        [
            new ChannelPointsReward
            {
                Id = _songRequestRewardId,
                BroadcasterId = "e2e-root-twitch-1",
                BroadcasterLogin = "e2e_root_admin",
                BroadcasterName = "E2E Root Admin",
                Title = "Song Request",
                Prompt = "Suggest a track for the stream queue",
                Cost = 500,
                IsEnabled = true,
                IsPaused = false,
                IsInStock = true,
                IsUserInputRequired = true,
                RedemptionsRedeemedCurrentStream = 2,
            },
            new ChannelPointsReward
            {
                Id = _hydrateRewardId,
                BroadcasterId = "e2e-root-twitch-1",
                BroadcasterLogin = "e2e_root_admin",
                BroadcasterName = "E2E Root Admin",
                Title = "Hydrate",
                Prompt = "Remind the streamer to drink water",
                Cost = 100,
                IsEnabled = true,
                IsPaused = false,
                IsInStock = true,
                ShouldRedemptionsSkipRequestQueue = true,
                RedemptionsRedeemedCurrentStream = 4,
            },
        ];

        /// <summary>
        /// Deterministic sample redemptions including one unfulfilled and one fulfilled entry.
        /// </summary>
        private static readonly IReadOnlyList<ChannelPointsRedemption> _redemptions =
        [
            new ChannelPointsRedemption
            {
                Id = _unfulfilledRedemptionId,
                BroadcasterId = "e2e-root-twitch-1",
                BroadcasterLogin = "e2e_root_admin",
                BroadcasterName = "E2E Root Admin",
                UserId = "e2e-viewer-1",
                UserLogin = "e2e_viewer",
                UserName = "E2E Viewer",
                UserInput = "Play synthwave track #1",
                Status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
                RedeemedAt = new DateTime(2026, 6, 1, 18, 30, 0, DateTimeKind.Utc),
                Reward = new ChannelPointsReward
                {
                    Id = _songRequestRewardId,
                    Title = "Song Request",
                    Cost = 500,
                },
            },
            new ChannelPointsRedemption
            {
                Id = _fulfilledRedemptionId,
                BroadcasterId = "e2e-root-twitch-1",
                BroadcasterLogin = "e2e_root_admin",
                BroadcasterName = "E2E Root Admin",
                UserId = "e2e-viewer-2",
                UserLogin = "e2e_viewer_two",
                UserName = "E2E Viewer Two",
                UserInput = "Play lofi beats",
                Status = ChannelPointsRedemption.RedemptionStatus.Fulfilled,
                RedeemedAt = new DateTime(2026, 6, 1, 18, 15, 0, DateTimeKind.Utc),
                Reward = new ChannelPointsReward
                {
                    Id = _songRequestRewardId,
                    Title = "Song Request",
                    Cost = 500,
                },
            },
        ];

        /// <summary>
        /// Deterministic sample active prediction with two outcomes.
        /// </summary>
        private static readonly IReadOnlyList<Prediction> _predictions =
        [
            new Prediction
            {
                Id = _predictionId,
                BroadcasterId = "e2e-root-twitch-1",
                BroadcasterLogin = "e2e_root_admin",
                BroadcasterName = "E2E Root Admin",
                Title = "Will we win this match?",
                PredictionWindowSeconds = 120,
                Status = Prediction.PredictionStatus.Active,
                CreatedAt = new DateTime(2026, 6, 1, 18, 25, 0, DateTimeKind.Utc),
                Outcomes =
                [
                    new PredictionOutcome
                    {
                        Id = _blueOutcomeId,
                        Title = "Victory",
                        Color = PredictionOutcome.PredictionOutcomeColors.Blue,
                        Users = 14,
                        ChannelPoints = 6400,
                    },
                    new PredictionOutcome
                    {
                        Id = _pinkOutcomeId,
                        Title = "Defeat",
                        Color = PredictionOutcome.PredictionOutcomeColors.Pink,
                        Users = 9,
                        ChannelPoints = 3200,
                    },
                ],
            },
        ];

        /// <summary>
        /// Deterministic sample active poll with two choices.
        /// </summary>
        private static readonly IReadOnlyList<Poll> _polls =
        [
            new Poll
            {
                Id = "e2e-poll-1",
                BroadcasterId = "e2e-root-twitch-1",
                BroadcasterLogin = "e2e_root_admin",
                BroadcasterName = "E2E Root Admin",
                Title = "Next stream activity?",
                DurationSeconds = 120,
                Status = Poll.PollStatus.Active,
                ChannelPointsVotingEnabled = true,
                ChannelPointsPerVote = 100,
                StartedAt = new DateTime(2026, 6, 1, 18, 20, 0, DateTimeKind.Utc),
                Choices =
                [
                    new PollChoice
                    {
                        Id = "choice-1",
                        Title = "Ranked Arena",
                        Votes = 18,
                        ChannelPointsVotes = 6,
                    },
                    new PollChoice
                    {
                        Id = "choice-2",
                        Title = "Co-op Adventure",
                        Votes = 12,
                        ChannelPointsVotes = 4,
                    },
                ],
            },
        ];

        /// <inheritdoc />
        public ValueTask<TwitchConnectionSummary> GetConnectionSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_connectionSummary);

        /// <inheritdoc />
        public ValueTask DisconnectEventSubWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ChannelPointsReward>> GetCustomRewardsAsync(Guid workspaceId, bool onlyManageable = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_rewards);

        /// <inheritdoc />
        public ValueTask<ChannelPointsReward?> CreateCustomRewardAsync(Guid workspaceId, ChannelPointsRewardCreationParameters parameters, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ChannelPointsReward?>(_rewards[0]);

        /// <inheritdoc />
        public ValueTask<ChannelPointsReward?> UpdateCustomRewardAsync(Guid workspaceId, Guid rewardId, ChannelPointsRewardUpdateParameters parameters, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ChannelPointsReward?>(_rewards.FirstOrDefault(r => r.Id == rewardId) ?? _rewards[0]);

        /// <inheritdoc />
        public ValueTask<bool> DeleteCustomRewardAsync(Guid workspaceId, Guid rewardId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ChannelPointsRedemption>> GetRedemptionsAsync(Guid workspaceId, Guid rewardId, ChannelPointsRedemption.RedemptionStatus status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ChannelPointsRedemption>>(
                [.. _redemptions.Where(r => (r.Reward?.Id ?? rewardId) == rewardId && r.Status == status)]);

        /// <inheritdoc />
        public ValueTask<bool> UpdateRedemptionStatusAsync(Guid workspaceId, Guid rewardId, Guid redemptionId, bool fulfill, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Prediction>> GetPredictionsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_predictions);

        /// <inheritdoc />
        public ValueTask<Prediction?> CreatePredictionAsync(Guid workspaceId, PredictionCreationParameters parameters, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Prediction?>(_predictions[0]);

        /// <inheritdoc />
        public ValueTask<Prediction?> EndPredictionAsync(Guid workspaceId, Guid predictionId, Prediction.PredictionStatus status, Guid? winningOutcomeId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Prediction?>(_predictions[0] with { Status = status, WinningOutcomeId = winningOutcomeId });

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Poll>> GetPollsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_polls);

        /// <inheritdoc />
        public ValueTask<Poll?> CreatePollAsync(Guid workspaceId, PollCreationParameters parameters, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Poll?>(_polls[0]);

        /// <inheritdoc />
        public ValueTask<Poll?> EndPollAsync(Guid workspaceId, string pollId, Poll.PollStatus status, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Poll?>(_polls[0] with { Status = status });
    }
}
