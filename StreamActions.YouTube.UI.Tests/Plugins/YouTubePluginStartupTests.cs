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

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.Abstractions.Templates;
using StreamActions.Core;
using StreamActions.Core.Actions;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Daemon.Platforms;
using StreamActions.Scripting.Runtime;
using StreamActions.Web.Abstractions;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Actions;
using StreamActions.YouTube.UI.Commands;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Plugins;
using StreamActions.YouTube.UI.Services;
using StreamActions.YouTube.UI.Tests.TestDoubles;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.YouTube.UI.Tests.Plugins;

/// <summary>
/// Integration tests for <see cref="YouTubePluginStartup"/>, <see cref="YouTubePlatformPlugin"/>,
/// <see cref="YouTubePlatformUiModule"/>, <see cref="YouTubeUiScriptVideoProvider"/>, and embedded locale assets.
/// </summary>
public sealed class YouTubePluginStartupTests
{
    #region ConfigureServices

    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task ConfigureServicesRegistersAllYouTubeServicesPermissionsNavActionsTagsAndCommands()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddHybridCache();
        _ = services.AddSingleton<IPermissionService>(static _ => new StubPermissionService(static (_, _, _) => true));
        _ = services.AddSingleton<IInboundChatMessageIngress>(static _ => new RecordingInboundChatIngress());
        _ = services.AddSingleton<IPlatformEventCoordinator>(static _ => new RecordingPlatformEventCoordinator());
        _ = services.AddScoped<IPlatformSessionCredentialProvider>(static _ => new StubPlatformSessionCredentialProvider());
        _ = services.AddStreamActionsCore(configuration);

        PluginHostEnvironment environment = new(
            "StreamActions.YouTube.UI",
            new DefaultNodeTopology(new NodeBootstrapOptions()));

        new YouTubePluginStartup().ConfigureServices(services, environment);

        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(true))
        {
            IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
            YouTubePlatformPlugin ytPlugin = plugins.OfType<YouTubePlatformPlugin>().Should().ContainSingle().Subject;
            _ = ytPlugin.Id.Should().Be("platform.youtube");
            _ = ytPlugin.Name.Should().Be("YouTube");
            _ = ytPlugin.RequiredPlatformId.Should().Be("youtube");

            IPermissionRegistry permRegistry = provider.GetRequiredService<IPermissionRegistry>();
            await ytPlugin.InitializeAsync(
                new TestPluginContext(provider, provider.GetRequiredService<IEventBus>()),
                ct);

            string[] expectedPermissions =
            [
                YouTubeUiPermissions.UiYouTubeView,
                YouTubeUiPermissions.UiYouTubeManage,
                YouTubeActionPermissions.ChatSend,
                YouTubeActionPermissions.ChatDelete,
                YouTubeActionPermissions.ModerationTimeout,
                YouTubeActionPermissions.ModerationBan,
                YouTubeActionPermissions.ModerationUnban,
                YouTubeActionPermissions.BroadcastUpdate,
                YouTubeActionPermissions.BroadcastCuepoint,
                YouTubeActionPermissions.VideosGetLatest,
                YouTubeActionPermissions.ChaptersCreate,
                YouTubeActionPermissions.ChaptersUpdateDescription,
            ];
            foreach (string key in expectedPermissions)
            {
                _ = permRegistry.GetByKey(key).Should().NotBeNull($"permission '{key}' must be registered");
            }

            IPlatformUiModule ytUi = provider.GetServices<IPlatformUiModule>()
                .OfType<YouTubePlatformUiModule>()
                .Should()
                .ContainSingle()
                .Subject;
            _ = ytUi.PlatformId.Should().Be("youtube");
            _ = ytUi.DisplayName.Should().Be("YouTube Live");
            _ = ytUi.LocalizationModule.Should().Be("youtube");
            _ = ytUi.DisplayNameKey.Should().Be("ui.youtube.displayName");
            _ = ytUi.GetNavigationCategories(PlatformRole.Primary).Should().ContainSingle(static c =>
                c.DefaultExpanded && c.Items.Any(static i => i.Route == "/youtube/live"));
            _ = ytUi.GetNavigationCategories(PlatformRole.SimulcastPeer).Should().ContainSingle(static c => !c.DefaultExpanded);
            _ = ytUi.GetNavigationCategories(PlatformRole.Addon).Should().ContainSingle(static c => !c.DefaultExpanded);
            _ = ytUi.GetDashboardWidgets(PlatformRole.Primary).Should().ContainSingle(static w => w.WidgetId == "youtube-status");
            _ = ytUi.GetDashboardWidgets(PlatformRole.SimulcastPeer).Should().ContainSingle(static w => w.WidgetId == "youtube-status");
            _ = ytUi.GetDashboardWidgets(PlatformRole.Addon).Should().BeEmpty();

            YouTubePlatformOAuthProvider oauth = provider.GetServices<IPlatformOAuthProvider>()
                .OfType<YouTubePlatformOAuthProvider>()
                .Should()
                .ContainSingle()
                .Subject;
            _ = ytPlugin.RequiredPlatformScopes["youtube"].Should().BeEquivalentTo(oauth.DefaultBroadcasterScopes);
            _ = provider.GetRequiredService<IOptions<YouTubePluginOptions>>().Value.Should().NotBeNull();
            _ = provider.GetRequiredService<IOptions<YouTubeOAuthEndpointOptions>>().Value.Should().NotBeNull();

            using IServiceScope scope = provider.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<IYouTubeWorkspaceSessionProvider>().Should().BeOfType<YouTubeWorkspaceSessionProvider>();
            _ = scope.ServiceProvider.GetRequiredService<IYouTubeLiveManagementService>().Should().BeOfType<YouTubeLiveManagementService>();
            _ = provider.GetRequiredService<IYouTubeQuotaBudgetService>().Should().BeOfType<YouTubeQuotaBudgetService>();
            _ = provider.GetRequiredService<IYouTubeBroadcastResolver>().Should().BeOfType<YouTubeBroadcastResolver>();
            _ = provider.GetRequiredService<IYouTubeChapterTracker>().Should().BeOfType<YouTubeChapterTracker>();
            _ = provider.GetRequiredService<IYouTubeLatestVideosService>().Should().BeOfType<YouTubeLatestVideosService>();
            _ = services.Should().ContainSingle(static d =>
                d.ServiceType == typeof(IHostedService)
                && d.ImplementationType == typeof(YouTubeBroadcastPollingHostedService));
            _ = provider.GetServices<IChatPlatform>().OfType<YouTubeChatPlatform>().Should().ContainSingle();
            _ = provider.GetServices<IOutboundChatInterceptor>().OfType<YouTubeOutboundChatInterceptor>().Should().ContainSingle();
            _ = services.Should().ContainSingle(static d =>
                d.ServiceType == typeof(IBuiltInCommandHandler)
                && d.ImplementationType == typeof(YouTubeMarkerCommandHandler));
            _ = ActivatorUtilities.CreateInstance<YouTubeMarkerCommandHandler>(provider).Should().NotBeNull();
            _ = provider.GetServices<IActionBlockPredicateProvider>().OfType<YouTubeActionBlockPredicateProvider>().Should().ContainSingle();

            IReadOnlyList<ICommandTagHandler> ytTags =
            [
                .. provider.GetServices<ICommandTagHandler>()
                    .Where(static h => string.Equals(h.PlatformId, "youtube", StringComparison.OrdinalIgnoreCase)),
            ];
            _ = ytTags.Select(static t => t.TagName).Should().BeEquivalentTo(["yt_latest_video", "yt_latest_short", "yt_chapters"]);

            IReadOnlyList<IPlatformActionHandler> ytActions =
            [
                .. provider.GetServices<IPlatformActionHandler>()
                    .Where(static a => string.Equals(a.PlatformId, "youtube", StringComparison.OrdinalIgnoreCase)),
            ];
            _ = ytActions.Select(static a => a.ActionId).Should().BeEquivalentTo(
            [
                "youtube.api.videos.get_latest",
                "youtube.create_chapter_marker",
                "youtube.api.chat.delete_message",
                "youtube.api.moderation.timeout_user",
                "youtube.api.moderation.ban_user",
                "youtube.api.moderation.unban_user",
                "youtube.api.broadcast.update_metadata",
                "youtube.api.broadcast.insert_cuepoint",
            ]);

            await ytPlugin.ShutdownAsync(ct);
        }
    }

    /// <summary>
    /// Verifies that <see cref="YouTubePluginStartup.ConfigureServices"/> passes strict DI scope and build validation,
    /// resolves cleanly alongside <c>StreamActions.Core</c> singletons without cycles, and starts and stops
    /// <see cref="YouTubeBroadcastPollingHostedService"/> without hanging.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task ConfigureServicesWithValidateScopesAndValidateOnBuildResolvesAllServicesWithoutCyclesAndStartsHostedServiceCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PluginHostEnvironment environment = new(
            "StreamActions.YouTube.UI",
            new DefaultNodeTopology(new NodeBootstrapOptions()));

        ServiceCollection strictServices = new();
        _ = strictServices.AddLogging();
        _ = strictServices.AddHybridCache();
        _ = strictServices.AddHttpClient();
        _ = strictServices.AddSingleton<TimeProvider>(TimeProvider.System);
        _ = strictServices.AddSingleton<INodeTopology>(new DefaultNodeTopology(new NodeBootstrapOptions()));
        _ = strictServices.AddSingleton<IWorkspaceKeyValueStore>(static _ => new InMemoryWorkspaceKeyValueStore());
        _ = strictServices.AddSingleton<IInboundChatMessageIngress>(static _ => new RecordingInboundChatIngress());
        _ = strictServices.AddSingleton<IPlatformEventCoordinator>(static _ => new RecordingPlatformEventCoordinator());
        _ = strictServices.AddScoped<IPermissionService>(static _ => new StubPermissionService(static (_, _, _) => true));
        _ = strictServices.AddScoped<IPlatformSessionCredentialProvider>(static _ => new StubPlatformSessionCredentialProvider());
        new YouTubePluginStartup().ConfigureServices(strictServices, environment);

        ServiceProvider strictProvider = strictServices.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });

        await using (strictProvider.ConfigureAwait(true))
        {
            _ = strictProvider.GetServices<IBuiltInCommandHandler>()
                .OfType<YouTubeMarkerCommandHandler>()
                .Should()
                .ContainSingle();
            _ = strictProvider.GetServices<IActionBlockPredicateProvider>()
                .OfType<YouTubeActionBlockPredicateProvider>()
                .Should()
                .ContainSingle();
            _ = strictProvider.GetRequiredService<YouTubeLiveChatEventNormalizer>().Should().NotBeNull();
            _ = strictProvider.GetRequiredService<IYouTubeBroadcastResolver>().Should().NotBeNull();

            AsyncServiceScope scope = strictProvider.CreateAsyncScope();
            await using (scope.ConfigureAwait(true))
            {
                _ = scope.ServiceProvider.GetRequiredService<IYouTubeWorkspaceSessionProvider>().Should().NotBeNull();
                _ = scope.ServiceProvider.GetRequiredService<IYouTubeLiveManagementService>().Should().NotBeNull();
            }

            YouTubeBroadcastPollingHostedService hostedService = strictProvider.GetServices<IHostedService>()
                .OfType<YouTubeBroadcastPollingHostedService>()
                .Should()
                .ContainSingle()
                .Subject;

            await hostedService.StartAsync(ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
            await hostedService.StopAsync(ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
        }

        ServiceCollection coreServices = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = coreServices.AddLogging();
        _ = coreServices.AddHybridCache();
        _ = coreServices.AddHttpClient();
        _ = coreServices.AddScoped<IPermissionService>(static _ => new StubPermissionService(static (_, _, _) => true));
        _ = coreServices.AddScoped<IPlatformSessionCredentialProvider>(static _ => new StubPlatformSessionCredentialProvider());
        _ = coreServices.AddStreamActionsCore(configuration);
        new YouTubePluginStartup().ConfigureServices(coreServices, environment);

        ServiceProvider coreProvider = coreServices.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        await using (coreProvider.ConfigureAwait(true))
        {
            _ = coreProvider.GetRequiredService<IYouTubeBroadcastResolver>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<YouTubeChatPlatform>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<IInboundChatMessageIngress>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<IPlatformEventCoordinator>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<IOutboundChatDispatcher>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<IActionBlockCatalog>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<IActionBlockTriggerDispatcher>().Should().NotBeNull();
            _ = coreProvider.GetRequiredService<IBuiltInCommandRegistry>().Should().NotBeNull();
            _ = coreProvider.GetServices<IHostedService>()
                .OfType<YouTubeBroadcastPollingHostedService>()
                .Should()
                .ContainSingle();
        }
    }

    [Fact]
    [Trait("Member", "EmbeddedLocale")]
    public void EmbeddedLocaleEnUsJsonContainsExpectedYouTubeKeys()
    {
        string? resourceName = typeof(YouTubePluginStartup).Assembly
            .GetManifestResourceNames()
            .FirstOrDefault(static n => n.EndsWith("youtube.json", StringComparison.OrdinalIgnoreCase));

        _ = resourceName.Should().NotBeNull();
        using Stream stream = typeof(YouTubePluginStartup).Assembly.GetManifestResourceStream(resourceName!)!;
        using JsonDocument doc = JsonDocument.Parse(stream);
        JsonElement yt = doc.RootElement.GetProperty("ui").GetProperty("youtube");
        _ = yt.GetProperty("displayName").GetString().Should().Be("YouTube Live");
        _ = yt.GetProperty("nav").GetProperty("liveAndChapters").GetString().Should().Be("Live & Chapters");
        _ = yt.GetProperty("chapters").GetProperty("copy").GetString().Should().Be("Copy Chapters");
    }

    #endregion ConfigureServices

    #region YouTubeUiScriptVideoProvider

    [Fact]
    [Trait("Member", "GetLatestVideosAsync")]
    public async Task YouTubeUiScriptVideoProviderDelegatesToIYouTubeLatestVideosServiceAndMapsVideoAndShort()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        StubLatestVideosService stubService = new(new YouTubeLatestVideosResult
        {
            UploadsPlaylistId = "UU123",
            Videos =
            [
                new Video
                {
                    Id = "vid-long-1",
                    Snippet = new VideoSnippet
                    {
                        Title = "Deep Dive",
                        Description = "Long form video",
                        ChannelId = "UC123",
                        PublishedAt = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc),
                        Tags = ["dotnet", "streaming"],
                    },
                    ContentDetails = new VideoContentDetails { DurationString = "PT12M5S" },
                    Statistics = new VideoStatistics { ViewCount = 4200 },
                },
                new Video
                {
                    Id = "vid-short-1",
                    Snippet = new VideoSnippet
                    {
                        Title = "Quick Tip",
                        Description = "Short clip",
                        ChannelId = "UC123",
                        PublishedAt = new DateTime(2026, 6, 2, 12, 0, 0, DateTimeKind.Utc),
                    },
                    ContentDetails = new VideoContentDetails { DurationString = "PT45S" },
                },
            ],
        });

        ServiceCollection services = new();
        _ = services.AddSingleton<IYouTubeLatestVideosService>(stubService);
        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(true))
        {
            YouTubeUiScriptVideoProvider bridge = new(provider.GetRequiredService<IServiceScopeFactory>());
            IReadOnlyList<YouTubeScriptVideoItem> items = await bridge.GetLatestVideosAsync(
                workspaceId,
                new YouTubeScriptLatestVideosRequest(Type: "all", MaxResults: 5, ExcludeLive: true, TitleQuery: "Tip"),
                ct);

            _ = stubService.LastQuery.Should().NotBeNull();
            _ = stubService.LastQuery!.FilterType.Should().Be(YouTubeVideoFilterType.All);
            _ = stubService.LastQuery.TitleQuery.Should().Be("Tip");

            _ = items.Should().HaveCount(2);
            _ = items[0].IsShort.Should().BeFalse();
            _ = items[0].Url.Should().Be("https://www.youtube.com/watch?v=vid-long-1");
            _ = items[0].ViewCount.Should().Be(4200);
            _ = items[1].IsShort.Should().BeTrue();
            _ = items[1].Url.Should().Be("https://www.youtube.com/shorts/vid-short-1");

            IReadOnlyList<YouTubeScriptVideoItem> empty = await bridge
                .GetLatestVideosAsync(Guid.Empty, new YouTubeScriptLatestVideosRequest(), ct)
;
            _ = empty.Should().BeEmpty();
        }
    }

    #endregion YouTubeUiScriptVideoProvider

    #region Private Helpers

    private sealed class TestPluginContext(IServiceProvider services, IEventBus eventBus) : IPluginContext
    {
        public IServiceProvider Services => services;
        public IEventBus EventBus => eventBus;
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    private sealed class StubLatestVideosService(YouTubeLatestVideosResult result) : IYouTubeLatestVideosService
    {
        public YouTubeLatestVideosQuery? LastQuery { get; private set; }

        public ValueTask<YouTubeLatestVideosResult> GetLatestAsync(
            Guid workspaceId,
            YouTubeLatestVideosQuery? query = null,
            CancellationToken cancellationToken = default)
        {
            this.LastQuery = query;
            return ValueTask.FromResult(result);
        }
    }

    #endregion Private Helpers
}
