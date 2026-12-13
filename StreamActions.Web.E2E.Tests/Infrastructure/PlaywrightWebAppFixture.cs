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
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Permissions;
using StreamActions.Core.Polls;
using StreamActions.Core.Quotes;
using StreamActions.Core.Scripting;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using DaemonProgram = StreamActions.Daemon.Program;

namespace StreamActions.Web.E2E.Tests.Infrastructure;

/// <summary>
/// xUnit collection definition sharing a single <see cref="PlaywrightWebAppFixture"/> Kestrel server and Chromium browser across E2E tests.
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
/// with seeded SQLite data, a test-only cookie sign-in endpoint, and a shared headless Chromium <see cref="IBrowser"/>.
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
    /// Test-only HTTP GET route that issues an authenticated <see cref="AuthClaims.AuthCookieName"/> session cookie.
    /// </summary>
    private const string _signInRoute = "/__e2e/signin";

    /// <summary>
    /// Isolated temporary directory hierarchy for test configuration, SQLite database, logs, plugins, and backups.
    /// </summary>
    private readonly TempE2EDirectories _dirs = new();

    /// <summary>
    /// Shared Playwright runtime instance.
    /// </summary>
    private IPlaywright? _playwright;

    /// <summary>
    /// Shared headless Chromium browser instance.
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
    /// Starts the in-process Kestrel server, seeds deterministic SQLite test data, and launches headless Chromium.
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

        this._playwright = await Playwright.CreateAsync().ConfigureAwait(false);
        this._browser = await this._playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Disposes the Chromium browser, Playwright runtime, Kestrel host, and temporary directories.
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
    public async Task<IBrowserContext> CreateContextAsync(
        int width,
        int height,
        bool hasTouch = false,
        string? theme = null,
        string? culture = null,
        bool authenticated = false)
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

        if (authenticated)
        {
            Uri signInUri = new(this.BaseUri, _signInRoute);
            IAPIResponse response = await context.APIRequest.GetAsync(signInUri.ToString()).ConfigureAwait(false);
            if (!response.Ok)
            {
                throw new InvalidOperationException($"Test sign-in endpoint returned HTTP {response.Status}.");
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
            _ = services.AddSingleton<IStartupFilter>(new E2EAuthStartupFilter(this)));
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
    /// Startup filter that intercepts <see cref="_signInRoute"/> exclusively in the E2E test host to establish authenticated cookies without external OAuth calls.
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
                    if (HttpMethods.IsGet(httpContext.Request.Method)
                        && string.Equals(httpContext.Request.Path.Value, _signInRoute, StringComparison.Ordinal))
                    {
                        await this._fixture.HandleSignInRequestAsync(httpContext).ConfigureAwait(false);
                        return;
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
}
