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

using StreamActions.Common;
using StreamActions.Common.Extensions;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.Videos;

/// <summary>
/// Represents a YouTube video resource and provides <c>videos.list</c> and <c>videos.update</c> operations.
/// </summary>
public sealed record Video
{
    #region Private Constants

    /// <summary>
    /// Maximum number of video IDs accepted by YouTube in a single <c>videos.list</c> request.
    /// </summary>
    private const int _maxIdsPerRequest = 50;

    #endregion Private Constants

    #region Public Properties

    /// <summary>
    /// Structured Google API error details when a direct single-resource request fails.
    /// </summary>
    [JsonPropertyName("api_error")]
    public YouTubeApiError? ApiError { get; init; }

    /// <summary>
    /// Technical content metadata for the video, including its ISO 8601 duration.
    /// </summary>
    [JsonPropertyName("contentDetails")]
    public VideoContentDetails? ContentDetails { get; init; }

    /// <summary>
    /// The ETag of this video resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The HTTP status code returned for a direct single-resource operation such as <see cref="UpdateAsync"/>.
    /// </summary>
    [JsonIgnore]
    public HttpStatusCode HttpStatus { get; internal set; }

    /// <summary>
    /// The unique YouTube video ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Indicates whether <see cref="HttpStatus"/> represents a <c>2xx</c> success status code.
    /// </summary>
    [JsonIgnore]
    public bool IsSuccessStatusCode => (int)this.HttpStatus is >= 200 and <= 299;

    /// <summary>
    /// Error message returned when a direct single-resource request fails.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#video</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Live broadcast timing and active chat details, present only for live or archived streams.
    /// </summary>
    [JsonPropertyName("liveStreamingDetails")]
    public VideoLiveStreamingDetails? LiveStreamingDetails { get; init; }

    /// <summary>
    /// Basic descriptive metadata for the video.
    /// </summary>
    [JsonPropertyName("snippet")]
    public VideoSnippet? Snippet { get; init; }

    /// <summary>
    /// View, like, and comment counts for the video.
    /// </summary>
    [JsonPropertyName("statistics")]
    public VideoStatistics? Statistics { get; init; }

    /// <summary>
    /// Upload, privacy, and licensing status information for the video.
    /// </summary>
    [JsonPropertyName("status")]
    public VideoStatus? VideoStatus { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves one or more YouTube videos via <c>videos.list</c>, automatically batching video IDs in chunks of up to 50.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="ids">Optional YouTube video IDs to retrieve (automatically batched in chunks of up to 50).</param>
    /// <param name="chart">Optional chart filter (for example, <c>mostPopular</c>).</param>
    /// <param name="myRating">Optional rating filter (<c>like</c> or <c>dislike</c>; requires OAuth user token).</param>
    /// <param name="part">Comma-separated resource parts to request. Defaults to <c>snippet,contentDetails,liveStreamingDetails,statistics,status</c>.</param>
    /// <param name="maxResults">Optional maximum results per page (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="Video"/> items.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or none of <paramref name="ids"/>, <paramref name="chart"/>, or <paramref name="myRating"/> are specified.</exception>
    /// <exception cref="ArgumentOutOfRangeException">More than one mutually exclusive filter parameter is provided, or <paramref name="maxResults"/> is outside 1..50.</exception>
    /// <exception cref="InvalidOperationException">Required authentication credentials are missing from <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit per HTTP request (<see cref="YouTubeQuotaCosts.VideosList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved video resources.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>Invalid filter or part parameter.</description>
    /// </item>
    /// <item>
    /// <term>401 Unauthorized</term>
    /// <description>The OAuth token or API key is missing or invalid.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<Video>?> GetAsync(
        YouTubeSession session,
        IEnumerable<string>? ids = null,
        string? chart = null,
        string? myRating = null,
        string? part = "snippet,contentDetails,liveStreamingDetails,statistics,status",
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        IReadOnlyList<string> idList = ids is not null
            ? [.. ids.Where(static id => !string.IsNullOrWhiteSpace(id))]
            : [];

        int filterCount = (idList.Count > 0 ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(chart) ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(myRating) ? 1 : 0);

        if (filterCount == 0)
        {
            throw new ArgumentNullException(
                nameof(ids) + "," + nameof(chart) + "," + nameof(myRating),
                "Exactly one of ids, chart, or myRating must be specified.");
        }

        if (filterCount > 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ids) + "," + nameof(chart) + "," + nameof(myRating),
                filterCount,
                "Only one of ids, chart, or myRating may be specified in a single call.");
        }

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        bool requiresUserToken = !string.IsNullOrWhiteSpace(myRating);
        if (requiresUserToken)
        {
            session.RequireUserToken(YouTubeScope.YouTubeReadonly, YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);
        }
        else
        {
            session.RequireApiKeyOrUserToken();
        }

        string effectivePart = string.IsNullOrWhiteSpace(part)
            ? "snippet,contentDetails,liveStreamingDetails,statistics,status"
            : part;

        if (idList.Count > _maxIdsPerRequest)
        {
            List<Video> allItems = [];
            YouTubeListResponse<Video>? lastResponse = null;

            for (int offset = 0; offset < idList.Count; offset += _maxIdsPerRequest)
            {
                int count = Math.Min(_maxIdsPerRequest, idList.Count - offset);
                string[] batch = [.. idList.Skip(offset).Take(count)];
                YouTubeListResponse<Video>? batchResponse = await ExecuteSingleListRequestAsync(
                    session,
                    effectivePart,
                    batch,
                    chart: null,
                    myRating: null,
                    maxResults,
                    pageToken: null).ConfigureAwait(false);

                lastResponse = batchResponse;
                if (batchResponse is null || !batchResponse.IsSuccessStatusCode)
                {
                    return batchResponse;
                }

                if (batchResponse.Items is not null)
                {
                    allItems.AddRange(batchResponse.Items);
                }
            }

            return lastResponse is null
                ? null
                : lastResponse with
                {
                    Items = allItems,
                    PageInfo = new YouTubePageInfo
                    {
                        TotalResults = allItems.Count,
                        ResultsPerPage = allItems.Count
                    }
                };
        }

        return await ExecuteSingleListRequestAsync(
            session,
            effectivePart,
            idList,
            chart,
            myRating,
            maxResults,
            pageToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates a YouTube video's metadata via <c>videos.update</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the write operation.</param>
    /// <param name="request">The <see cref="VideoUpdateRequest"/> containing the video ID and updated properties.</param>
    /// <param name="part">Comma-separated parts included in <paramref name="request"/>. Defaults to parts derived from non-null properties.</param>
    /// <returns>The updated <see cref="Video"/> resource, or error details.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="request"/> is <see langword="null"/>, or <see cref="VideoUpdateRequest.Id"/> is missing.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 50 units (<see cref="YouTubeQuotaCosts.VideosUpdate"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully updated the video metadata.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>Missing required snippet fields or invalid video ID.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The authenticated user does not own the video or lacks write scopes.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<Video?> UpdateAsync(
        YouTubeSession session,
        VideoUpdateRequest request,
        string? part = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Id))
        {
            throw new ArgumentNullException(nameof(request), "Video ID is required in VideoUpdateRequest.");
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);

        string resolvedPart = !string.IsNullOrWhiteSpace(part)
            ? part
            : BuildUpdatePartList(request);

        NameValueCollection query = new() { { "part", resolvedPart } };
        Uri requestUri = Util.BuildUri(new("videos", UriKind.Relative), query);

        using JsonContent content = JsonContent.Create(request, options: YouTubeApi.SerializerOptions);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Put,
            requestUri,
            session,
            content,
            quotaOperation: "videos.update",
            quotaCost: YouTubeQuotaCosts.VideosUpdate).ConfigureAwait(false);

        Video? result = await YouTubeApi.ReadSingleResourceAsync<Video>(response, session.CancellationToken).ConfigureAwait(false);
        result?.HttpStatus = response.StatusCode;

        return result;
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Derives the <c>part</c> parameter from the populated sections of <paramref name="request"/>.
    /// </summary>
    /// <param name="request">The update request payload.</param>
    /// <returns>A comma-separated list of parts.</returns>
    private static string BuildUpdatePartList(VideoUpdateRequest request)
    {
        List<string> parts = [];
        if (request.Snippet is not null)
        {
            parts.Add("snippet");
        }

        if (request.Status is not null)
        {
            parts.Add("status");
        }

        return parts.Count > 0 ? string.Join(',', parts) : "snippet,status";
    }

    /// <summary>
    /// Executes a single <c>videos.list</c> HTTP request for up to 50 video IDs or a single filter.
    /// </summary>
    /// <param name="session">The active <see cref="YouTubeSession"/>.</param>
    /// <param name="part">The resource parts parameter.</param>
    /// <param name="idList">Zero to 50 video IDs.</param>
    /// <param name="chart">Optional chart parameter.</param>
    /// <param name="myRating">Optional rating filter.</param>
    /// <param name="maxResults">Optional maximum results per page.</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>The deserialized <see cref="YouTubeListResponse{TItem}"/>.</returns>
    private static async Task<YouTubeListResponse<Video>?> ExecuteSingleListRequestAsync(
        YouTubeSession session,
        string part,
        IReadOnlyList<string> idList,
        string? chart,
        string? myRating,
        int? maxResults,
        string? pageToken)
    {
        NameValueCollection query = new() { { "part", part } };

        if (idList.Count > 0)
        {
            query.Add("id", string.Join(',', idList));
        }

        if (!string.IsNullOrWhiteSpace(chart))
        {
            query.Add("chart", chart);
        }

        if (!string.IsNullOrWhiteSpace(myRating))
        {
            query.Add("myRating", myRating);
        }

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("videos", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "videos.list",
            quotaCost: YouTubeQuotaCosts.VideosList,
            useApiKeyWhenNoToken: string.IsNullOrWhiteSpace(myRating)).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<Video>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Private Methods
}
