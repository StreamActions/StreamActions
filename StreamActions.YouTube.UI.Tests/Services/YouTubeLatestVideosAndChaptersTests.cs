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

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Templates;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Actions;
using StreamActions.YouTube.UI.Commands;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Plugins;
using StreamActions.YouTube.UI.Services;
using StreamActions.YouTube.UI.Templates;
using StreamActions.YouTube.UI.Tests.TestDoubles;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.YouTube.UI.Tests.Services;

/// <summary>
/// Tests for <see cref="YouTubeLatestVideosService"/>, <see cref="YouTubeActionBlockCatalogFactory"/>,
/// <see cref="YouTubeActionBlockPredicateProvider"/>, <see cref="YouTubeCommandTagHandlers"/>,
/// <see cref="YouTubeChapterTracker"/>, and <see cref="YouTubeMarkerCommandHandler"/>.
/// </summary>
public sealed class YouTubeLatestVideosAndChaptersTests
{
    private static readonly string[] _videoTags = ["csharp"];
    private static readonly string[] _shortTags = ["tips"];

    #region LatestVideosActionsAndTags

    [Fact]
    [Trait("Member", "GetLatestAsync")]
    public async Task LatestVideosServiceActionBlockAndTagHandlersCacheUploadsPlaylistNeverCallSearchList()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 19, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kvStore = new();
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            switch (ctx.Request.Path.Value)
            {
                case "/channels":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "UC-chan",
                                contentDetails = new { relatedPlaylists = new { uploads = "UU-uploads-1" } },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;

                case "/playlistItems":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new { contentDetails = new { videoId = "vid-1" } },
                            new { contentDetails = new { videoId = "short-1" } },
                        },
                    })).ConfigureAwait(false);
                    return;

                case "/videos":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "vid-1",
                                snippet = new { title = "Full Video", channelId = "UC-chan", liveBroadcastContent = "none", tags = _videoTags },
                                contentDetails = new { duration = "PT15M0S" },
                                statistics = new { viewCount = 1500 },
                            },
                            new
                            {
                                id = "short-1",
                                snippet = new { title = "Quick Short", channelId = "UC-chan", liveBroadcastContent = "none", tags = _shortTags },
                                contentDetails = new { duration = "PT45S" },
                                statistics = new { viewCount = 9000 },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;

                default:
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
            }
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {

            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);

            ServiceCollection services = new();
            _ = services.AddHybridCache();
            _ = services.AddSingleton<IYouTubeWorkspaceSessionProvider>(sessionProvider);
            ServiceProvider sp = services.BuildServiceProvider();
            await using (sp.ConfigureAwait(true))
            {
                HybridCache hybridCache = sp.GetRequiredService<HybridCache>();
                YouTubeLatestVideosService latestService = new(
                    sessionProvider,
                    kvStore,
                    hybridCache,
                    quotaService,
                    new YouTubePluginOptions { LatestVideosCacheTtl = TimeSpan.FromMinutes(10) },
                    timeProvider: timeProvider);

                YouTubeChapterTracker chapterTracker = new(kvStore, sessionProvider, timeProvider: timeProvider);
                _ = await chapterTracker.RecordMarkerAsync(workspaceId, "Opening", "manual", TimeSpan.Zero, ct);

                ServiceCollection actionServices = new();
                _ = actionServices.AddSingleton<IYouTubeWorkspaceSessionProvider>(sessionProvider);
                _ = actionServices.AddSingleton<IYouTubeLatestVideosService>(latestService);
                _ = actionServices.AddSingleton<IYouTubeChapterTracker>(chapterTracker);
                ServiceProvider actionSp = actionServices.BuildServiceProvider();
                await using (actionSp.ConfigureAwait(true))
                {
                    IPlatformActionHandler getLatestHandler = YouTubeActionBlockCatalogFactory.CreateDefaultActions()
                        .Single(static a => a.ActionId == "youtube.api.videos.get_latest");
                    _ = getLatestHandler.CategoryPath.Should().Equal(["YouTube", "Videos"]);

                    StubActionExecutionContext actionContext = new(workspaceId, actionSp);
                    string? json = await getLatestHandler.ExecuteAsync(
                        actionContext,
                        new Dictionary<string, string>
                        {
                            ["type"] = "video",
                            ["maxResults"] = "5",
                            ["excludeLive"] = "true",
                        },
                        ct);

                    _ = json.Should().NotBeNullOrWhiteSpace();
                    _ = json.Should().Contain("Full Video").And.NotContain("Quick Short");
                    _ = mockServer.Requests.Should().NotContain(static r => r.Path.Contains("search", StringComparison.OrdinalIgnoreCase));
                    _ = (await kvStore.GetStringAsync(workspaceId, YouTubeLatestVideosService.ChannelMetadataTableName, "UC-chan", YouTubeLatestVideosService.UploadsPlaylistVariableName, null, ct))
                        .Should().Be("UU-uploads-1");

                    // Second identical query is served from HybridCache with zero additional HTTP calls.
                    int reqCountBeforeCache = mockServer.Requests.Count;
                    _ = await latestService.GetLatestAsync(
                        workspaceId,
                        new YouTubeLatestVideosQuery(YouTubeVideoFilterType.Video, MaxResults: 5, ExcludeLive: true),
                        ct);
                    _ = mockServer.Requests.Count.Should().Be(reqCountBeforeCache);

                    // Tag handlers: {yt_latest_video}, {yt_latest_short}, {yt_chapters}
                    StubTagEvaluationContext tagContext = new(workspaceId, actionSp);
                    IReadOnlyList<ICommandTagHandler> tagHandlers = YouTubeCommandTagHandlers.CreateDefaultHandlers();

                    TagResult latestVideoTag = await tagHandlers.Single(static h => h.TagName == "yt_latest_video")
                        .EvaluateAsync(tagContext, [], ct);
                    _ = latestVideoTag.Value.Should().Be("Full Video — https://www.youtube.com/watch?v=vid-1");

                    TagResult latestShortTag = await tagHandlers.Single(static h => h.TagName == "yt_latest_short")
                        .EvaluateAsync(tagContext, [], ct);
                    _ = latestShortTag.Value.Should().Be("Quick Short — https://www.youtube.com/shorts/short-1");

                    TagResult chaptersTag = await tagHandlers.Single(static h => h.TagName == "yt_chapters")
                        .EvaluateAsync(tagContext, [], ct);
                    _ = chaptersTag.Value.Should().Be("00:00:00 Opening");
                }
            }
        }
    }

    #endregion LatestVideosActionsAndTags

    #region ChapterTrackerAndMarkerCommand

    [Fact]
    [Trait("Member", "OnStreamEndedAsync")]
    public async Task ChapterTrackerAndMarkerCommandRecordTimestampsEnforceRoleGatingAndAutoAppendIdempotently()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 19, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kvStore = new();
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);

        string currentVideoDescription = "Original video description.";
        int videoUpdateCount = 0;

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            if (ctx.Request.Path == "/videos" && ctx.Request.Method == "GET")
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    items = new[]
                    {
                        new
                        {
                            id = "bc-vod-1",
                            snippet = new
                            {
                                title = "VOD Title",
                                categoryId = "20",
                                description = currentVideoDescription,
                            },
                        },
                    },
                })).ConfigureAwait(false);
                return;
            }

            if (ctx.Request.Path == "/videos" && ctx.Request.Method == "PUT")
            {
                videoUpdateCount++;
                using JsonDocument doc = JsonDocument.Parse(ctx.RequestServices is not null ? "{}" : "{}");
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { id = "bc-vod-1" })).ConfigureAwait(false);
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);
            YouTubeChapterTracker tracker = new(kvStore, sessionProvider, new YouTubePluginOptions(), timeProvider);

            // Start stream at 19:00:00Z
            await tracker.OnStreamStartedAsync(workspaceId, "bc-vod-1", timeProvider.GetUtcNow(), "Intro", ct);

            // Advance 12m34s and invoke !marker as viewer (rejected) then moderator (accepted)
            timeProvider.Advance(new TimeSpan(0, 12, 34));
            YouTubeMarkerCommandHandler markerCmd = new(tracker);

            ChatMessage viewerMsg = new(
                workspaceId,
                "youtube",
                "m-1",
                new ChatUser("youtube", "UC-viewer", "@viewer", "Viewer", PlatformUserDesignations.None),
                new ChatChannel(workspaceId, "youtube", "UC-chan", "@streamer"),
                "!marker Boss Fight",
                timeProvider.GetUtcNow());
            BuiltInCommandContext viewerCtx = new(
                new ChatCommand(
                    viewerMsg.WorkspaceId,
                    viewerMsg.PlatformId,
                    viewerMsg.MessageId,
                    viewerMsg.Sender,
                    viewerMsg.Channel,
                    viewerMsg.RawText,
                    viewerMsg.ReceivedAtUtc,
                    "!",
                    "marker",
                    ["Boss", "Fight"],
                    "Boss Fight"),
                "youtube.marker",
                "marker",
                false,
                ["Boss", "Fight"],
                "Boss Fight");
            await markerCmd.ExecuteAsync(viewerCtx, ct);
            _ = viewerCtx.SentResponses.Should().ContainSingle(static s => s.Contains("broadcaster or moderators", StringComparison.OrdinalIgnoreCase));

            ChatMessage modMsg = viewerMsg with
            {
                Sender = new ChatUser("youtube", "UC-mod", "@mod", "Mod", PlatformUserDesignations.Moderator),
            };
            BuiltInCommandContext modCtx = new(
                new ChatCommand(
                    modMsg.WorkspaceId,
                    modMsg.PlatformId,
                    modMsg.MessageId,
                    modMsg.Sender,
                    modMsg.Channel,
                    modMsg.RawText,
                    modMsg.ReceivedAtUtc,
                    "!",
                    "marker",
                    ["Boss", "Fight"],
                    "Boss Fight"),
                "youtube.marker",
                "marker",
                false,
                ["Boss", "Fight"],
                "Boss Fight");
            await markerCmd.ExecuteAsync(modCtx, ct);
            _ = modCtx.SentResponses.Should().ContainSingle(static s => s.Contains("00:12:34", StringComparison.Ordinal) && s.Contains("Boss Fight", StringComparison.Ordinal));

            string formatted = await tracker.FormatChaptersBlockAsync(workspaceId, ct);
            _ = formatted.Should().Be("00:00:00 Intro\n00:12:34 Boss Fight");

            // Enable auto-append and trigger stream end
            await tracker.SetAutoAppendEnabledAsync(workspaceId, true, ct);
            YouTubeChapterAutoAppendResult appendResult = await tracker.OnStreamEndedAsync(workspaceId, "bc-vod-1", ct);
            _ = appendResult.Attempted.Should().BeTrue();
            _ = appendResult.Succeeded.Should().BeTrue();
            _ = videoUpdateCount.Should().Be(1);

            // Extract updated description sent in PUT and verify idempotency on second OnStreamEndedAsync call
            RecordedHttpRequest putReq = mockServer.Requests.Last(static r => r.Method == "PUT" && r.Path == "/videos");
            using JsonDocument putDoc = JsonDocument.Parse(putReq.Body);
            string updatedDescription = putDoc.RootElement.GetProperty("snippet").GetProperty("description").GetString()!;
            _ = updatedDescription.Should().Contain("Original video description.").And.Contain("Chapters:\n00:00:00 Intro\n00:12:34 Boss Fight");

            currentVideoDescription = updatedDescription;
            YouTubeChapterAutoAppendResult secondResult = await tracker.OnStreamEndedAsync(workspaceId, "bc-vod-1", ct);
            _ = secondResult.Succeeded.Should().BeTrue();
            _ = videoUpdateCount.Should().Be(1, "idempotent description should not issue a redundant videos.update call");
        }
    }

    #endregion ChapterTrackerAndMarkerCommand

    #region RemainingActionsAndPredicates

    [Fact]
    [Trait("Member", "CreateDefaultActions")]
    public async Task RemainingYouTubeActionBlocksAndPredicatesExecuteCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 19, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        quotaService.RecordConsumption("yt-client-1", "seed", 2_500); // 25%

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            if (ctx.Request.Method == "DELETE")
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status200OK;
            await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { id = "op-ok-1" })).ConfigureAwait(false);
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);
            YouTubeChatPlatform chatPlatform = new(sessionProvider, new YouTubeLiveChatEventNormalizer());
            await using (chatPlatform.ConfigureAwait(true))
            {
                YouTubeBroadcastResolver resolver = new(sessionProvider, quotaService, chatPlatform, timeProvider: timeProvider);
                await using (resolver.ConfigureAwait(true))
                {
                    YouTubeChapterTracker chapterTracker = new(new InMemoryWorkspaceKeyValueStore(), sessionProvider, timeProvider: timeProvider);

                    // Seed active broadcast state via resolver mock
                    await resolver.RegisterWorkspaceAsync(workspaceId, ct);

                    ServiceCollection services = new();
                    _ = services.AddSingleton<IYouTubeWorkspaceSessionProvider>(sessionProvider);
                    _ = services.AddSingleton<IYouTubeBroadcastResolver>(resolver);
                    _ = services.AddSingleton<IYouTubeChapterTracker>(chapterTracker);
                    _ = services.AddSingleton<IYouTubeQuotaBudgetService>(quotaService);
                    ServiceProvider sp = services.BuildServiceProvider();
                    await using (sp.ConfigureAwait(true))
                    {
                        Dictionary<string, IPlatformActionHandler> handlers = YouTubeActionBlockCatalogFactory.CreateDefaultActions()
                            .ToDictionary(static h => h.ActionId, StringComparer.Ordinal);
                        StubActionExecutionContext ctx = new(workspaceId, sp, channelId: "chat-1");

                        _ = await handlers["youtube.create_chapter_marker"].ExecuteAsync(ctx, new Dictionary<string, string> { ["label"] = "Q&A" }, ct);
                        _ = await handlers["youtube.api.chat.delete_message"].ExecuteAsync(ctx, new Dictionary<string, string> { ["messageId"] = "m-9" }, ct);
                        _ = await handlers["youtube.api.moderation.timeout_user"].ExecuteAsync(ctx, new Dictionary<string, string> { ["channelId"] = "UC-u", ["durationSeconds"] = "60" }, ct);
                        _ = await handlers["youtube.api.moderation.ban_user"].ExecuteAsync(ctx, new Dictionary<string, string> { ["channelId"] = "UC-u" }, ct);
                        _ = await handlers["youtube.api.moderation.unban_user"].ExecuteAsync(ctx, new Dictionary<string, string> { ["banId"] = "ban-1" }, ct);
                        _ = await handlers["youtube.api.broadcast.update_metadata"].ExecuteAsync(ctx, new Dictionary<string, string> { ["broadcastId"] = "bc-1", ["title"] = "Updated Title" }, ct);
                        _ = await handlers["youtube.api.broadcast.insert_cuepoint"].ExecuteAsync(ctx, new Dictionary<string, string> { ["broadcastId"] = "bc-1", ["durationSeconds"] = "30" }, ct);

                        _ = mockServer.Requests.Should().Contain(static r => r.Path == "/liveBroadcasts" && r.Method == "PUT");
                        _ = mockServer.Requests.Should().Contain(static r => r.Path == "/liveBroadcasts/cuepoint" && r.Method == "POST");

                        YouTubeActionBlockPredicateProvider predProvider = new(
                            sp.GetRequiredService<IServiceScopeFactory>(),
                            resolver,
                            quotaService);
                        ActionBlockPredicateContext predCtx = new()
                        {
                            WorkspaceId = workspaceId,
                            PlatformId = "youtube",
                            ServiceProvider = sp,
                        };

                        ActionBlockPredicateResolution isLive = await predProvider.TryResolveAsync("YouTube.Stream.IsLive", predCtx, ct);
                        _ = isLive.Handled.Should().BeTrue();
                        _ = isLive.Value.Should().Be("false");

                        ActionBlockPredicateResolution quotaPct = await predProvider.TryResolveAsync("YouTube.Quota.PercentUsed", predCtx, ct);
                        _ = quotaPct.Handled.Should().BeTrue();
                        _ = quotaPct.Value.Should().Be("31.22");
                    }
                }
            }
        }
    }

    [Fact]
    [Trait("Member", "GetSummaryAsync")]
    public async Task LiveManagementServiceLoadsSummaryRefreshesAndManagesChapters()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid missingWorkspace = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 19, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kvStore = new();
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            switch (ctx.Request.Path.Value)
            {
                case "/liveBroadcasts":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { items = Array.Empty<object>() })).ConfigureAwait(false);
                    return;

                case "/channels":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "UC-chan",
                                contentDetails = new { relatedPlaylists = new { uploads = "UU-up" } },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;

                case "/playlistItems":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[] { new { contentDetails = new { videoId = "vid-mgmt-1" } } },
                    })).ConfigureAwait(false);
                    return;

                case "/videos":
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "vid-mgmt-1",
                                snippet = new { title = "Dev Log", channelId = "UC-chan", liveBroadcastContent = "none" },
                                contentDetails = new { duration = "PT10M0S" },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;

                default:
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
            }
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);
            YouTubeChatPlatform chatPlatform = new(sessionProvider, new YouTubeLiveChatEventNormalizer());
            await using (chatPlatform.ConfigureAwait(true))
            {
                YouTubeBroadcastResolver resolver = new(sessionProvider, quotaService, chatPlatform, timeProvider: timeProvider);
                await using (resolver.ConfigureAwait(true))
                {
                    YouTubeChapterTracker chapterTracker = new(kvStore, sessionProvider, timeProvider: timeProvider);

                    ServiceCollection services = new();
                    _ = services.AddHybridCache();
                    _ = services.AddSingleton<IYouTubeWorkspaceSessionProvider>(sessionProvider);
                    ServiceProvider sp = services.BuildServiceProvider();
                    await using (sp.ConfigureAwait(true))
                    {
                        HybridCache hybridCache = sp.GetRequiredService<HybridCache>();
                        YouTubeLatestVideosService latestVideos = new(sessionProvider, kvStore, hybridCache, quotaService, timeProvider: timeProvider);
                        YouTubeLiveManagementService mgmt = new(
                            resolver,
                            quotaService,
                            chapterTracker,
                            latestVideos,
                            sp.GetRequiredService<IServiceScopeFactory>());

                        YouTubeLiveWorkspaceSummary disconnected = await mgmt.GetSummaryAsync(missingWorkspace, ct);
                        _ = disconnected.IsConnected.Should().BeFalse();
                        _ = disconnected.LatestVideos.Should().BeEmpty();

                        _ = await mgmt.AddChapterMarkerAsync(workspaceId, "Chapter One", ct);
                        await mgmt.SetAutoAppendChaptersAsync(workspaceId, true, ct);
                        YouTubeLiveWorkspaceSummary summary = await mgmt.RefreshBroadcastAsync(workspaceId, ct);

                        _ = summary.IsConnected.Should().BeTrue();
                        _ = summary.AutoAppendChaptersOnStreamEnd.Should().BeTrue();
                        _ = summary.Chapters.Should().ContainSingle(static c => c.Label == "Chapter One");
                        _ = summary.LatestVideos.Should().ContainSingle(static v => v.Id == "vid-mgmt-1");

                        await mgmt.ClearChaptersAsync(workspaceId, ct);
                        YouTubeLiveWorkspaceSummary cleared = await mgmt.GetSummaryAsync(workspaceId, ct);
                        _ = cleared.Chapters.Should().BeEmpty();
                    }
                }
            }
        }
    }

    #endregion RemainingActionsAndPredicates

    #region Private Helpers

    private static StubPlatformSessionCredentialProvider CreateCredentialProvider(Guid workspaceId, FakeTimeProvider timeProvider)
    {
        StubPlatformSessionCredentialProvider provider = new();
        provider.CredentialsByWorkspace[workspaceId] = new PlatformWorkspaceSessionCredentials(
            BroadcasterId: "UC-chan",
            BroadcasterLogin: "@streamer",
            ExtraSettings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ScopeWorkspaceId: workspaceId,
            ResolvedRole: TokenRole.Broadcaster,
            Payload: new PlatformTokenPayload(
                AccessToken: "yt-access-1",
                RefreshToken: "yt-refresh-1",
                ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(1),
                Scopes: ["https://www.googleapis.com/auth/youtube", "https://www.googleapis.com/auth/youtube.force-ssl"],
                TokenType: "Bearer",
                ClientId: "yt-client-1"),
            ClientId: "yt-client-1",
            ClientSecret: "yt-secret-1");
        return provider;
    }

    #endregion Private Helpers
}
