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

using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.PlaylistItems;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.Tests.Infrastructure;
using System.Net;

namespace StreamActions.YouTube.Tests.Api;

/// <summary>
/// Kestrel loopback integration tests for <see cref="Channel"/>, <see cref="PlaylistItem"/>, <see cref="Video"/>, and <see cref="YouTubeLatestVideosClient"/>.
/// </summary>
[Collection("YouTubeKestrelCollection")]
public sealed class ChannelsVideosAndLatestTests
{
    #region Private Fields

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly YouTubeKestrelServerFixture _fixture;

    /// <summary>
    /// Sample video tags returned by the mock endpoint.
    /// </summary>
    private static readonly string[] _videoTags = ["gaming", "dotnet"];

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelsVideosAndLatestTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared Kestrel loopback server fixture.</param>
    public ChannelsVideosAndLatestTests(YouTubeKestrelServerFixture fixture)
    {
        this._fixture = fixture;
        this._fixture.Reset();
    }

    #endregion Public Constructors

    #region Channel

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task ChannelGetAsyncWithMoreThan50IdsBatchesInto50IdChunksAndReportsQuota()
    {
        this._fixture.RegisterHandler("GET", "/channels", async context =>
        {
            string[] requestedIds = context.Request.Query["id"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
            object[] items = [.. requestedIds.Select(static id => new
            {
                id,
                snippet = new { title = $"Channel {id}", customUrl = $"@{id}" },
                contentDetails = new { relatedPlaylists = new { uploads = $"UU_{id}" } },
                statistics = new { viewCount = "1000", subscriberCount = "250", hiddenSubscriberCount = false, videoCount = "12" }
            })];

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { kind = "youtube#channelListResponse", items }).ConfigureAwait(false);
        });

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        string[] ids = [.. Enumerable.Range(1, 75).Select(static i => $"UC{i:000}")];
        YouTubeListResponse<Channel>? response = await Channel.GetAsync(session, ids: ids);

        _ = response.Should().NotBeNull();
        _ = response!.Items.Should().HaveCount(75);
        _ = response.Items![0].ContentDetails!.RelatedPlaylists!.Uploads.Should().Be("UU_UC001");
        _ = response.Items[0].Statistics!.SubscriberCount.Should().Be(250UL);
        _ = this._fixture.RecordedRequests.Should().HaveCount(2);
        _ = this._fixture.RecordedRequests[0].Query["id"].ToString().Split(',').Should().HaveCount(50);
        _ = this._fixture.RecordedRequests[1].Query["id"].ToString().Split(',').Should().HaveCount(25);
        _ = quotaLog.Should().HaveCount(2);
        _ = quotaLog.Should().OnlyContain(static q => q.Op == "channels.list" && q.Cost == 1);
    }

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task ChannelGetAsyncWithForHandleAndMineSendsExpectedQueryParameters()
    {
        this._fixture.RegisterRawResponse("GET", "/channels", """{"items":[{"id":"UC_HANDLE","snippet":{"customUrl":"@streamactions"}}]}""");
        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeReadonly]);

        YouTubeListResponse<Channel>? byHandle = await Channel.GetAsync(session, forHandle: "@streamactions");
        _ = byHandle!.Items.Should().ContainSingle().Which.Id.Should().Be("UC_HANDLE");
        _ = this._fixture.LastRequest!.Query["forHandle"].ToString().Should().Be("@streamactions");

        YouTubeListResponse<Channel>? byMine = await Channel.GetAsync(session, mine: true);
        _ = byMine!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest.Query["mine"].ToString().Should().Be("true");
    }

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task ChannelGetAsyncInvalidFilterCombinationsThrowsExpectedExceptions()
    {
        using YouTubeSession session = this._fixture.CreateSession();

        Func<Task> noFilter = async () => _ = await Channel.GetAsync(session).ConfigureAwait(true);
        _ = await noFilter.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> multipleFilters = async () => _ = await Channel.GetAsync(session, ids: ["UC1"], forHandle: "@h").ConfigureAwait(true);
        _ = await multipleFilters.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> badMaxResults = async () => _ = await Channel.GetAsync(session, forHandle: "@h", maxResults: 51).ConfigureAwait(true);
        _ = await badMaxResults.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion Channel

    #region PlaylistItem

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task PlaylistItemGetAsyncValidPlaylistIdParsesContentDetailsAndPagination()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/playlistItems",
            """
            {
              "kind": "youtube#playlistItemListResponse",
              "nextPageToken": "PAGE_2",
              "pageInfo": { "totalResults": 2, "resultsPerPage": 1 },
              "items": [
                {
                  "id": "PLI_1",
                  "snippet": {
                    "playlistId": "UU_123",
                    "position": 0,
                    "title": "Latest Upload",
                    "resourceId": { "kind": "youtube#video", "videoId": "vid1" }
                  },
                  "contentDetails": {
                    "videoId": "vid1",
                    "videoPublishedAt": "2026-05-01T15:00:00Z"
                  },
                  "status": { "privacyStatus": "public" }
                }
              ]
            }
            """);

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        YouTubeListResponse<PlaylistItem>? result = await PlaylistItem.GetAsync(session, playlistId: "UU_123", maxResults: 10);

        _ = result.Should().NotBeNull();
        _ = result!.NextPageToken.Should().Be("PAGE_2");
        _ = result.Items.Should().ContainSingle().Which.ContentDetails!.VideoId.Should().Be("vid1");
        _ = result.Items![0].Status!.PrivacyStatus.Should().Be("public");
        _ = quotaLog.Should().ContainSingle().Which.Should().Be(("playlistItems.list", 1));
    }

    #endregion PlaylistItem

    #region Video

    [Fact]
    [Trait("Member", "GetAsync")]
    public async Task VideoGetAsyncWithMoreThan50IdsBatchesRequestsAndParsesDurationsAndStats()
    {
        this._fixture.RegisterHandler("GET", "/videos", async context =>
        {
            string[] requestedIds = context.Request.Query["id"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
            object[] items = [.. requestedIds.Select(static id => new
            {
                id,
                snippet = new
                {
                    title = $"Video {id}",
                    liveBroadcastContent = id == "vid001" ? "live" : "none",
                    tags = _videoTags },
                contentDetails = new
                {
                    duration = id == "vid001" ? "P0D" : "PT4M20S",
                    definition = "hd"
                },
                liveStreamingDetails = id == "vid001"
                    ? new { activeLiveChatId = "chat-1", concurrentViewers = "432" }
                    : null,
                statistics = new { viewCount = "12345", likeCount = "99", commentCount = "15" },
                status = new { privacyStatus = "public", uploadStatus = "processed" }
            })];

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { items }).ConfigureAwait(false);
        });

        using YouTubeSession session = this._fixture.CreateSession();
        string[] ids = [.. Enumerable.Range(1, 60).Select(static i => $"vid{i:000}")];

        YouTubeListResponse<Video>? response = await Video.GetAsync(session, ids: ids);

        _ = response.Should().NotBeNull();
        _ = response!.Items.Should().HaveCount(60);
        _ = this._fixture.RecordedRequests.Should().HaveCount(2);
        _ = response.Items![0].Snippet!.LiveBroadcastContent.Should().Be(LiveBroadcastContentTypes.Live);
        _ = response.Items[0].LiveStreamingDetails!.ConcurrentViewers.Should().Be(432UL);
        _ = response.Items[0].ContentDetails!.Duration.Should().Be(TimeSpan.Zero);
        _ = response.Items[1].ContentDetails!.Duration.Should().Be(new TimeSpan(0, 4, 20));
        _ = response.Items[1].Statistics!.ViewCount.Should().Be(12345UL);
    }

    [Fact]
    [Trait("Member", "UpdateAsync")]
    public async Task VideoUpdateAsyncValidRequestPutsPayloadAndCharges50QuotaUnits()
    {
        this._fixture.RegisterRawResponse(
            "PUT",
            "/videos",
            """{"id":"vid123","snippet":{"title":"Updated Title","categoryId":"20"},"status":{"privacyStatus":"unlisted"}}""");

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(
            scopes: [YouTubeScope.YouTubeForceSsl],
            onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        Video? updated = await Video.UpdateAsync(
            session,
            new VideoUpdateRequest
            {
                Id = "vid123",
                Snippet = new VideoUpdateSnippet { Title = "Updated Title", CategoryId = "20" },
                Status = new VideoUpdateStatus { PrivacyStatus = "unlisted" }
            });

        _ = updated.Should().NotBeNull();
        _ = updated!.IsSuccessStatusCode.Should().BeTrue();
        _ = updated.Id.Should().Be("vid123");
        _ = updated.Snippet!.Title.Should().Be("Updated Title");
        _ = updated.VideoStatus!.PrivacyStatus.Should().Be("unlisted");
        _ = this._fixture.LastRequest!.Query["part"].ToString().Should().Be("snippet,status");
        _ = this._fixture.LastRequest.Body.Should().Contain("\"privacyStatus\":\"unlisted\"");
        _ = quotaLog.Should().ContainSingle().Which.Should().Be(("videos.update", 50));
    }

    [Theory]
    [Trait("Member", "UpdateAsync")]
    [InlineData(StatusCodes.Status400BadRequest, HttpStatusCode.BadRequest, "invalidVideoMetadata", "Invalid video metadata")]
    [InlineData(StatusCodes.Status403Forbidden, HttpStatusCode.Forbidden, "forbidden", "The authenticated user cannot modify this video")]
    [InlineData(StatusCodes.Status404NotFound, HttpStatusCode.NotFound, "videoNotFound", "Video not found")]
    public async Task VideoUpdateAsyncWithGoogleErrorResponseReturnsCleanErrorWithoutJsonException(
        int statusCode,
        HttpStatusCode expectedHttpStatus,
        string reason,
        string errorMessage)
    {
        this._fixture.RegisterRawResponse(
            "PUT",
            "/videos",
            $$$"""{"error":{"code":{{{statusCode}}},"message":"{{{errorMessage}}}","errors":[{"domain":"youtube.video","reason":"{{{reason}}}","message":"{{{errorMessage}}}"}]}}""",
            statusCode: statusCode);

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeForceSsl]);

        Video? result = await Video.UpdateAsync(
            session,
            new VideoUpdateRequest
            {
                Id = "vid-err",
                Snippet = new VideoUpdateSnippet { Title = "Updated", CategoryId = "20" }
            });

        _ = result.Should().NotBeNull();
        _ = result!.IsSuccessStatusCode.Should().BeFalse();
        _ = result.HttpStatus.Should().Be(expectedHttpStatus);
        _ = result.Message.Should().Be(errorMessage);
        _ = result.VideoStatus.Should().BeNull();
        _ = result.ApiError.Should().NotBeNull();
        _ = result.ApiError!.Code.Should().Be(statusCode);
        _ = result.ApiError.Errors.Should().ContainSingle().Which.Reason.Should().Be(reason);
    }

    #endregion Video

    #region YouTubeLatestVideosClient

    [Fact]
    [Trait("Member", "GetLatestAsync")]
    public async Task YouTubeLatestVideosClientGetLatestAsyncUncachedChannelNeverCallsSearchListAndFiltersShortsVsVideos()
    {
        this._fixture.RegisterRawResponse(
            "GET",
            "/channels",
            """{"items":[{"id":"UC_CREATOR","contentDetails":{"relatedPlaylists":{"uploads":"UU_CREATOR"}}}]}""");

        this._fixture.RegisterRawResponse(
            "GET",
            "/playlistItems",
            """
            {
              "items": [
                { "contentDetails": { "videoId": "v_short" } },
                { "contentDetails": { "videoId": "v_long" } },
                { "contentDetails": { "videoId": "v_live" } }
              ]
            }
            """);

        this._fixture.RegisterRawResponse(
            "GET",
            "/videos",
            """
            {
              "items": [
                {
                  "id": "v_short",
                  "snippet": { "title": "Quick Tip #Shorts", "tags": ["tips", "shorts"], "liveBroadcastContent": "none" },
                  "contentDetails": { "duration": "PT42S" }
                },
                {
                  "id": "v_long",
                  "snippet": { "title": "Deep Dive Tutorial", "tags": ["csharp", "tips"], "liveBroadcastContent": "none" },
                  "contentDetails": { "duration": "PT14M30S" }
                },
                {
                  "id": "v_live",
                  "snippet": { "title": "Live Stream Now", "tags": ["live"], "liveBroadcastContent": "live" },
                  "contentDetails": { "duration": "P0D" },
                  "liveStreamingDetails": { "activeLiveChatId": "chat-live" }
                }
              ]
            }
            """);

        List<(string Op, int Cost)> quotaLog = [];
        using YouTubeSession session = this._fixture.CreateSession(onQuotaConsumed: (op, cost) => quotaLog.Add((op, cost)));

        YouTubeLatestVideosResult shortsResult = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_CREATOR",
            new YouTubeLatestVideosOptions
            {
                FilterType = YouTubeVideoFilterType.Short,
                ExcludeLive = true,
                Tag = "TIPS"
            });

        _ = shortsResult.UploadsPlaylistId.Should().Be("UU_CREATOR");
        _ = shortsResult.Videos.Should().ContainSingle().Which.Id.Should().Be("v_short");
        _ = quotaLog.Sum(static q => q.Cost).Should().Be(3);
        _ = this._fixture.RecordedRequests.Should().NotContain(static r => r.Path.Contains("search", StringComparison.OrdinalIgnoreCase));

        quotaLog.Clear();
        this._fixture.ClearRequests();

        YouTubeLatestVideosResult cachedLongResult = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_CREATOR",
            new YouTubeLatestVideosOptions
            {
                UploadsPlaylistId = shortsResult.UploadsPlaylistId,
                FilterType = YouTubeVideoFilterType.Video,
                ExcludeLive = true,
                TitleQuery = "tutorial"
            });

        _ = cachedLongResult.Videos.Should().ContainSingle().Which.Id.Should().Be("v_long");
        _ = quotaLog.Sum(static q => q.Cost).Should().Be(2);
        _ = this._fixture.RecordedRequests.Should().NotContain(static r => r.Path.Contains("channels", StringComparison.OrdinalIgnoreCase));
        _ = this._fixture.RecordedRequests.Should().NotContain(static r => r.Path.Contains("search", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Member", "GetLatestAsync")]
    public async Task ChannelPlaylistAndVideoOptionalParametersAndValidationsWorkAsExpected()
    {
        this._fixture.RegisterRawResponse("GET", "/channels", """{"items":[{"id":"UC_USER"}]}""");
        this._fixture.RegisterRawResponse("GET", "/playlistItems", """{"items":[{"id":"PI_1"}]}""");
        this._fixture.RegisterRawResponse("GET", "/videos", """{"items":[{"id":"V_1","contentDetails":{"duration":"invalid-iso"}}]}""");

        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeReadonly]);

        YouTubeListResponse<Channel>? byUsername = await Channel.GetAsync(session, forUsername: "legacyuser", maxResults: 5, pageToken: "p1");
        _ = byUsername!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest!.Query["forUsername"].ToString().Should().Be("legacyuser");
        _ = this._fixture.LastRequest.Query["pageToken"].ToString().Should().Be("p1");

        YouTubeListResponse<PlaylistItem>? byIds = await PlaylistItem.GetAsync(session, ids: ["PI_1"], videoId: "V_1", pageToken: "p2");
        _ = byIds!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest.Query["id"].ToString().Should().Be("PI_1");
        _ = this._fixture.LastRequest.Query["videoId"].ToString().Should().Be("V_1");

        YouTubeListResponse<Video>? byChart = await Video.GetAsync(session, chart: "mostPopular", maxResults: 5, pageToken: "p3");
        _ = byChart!.Items.Should().ContainSingle();
        _ = byChart.Items![0].ContentDetails!.Duration.Should().BeNull();
        _ = this._fixture.LastRequest.Query["chart"].ToString().Should().Be("mostPopular");

        YouTubeListResponse<Video>? byRating = await Video.GetAsync(session, myRating: "like");
        _ = byRating!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest.Query["myRating"].ToString().Should().Be("like");

        Func<Task> badPlaylist = async () => _ = await PlaylistItem.GetAsync(session).ConfigureAwait(true);
        _ = await badPlaylist.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> bothPlaylist = async () => _ = await PlaylistItem.GetAsync(session, playlistId: "PL1", ids: ["PI1"]).ConfigureAwait(true);
        _ = await bothPlaylist.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> badVideo = async () => _ = await Video.GetAsync(session).ConfigureAwait(true);
        _ = await badVideo.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> bothVideo = async () => _ = await Video.GetAsync(session, ids: ["V1"], chart: "mostPopular").ConfigureAwait(true);
        _ = await bothVideo.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> badLatest = async () => _ = await YouTubeLatestVideosClient.GetLatestAsync(session, "  ").ConfigureAwait(true);
        _ = await badLatest.Should().ThrowAsync<ArgumentNullException>();

        Func<Task> badLatestMax = async () => _ = await YouTubeLatestVideosClient.GetLatestAsync(session, "UC1", new YouTubeLatestVideosOptions { MaxResults = 0 }).ConfigureAwait(true);
        _ = await badLatestMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> badLatestPages = async () => _ = await YouTubeLatestVideosClient.GetLatestAsync(session, "UC1", new YouTubeLatestVideosOptions { MaxPages = 0 }).ConfigureAwait(true);
        _ = await badLatestPages.Should().ThrowAsync<ArgumentOutOfRangeException>();

        this._fixture.RegisterRawResponse("GET", "/channels", """{"items":[]}""");
        YouTubeLatestVideosResult emptyChannel = await YouTubeLatestVideosClient.GetLatestAsync(session, "UC_NONE");
        _ = emptyChannel.UploadsPlaylistId.Should().BeNull();
        _ = emptyChannel.Videos.Should().BeEmpty();

        this._fixture.RegisterRawResponse("GET", "/playlistItems", """{"nextPageToken":"P2","items":[{"contentDetails":{"videoId":"V_1"}}]}""");
        this._fixture.RegisterRawResponse("GET", "/videos", """{"items":[{"id":"V_1","snippet":{},"contentDetails":{}}]}""");
        YouTubeLatestVideosResult pagedResult = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_1",
            new YouTubeLatestVideosOptions { UploadsPlaylistId = "UU_1", MaxPages = 1, MaxResults = 1, TitleQuery = "missing" });
        _ = pagedResult.Videos.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "GetLatestAsync")]
    public async Task ChannelPlaylistVideoAndLatestEdgeCasesCoverPaginationFilteringAndErrorBatches()
    {
        using YouTubeSession session = this._fixture.CreateSession(scopes: [YouTubeScope.YouTubeForceSsl]);

        // Channel: blank part fallback & >50 IDs batch error short-circuit
        int channelBatch = 0;
        this._fixture.RegisterHandler("GET", "/channels", async context =>
        {
            int call = Interlocked.Increment(ref channelBatch);
            if (call == 2)
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""{"error":{"code":500,"message":"Batch fail"}}""").ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"items":[{"id":"UC_1"}]}""").ConfigureAwait(false);
        });

        YouTubeListResponse<Channel>? blankPartChannel = await Channel.GetAsync(session, ids: ["UC_1"], part: " ");
        _ = blankPartChannel!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest!.Query["part"].ToString().Should().Be("snippet,contentDetails,statistics");

        channelBatch = 0;
        string[] manyChannels = [.. Enumerable.Range(1, 55).Select(static i => $"UC{i:000}")];
        YouTubeListResponse<Channel>? failedChannelBatch = await Channel.GetAsync(session, ids: manyChannels);
        _ = failedChannelBatch!.Status.Should().Be(HttpStatusCode.InternalServerError);

        // PlaylistItem: blank part fallback & invalid maxResults
        this._fixture.RegisterRawResponse("GET", "/playlistItems", """{"items":[{"id":"PI_1"}]}""");
        YouTubeListResponse<PlaylistItem>? blankPartPlaylist = await PlaylistItem.GetAsync(session, playlistId: "PL_1", part: " ");
        _ = blankPartPlaylist!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet,contentDetails,status");

        Func<Task> badPlaylistMax = async () => _ = await PlaylistItem.GetAsync(session, playlistId: "PL_1", maxResults: 51).ConfigureAwait(true);
        _ = await badPlaylistMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        // Video: blank part fallback, invalid maxResults, >50 IDs batch error short-circuit
        int videoBatch = 0;
        this._fixture.RegisterHandler("GET", "/videos", async context =>
        {
            int call = Interlocked.Increment(ref videoBatch);
            if (call == 2)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""{"error":{"code":502,"message":"Bad Gateway"}}""").ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"items":[{"id":"V_1"}]}""").ConfigureAwait(false);
        });

        YouTubeListResponse<Video>? blankPartVideo = await Video.GetAsync(session, ids: ["V_1"], part: " ");
        _ = blankPartVideo!.Items.Should().ContainSingle();
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet,contentDetails,liveStreamingDetails,statistics,status");

        videoBatch = 0;
        string[] manyVideos = [.. Enumerable.Range(1, 55).Select(static i => $"V{i:000}")];
        YouTubeListResponse<Video>? failedVideoBatch = await Video.GetAsync(session, ids: manyVideos);
        _ = failedVideoBatch!.Status.Should().Be(HttpStatusCode.BadGateway);

        Func<Task> badVideoMax = async () => _ = await Video.GetAsync(session, ids: ["V_1"], maxResults: 0).ConfigureAwait(true);
        _ = await badVideoMax.Should().ThrowAsync<ArgumentOutOfRangeException>();

        // Video.UpdateAsync: blank Id, explicit part, Snippet-only, Status-only, neither, and non-2xx IsSuccessStatusCode == false
        Func<Task> blankVideoUpdateId = async () => _ = await Video.UpdateAsync(session, new VideoUpdateRequest { Id = " " }).ConfigureAwait(true);
        _ = await blankVideoUpdateId.Should().ThrowAsync<ArgumentNullException>();

        this._fixture.RegisterRawResponse("PUT", "/videos", """{"id":"V_1"}""");
        _ = await Video.UpdateAsync(session, new VideoUpdateRequest { Id = "V_1" }, part: "snippet");
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet");

        _ = await Video.UpdateAsync(session, new VideoUpdateRequest { Id = "V_1", Snippet = new VideoUpdateSnippet { Title = "T", CategoryId = "20" } });
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet");

        _ = await Video.UpdateAsync(session, new VideoUpdateRequest { Id = "V_1", Status = new VideoUpdateStatus { PrivacyStatus = "public" } });
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("status");

        _ = await Video.UpdateAsync(session, new VideoUpdateRequest { Id = "V_1" });
        _ = this._fixture.LastRequest.Query["part"].ToString().Should().Be("snippet,status");

        this._fixture.RegisterRawResponse("PUT", "/videos", """{"message":"Forbidden"}""", statusCode: StatusCodes.Status403Forbidden);
        Video? forbiddenVideo = await Video.UpdateAsync(session, new VideoUpdateRequest { Id = "V_1" });
        _ = forbiddenVideo!.IsSuccessStatusCode.Should().BeFalse();
        _ = forbiddenVideo.Message.Should().Be("Forbidden");

        // VideoContentDetails ISO-8601 duration overflow
        VideoContentDetails overflowDuration = new() { DurationString = "P99999999999999D" };
        _ = overflowDuration.Duration.Should().BeNull();

        // YouTubeLatestVideosClient: channel missing uploads playlist, empty playlistItems, multi-page + ResourceId fallback + maxResults cap + filter edge cases
        this._fixture.RegisterRawResponse("GET", "/channels", """{"items":[{"id":"UC_NO_PLAYLIST"}]}""");
        YouTubeLatestVideosResult noUploadsResult = await YouTubeLatestVideosClient.GetLatestAsync(session, "UC_NO_PLAYLIST");
        _ = noUploadsResult.UploadsPlaylistId.Should().BeNull();
        _ = noUploadsResult.Videos.Should().BeEmpty();

        this._fixture.RegisterRawResponse("GET", "/playlistItems", """{"items":[]}""");
        YouTubeLatestVideosResult emptyPlaylistResult = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_1",
            new YouTubeLatestVideosOptions { UploadsPlaylistId = "UU_EMPTY" });
        _ = emptyPlaylistResult.Videos.Should().BeEmpty();

        int plCall = 0;
        this._fixture.RegisterHandler("GET", "/playlistItems", async context =>
        {
            int page = Interlocked.Increment(ref plCall);
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";

            string json = page == 1
                ? """
                  {
                    "nextPageToken": "PAGE_2",
                    "items": [
                      { "snippet": { "resourceId": { "videoId": "v_archived_live" } } },
                      { "snippet": { "resourceId": {} } }
                    ]
                  }
                  """
                : """
                  {
                    "items": [
                      { "contentDetails": { "videoId": "v_short_over" } },
                      { "contentDetails": { "videoId": "v_null_dur" } },
                      { "contentDetails": { "videoId": "v_match_1" } },
                      { "contentDetails": { "videoId": "v_match_2" } }
                    ]
                  }
                  """;

            await context.Response.WriteAsync(json).ConfigureAwait(false);
        });

        this._fixture.RegisterHandler("GET", "/videos", async context =>
        {
            string ids = context.Request.Query["id"].ToString();
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";

            string json = ids.Contains("v_archived_live", StringComparison.Ordinal)
                ? """
                  {
                    "items": [
                      {
                        "id": "v_archived_live",
                        "snippet": { "title": "Past Stream", "liveBroadcastContent": "none", "tags": ["other"] },
                        "contentDetails": { "duration": "PT30M" },
                        "liveStreamingDetails": { "actualEndTime": "2026-05-01T14:00:00Z" }
                      }
                    ]
                  }
                  """
                : """
                  {
                    "items": [
                      {
                        "id": "v_short_over",
                        "snippet": { "title": "Longer Video", "liveBroadcastContent": "none" },
                        "contentDetails": { "duration": "PT10M" }
                      },
                      {
                        "id": "v_null_dur",
                        "snippet": { "title": "No Duration", "liveBroadcastContent": "none" },
                        "contentDetails": {}
                      },
                      {
                        "id": "v_match_1",
                        "snippet": { "title": "Short 1", "liveBroadcastContent": "none", "tags": ["highlight"] },
                        "contentDetails": { "duration": "PT45S" }
                      },
                      {
                        "id": "v_match_2",
                        "snippet": { "title": "Short 2", "liveBroadcastContent": "none", "tags": ["highlight"] },
                        "contentDetails": { "duration": "PT30S" }
                      }
                    ]
                  }
                  """;

            await context.Response.WriteAsync(json).ConfigureAwait(false);
        });

        // Multi-page Short filter with tag + maxResults = 1 (stops mid-page on page 2)
        YouTubeLatestVideosResult multiPageShorts = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_1",
            new YouTubeLatestVideosOptions
            {
                UploadsPlaylistId = "UU_MULTI",
                FilterType = YouTubeVideoFilterType.Short,
                Tag = "highlight",
                MaxResults = 1,
                MaxPages = 3
            });
        _ = multiPageShorts.Videos.Should().ContainSingle().Which.Id.Should().Be("v_match_1");

        // All filter (no filter branches) + multi-page stop on empty NextPageToken
        plCall = 0;
        YouTubeLatestVideosResult allVideos = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_1",
            new YouTubeLatestVideosOptions { UploadsPlaylistId = "UU_ALL", MaxResults = 10, MaxPages = 5 });
        _ = allVideos.Videos.Should().HaveCount(5);

        // ExcludeLive with active liveStreamingDetails (no actualEndTime) & Video filter excluding short, keeping null duration
        plCall = 0;
        YouTubeLatestVideosResult videoFiltered = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_1",
            new YouTubeLatestVideosOptions
            {
                UploadsPlaylistId = "UU_VID",
                FilterType = YouTubeVideoFilterType.Video,
                ExcludeLive = true,
                TitleQuery = "Duration"
            });
        _ = videoFiltered.Videos.Should().ContainSingle().Which.Id.Should().Be("v_null_dur");

        // ExcludeLive when LiveBroadcastContent == None but LiveStreamingDetails has no ActualEndTime
        this._fixture.RegisterRawResponse("GET", "/playlistItems", """{"items":[{"contentDetails":{"videoId":"v_active_stream"}}]}""");
        this._fixture.RegisterRawResponse("GET", "/videos", """{"items":[{"id":"v_active_stream","snippet":{"title":"Active"},"liveStreamingDetails":{"actualStartTime":"2026-05-01T12:00:00Z"}}]}""");
        YouTubeLatestVideosResult excludedLiveDetails = await YouTubeLatestVideosClient.GetLatestAsync(
            session,
            "UC_1",
            new YouTubeLatestVideosOptions { UploadsPlaylistId = "UU_LIVE", ExcludeLive = true });
        _ = excludedLiveDetails.Videos.Should().BeEmpty();
    }

    #endregion YouTubeLatestVideosClient
}
