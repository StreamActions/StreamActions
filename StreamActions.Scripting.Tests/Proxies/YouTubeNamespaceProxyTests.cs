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
using Microsoft.Extensions.Options;
using StreamActions.Core.Scripting;
using StreamActions.Scripting.Runtime;
using System.Text.Json;
using Xunit;

namespace StreamActions.Scripting.Tests.Proxies;

public sealed class YouTubeNamespaceProxyTests
{
    #region getLatestVideos

    [Fact]
    [Trait("Member", "getLatestVideos")]
    public async Task GetLatestVideos_WithDefaultOptions_ReturnsCamelCaseItemsInV8()
    {
        DateTimeOffset publishedAt = new(2026, 5, 10, 18, 30, 0, TimeSpan.Zero);
        StubYouTubeScriptVideoProvider provider = new(
        [
            new YouTubeScriptVideoItem(
                VideoId: "vid123",
                Title: "Stream Highlights",
                Description: "Best moments from stream",
                Url: "https://www.youtube.com/watch?v=vid123",
                ChannelId: "UC_MAIN",
                PublishedAtUtc: publishedAt,
                DurationSeconds: 185,
                IsShort: false,
                IsLive: false,
                ViewCount: 4200,
                Tags: ["gaming", "highlights"]),
        ]);

        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        WorkspaceScript script = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/youtube_default.js",
            Code = """
                async function run() {
                    const videos = await youtube.getLatestVideos();
                    return JSON.stringify({
                        isArray: Array.isArray(videos),
                        length: videos.length,
                        first: videos[0],
                        tagsIsArray: Array.isArray(videos[0].tags),
                        firstTag: videos[0].tags[0]
                    });
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = CreateRuntimeService(rig, provider);

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = script.Id,
            EntryFunction = "run",
        }, TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeTrue(result.ErrorMessage);
        _ = result.ReturnValue.Should().NotBeNullOrWhiteSpace();

        _ = provider.ObservedWorkspaceIds.Should().ContainSingle().Which.Should().Be(rig.WorkspaceId);
        _ = provider.ObservedRequests.Should().ContainSingle().Which.Should().BeEquivalentTo(new YouTubeScriptLatestVideosRequest(
            Type: "all",
            MaxResults: 5,
            ExcludeLive: true,
            TitleQuery: null,
            Tag: null,
            ChannelId: null));

        using JsonDocument doc = JsonDocument.Parse(result.ReturnValue!);
        JsonElement root = doc.RootElement;
        _ = root.GetProperty("isArray").GetBoolean().Should().BeTrue();
        _ = root.GetProperty("length").GetInt32().Should().Be(1);
        _ = root.GetProperty("tagsIsArray").GetBoolean().Should().BeTrue();
        _ = root.GetProperty("firstTag").GetString().Should().Be("gaming");

        JsonElement first = root.GetProperty("first");
        _ = first.GetProperty("videoId").GetString().Should().Be("vid123");
        _ = first.GetProperty("title").GetString().Should().Be("Stream Highlights");
        _ = first.GetProperty("description").GetString().Should().Be("Best moments from stream");
        _ = first.GetProperty("url").GetString().Should().Be("https://www.youtube.com/watch?v=vid123");
        _ = first.GetProperty("channelId").GetString().Should().Be("UC_MAIN");
        _ = first.GetProperty("publishedAtUtc").GetString().Should().Be("2026-05-10T18:30:00.0000000+00:00");
        _ = first.GetProperty("durationSeconds").GetInt32().Should().Be(185);
        _ = first.GetProperty("isShort").GetBoolean().Should().BeFalse();
        _ = first.GetProperty("isLive").GetBoolean().Should().BeFalse();
        _ = first.GetProperty("viewCount").GetInt64().Should().Be(4200L);
        _ = first.GetProperty("tags").EnumerateArray().Select(static x => x.GetString()).Should().Equal("gaming", "highlights");
    }

    [Fact]
    [Trait("Member", "getLatestVideos")]
    public async Task GetLatestVideos_WithFilterOptions_ForwardsParsedOptionsToProvider()
    {
        StubYouTubeScriptVideoProvider provider = new(
        [
            new YouTubeScriptVideoItem(
                VideoId: "short99",
                Title: "Clutch Highlight",
                Description: "Short clip",
                Url: "https://www.youtube.com/shorts/short99",
                ChannelId: "UC123",
                PublishedAtUtc: new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero),
                DurationSeconds: 45,
                IsShort: true,
                IsLive: false,
                ViewCount: null,
                Tags: ["clips"]),
        ]);

        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        WorkspaceScript script = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/youtube_filtered.js",
            Code = """
                async function run() {
                    const videos = await youtube.getLatestVideos({
                        type: "short",
                        maxResults: 3,
                        excludeLive: false,
                        titleQuery: "highlight",
                        tag: "clips",
                        channelId: "UC123"
                    });
                    return `${videos[0].videoId}:${videos[0].isShort}:${videos[0].viewCount === null}:${videos[0].url}`;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = CreateRuntimeService(rig, provider);

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = script.Id,
            EntryFunction = "run",
        }, TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeTrue(result.ErrorMessage);
        _ = result.ReturnValue.Should().Be("short99:true:true:https://www.youtube.com/shorts/short99");

        _ = provider.ObservedRequests.Should().ContainSingle().Which.Should().BeEquivalentTo(new YouTubeScriptLatestVideosRequest(
            Type: "short",
            MaxResults: 3,
            ExcludeLive: false,
            TitleQuery: "highlight",
            Tag: "clips",
            ChannelId: "UC123"));
    }

    [Fact]
    [Trait("Member", "getLatestVideos")]
    public async Task GetLatestVideos_WhenProviderIsNull_ExposesUndefinedYouTubeGlobalInV8()
    {
        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        WorkspaceScript script = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "scripts/youtube_missing.js",
            Code = """
                function run() {
                    return typeof youtube;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = CreateRuntimeService(rig, provider: null);

        ScriptExecutionResult result = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = script.Id,
            EntryFunction = "run",
        }, TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeTrue(result.ErrorMessage);
        _ = result.ReturnValue.Should().Be("undefined");
    }

    [Fact]
    [Trait("Member", "getLatestVideos")]
    public async Task GetLatestVideos_WhenReflectionAttempted_BlocksGetTypeWithoutLeakingClrType()
    {
        StubYouTubeScriptVideoProvider provider = new(
        [
            new YouTubeScriptVideoItem(
                VideoId: "vid1",
                Title: "Safe Video",
                Description: "Desc",
                Url: "https://www.youtube.com/watch?v=vid1",
                ChannelId: "UC_SAFE",
                PublishedAtUtc: new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero),
                DurationSeconds: 60,
                IsShort: false,
                IsLive: false,
                ViewCount: 10,
                Tags: []),
        ]);

        using ScriptingTestRig rig = new();
        rig.GrantClearScriptFeature(rig.WorkspaceId);

        WorkspaceScript probeTypeScript = await rig.ScriptStore.UpsertAsync(new WorkspaceScript
        {
            WorkspaceId = rig.WorkspaceId,
            Path = "probes/youtube_typeof.js",
            Code = """
                async function checkSurface() {
                    const videos = await youtube.getLatestVideos();
                    return `${typeof youtube.GetType}:${typeof videos[0].GetType}`;
                }
                function callGetType() {
                    return youtube.GetType().Assembly.FullName;
                }
                """,
        }, TestContext.Current.CancellationToken);

        using ClearScriptRuntimeService runtime = CreateRuntimeService(rig, provider);

        ScriptExecutionResult surfaceResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = probeTypeScript.Id,
            EntryFunction = "checkSurface",
        }, TestContext.Current.CancellationToken);

        _ = surfaceResult.Succeeded.Should().BeTrue(surfaceResult.ErrorMessage);
        _ = surfaceResult.ReturnValue.Should().Be("undefined:undefined");

        ScriptExecutionResult callResult = await runtime.ExecuteScriptAsync(new ScriptExecutionRequest
        {
            WorkspaceId = rig.WorkspaceId,
            ScriptId = probeTypeScript.Id,
            EntryFunction = "callGetType",
        }, TestContext.Current.CancellationToken);

        _ = callResult.Succeeded.Should().BeFalse();
        _ = callResult.ErrorMessage.Should().NotContain("YouTubeNamespaceProxy");
        _ = callResult.ErrorMessage.Should().NotContain("System.Type");
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="ClearScriptRuntimeService"/> wired with the specified <paramref name="provider"/>.
    /// </summary>
    /// <param name="rig">The test harness rig.</param>
    /// <param name="provider">Optional YouTube script video provider.</param>
    /// <returns>A configured <see cref="ClearScriptRuntimeService"/>.</returns>
    private static ClearScriptRuntimeService CreateRuntimeService(
        ScriptingTestRig rig,
        IYouTubeScriptVideoProvider? provider) =>
        new(
            rig.ScriptStore,
            rig.KeyValueStore,
            rig.ExecutionTracker,
            Options.Create(rig.BootstrapOptions),
            rig.PermissionService,
            rig.StreamStatusProvider,
            rig.InstanceSettingsService,
            safeExternalHttpClient: null,
            new ScriptingTestRig.RecordingOutboundDispatcher(rig.SentMessages),
            rig.TwitchSessionProvider,
            scopeFactory: null,
            rig.FakeTime,
            logger: null,
            memorySnapshotProvider: null,
            youTubeScriptVideoProvider: provider);

    /// <summary>
    /// Stub implementation of <see cref="IYouTubeScriptVideoProvider"/> recording workspace IDs and requests.
    /// </summary>
    /// <param name="items">Items returned from <see cref="GetLatestVideosAsync"/>.</param>
    private sealed class StubYouTubeScriptVideoProvider(IReadOnlyList<YouTubeScriptVideoItem> items) : IYouTubeScriptVideoProvider
    {
        /// <summary>
        /// Gets the workspace identifiers observed across calls.
        /// </summary>
        public List<Guid> ObservedWorkspaceIds { get; } = [];

        /// <summary>
        /// Gets the filter requests observed across calls.
        /// </summary>
        public List<YouTubeScriptLatestVideosRequest> ObservedRequests { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<YouTubeScriptVideoItem>> GetLatestVideosAsync(
            Guid workspaceId,
            YouTubeScriptLatestVideosRequest request,
            CancellationToken cancellationToken = default)
        {
            _ = cancellationToken;
            this.ObservedWorkspaceIds.Add(workspaceId);
            this.ObservedRequests.Add(request);
            return ValueTask.FromResult(items);
        }
    }
}
