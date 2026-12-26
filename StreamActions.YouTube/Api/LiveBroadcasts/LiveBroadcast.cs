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
using StreamActions.Common.Json.Serialization;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LiveBroadcasts.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveBroadcasts;

/// <summary>
/// Represents a YouTube live broadcast resource and provides <c>liveBroadcasts.list</c>, <c>update</c>, <c>transition</c>, and <c>cuepoint</c> operations.
/// </summary>
public sealed record LiveBroadcast
{
    #region Public Properties

    /// <summary>
    /// Structured Google API error details when a direct single-resource request fails.
    /// </summary>
    [JsonPropertyName("api_error")]
    public YouTubeApiError? ApiError { get; init; }

    /// <summary>
    /// Technical streaming and bound-stream details for the broadcast.
    /// </summary>
    [JsonPropertyName("contentDetails")]
    public LiveBroadcastContentDetails? ContentDetails { get; init; }

    /// <summary>
    /// The ETag of this live broadcast resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The HTTP status code returned for direct single-resource operations such as <see cref="UpdateAsync"/> and <see cref="TransitionAsync"/>.
    /// </summary>
    [JsonIgnore]
    public HttpStatusCode HttpStatus { get; internal set; }

    /// <summary>
    /// The unique YouTube live broadcast ID.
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
    /// The resource kind identifier (<c>youtube#liveBroadcast</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Descriptive metadata, scheduling timestamps, and <see cref="LiveBroadcastSnippet.LiveChatId"/>.
    /// </summary>
    [JsonPropertyName("snippet")]
    public LiveBroadcastSnippet? Snippet { get; init; }

    /// <summary>
    /// Lifecycle, privacy, and recording status details for the broadcast.
    /// </summary>
    [JsonPropertyName("status")]
    public LiveBroadcastStatus? BroadcastStatus { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves live broadcasts for the authenticated channel or by ID via <c>liveBroadcasts.list</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="ids">Optional broadcast IDs to retrieve.</param>
    /// <param name="broadcastStatus">Optional broadcast status filter (<c>all</c>, <c>active</c>, <c>completed</c>, or <c>upcoming</c>).</param>
    /// <param name="broadcastType">Optional broadcast type filter (<c>all</c>, <c>event</c>, or <c>persistent</c>).</param>
    /// <param name="mine">Optional flag to return only broadcasts owned by the authenticated user.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>snippet,contentDetails,status</c>.</param>
    /// <param name="maxResults">Optional maximum results per page (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="LiveBroadcast"/> entries.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or none of <paramref name="ids"/>, <paramref name="broadcastStatus"/>, or <paramref name="mine"/> are set.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxResults"/> is outside 1..50, or incompatible filters are combined.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit (<see cref="YouTubeQuotaCosts.LiveBroadcastsList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved live broadcasts.</description>
    /// </item>
    /// <item>
    /// <term>401 Unauthorized</term>
    /// <description>The OAuth token is missing or expired.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<LiveBroadcast>?> GetAsync(
        YouTubeSession session,
        IEnumerable<string>? ids = null,
        string? broadcastStatus = null,
        string? broadcastType = null,
        bool? mine = null,
        string? part = "snippet,contentDetails,status",
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.RequireUserToken(YouTubeScope.YouTubeReadonly, YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);

        IReadOnlyList<string> idList = ids is not null
            ? [.. ids.Where(static id => !string.IsNullOrWhiteSpace(id))]
            : [];

        int filterCount = (idList.Count > 0 ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(broadcastStatus) ? 1 : 0)
            + (mine == true ? 1 : 0);

        if (filterCount == 0)
        {
            throw new ArgumentNullException(
                nameof(ids) + "," + nameof(broadcastStatus) + "," + nameof(mine),
                "At least one of ids, broadcastStatus, or mine=true must be specified.");
        }

        if (idList.Count > 0 && (!string.IsNullOrWhiteSpace(broadcastStatus) || mine == true))
        {
            throw new ArgumentOutOfRangeException(nameof(ids), idList.Count, "ids cannot be combined with broadcastStatus or mine.");
        }

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet,contentDetails,status" : part }
        };

        if (idList.Count > 0)
        {
            query.Add("id", string.Join(',', idList));
        }

        if (!string.IsNullOrWhiteSpace(broadcastStatus))
        {
            query.Add("broadcastStatus", broadcastStatus);
        }

        if (!string.IsNullOrWhiteSpace(broadcastType))
        {
            query.Add("broadcastType", broadcastType);
        }

        if (mine.HasValue)
        {
            query.Add("mine", mine.Value ? "true" : "false");
        }

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("liveBroadcasts", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "liveBroadcasts.list",
            quotaCost: YouTubeQuotaCosts.LiveBroadcastsList).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<LiveBroadcast>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates a YouTube live broadcast's metadata via <c>liveBroadcasts.update</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the write operation.</param>
    /// <param name="request">The <see cref="LiveBroadcastUpdateRequest"/> payload.</param>
    /// <param name="part">Optional comma-separated parts to update.</param>
    /// <returns>The updated <see cref="LiveBroadcast"/> resource.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="request"/> is <see langword="null"/>, or <see cref="LiveBroadcastUpdateRequest.Id"/> is missing.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit (<see cref="YouTubeQuotaCosts.LiveBroadcastsUpdate"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully updated the live broadcast.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>The authenticated user lacks permission to modify this broadcast.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveBroadcast?> UpdateAsync(
        YouTubeSession session,
        LiveBroadcastUpdateRequest request,
        string? part = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Id))
        {
            throw new ArgumentNullException(nameof(request), "Broadcast ID is required in LiveBroadcastUpdateRequest.");
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);

        string resolvedPart = !string.IsNullOrWhiteSpace(part)
            ? part
            : BuildUpdatePartList(request);

        NameValueCollection query = new() { { "part", resolvedPart } };
        Uri requestUri = Util.BuildUri(new("liveBroadcasts", UriKind.Relative), query);

        using JsonContent content = JsonContent.Create(request, options: YouTubeApi.SerializerOptions);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Put,
            requestUri,
            session,
            content,
            quotaOperation: "liveBroadcasts.update",
            quotaCost: YouTubeQuotaCosts.LiveBroadcastsUpdate).ConfigureAwait(false);

        LiveBroadcast? result = await YouTubeApi.ReadSingleResourceAsync<LiveBroadcast>(response, session.CancellationToken).ConfigureAwait(false);
        result?.HttpStatus = response.StatusCode;

        return result;
    }

    /// <summary>
    /// Transitions a YouTube live broadcast to a new lifecycle state via <c>liveBroadcasts.transition</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the state transition.</param>
    /// <param name="broadcastId">The ID of the broadcast to transition.</param>
    /// <param name="targetStatus">The target lifecycle status (<see cref="LiveBroadcastStatusTypes.Testing"/>, <see cref="LiveBroadcastStatusTypes.Live"/>, or <see cref="LiveBroadcastStatusTypes.Complete"/>).</param>
    /// <param name="part">Comma-separated resource parts to return. Defaults to <c>snippet,contentDetails,status</c>.</param>
    /// <returns>The transitioned <see cref="LiveBroadcast"/> resource.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="broadcastId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="targetStatus"/> is not a valid transition target.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit (<see cref="YouTubeQuotaCosts.LiveBroadcastsTransition"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully transitioned the live broadcast state.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>Invalid state transition or missing authorization.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveBroadcast?> TransitionAsync(
        YouTubeSession session,
        string broadcastId,
        LiveBroadcastStatusTypes targetStatus,
        string? part = "snippet,contentDetails,status")
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(broadcastId))
        {
            throw new ArgumentNullException(nameof(broadcastId));
        }

        if (targetStatus is not (LiveBroadcastStatusTypes.Testing or LiveBroadcastStatusTypes.Live or LiveBroadcastStatusTypes.Complete))
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Target status must be Testing, Live, or Complete.");
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);

        string statusString = new JsonCustomEnumConverter<LiveBroadcastStatusTypes>().Convert(targetStatus) ?? "live";
        NameValueCollection query = new()
        {
            { "broadcastStatus", statusString },
            { "id", broadcastId },
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet,contentDetails,status" : part }
        };

        Uri requestUri = Util.BuildUri(new("liveBroadcasts/transition", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Post,
            requestUri,
            session,
            quotaOperation: "liveBroadcasts.transition",
            quotaCost: YouTubeQuotaCosts.LiveBroadcastsTransition).ConfigureAwait(false);

        LiveBroadcast? result = await YouTubeApi.ReadSingleResourceAsync<LiveBroadcast>(response, session.CancellationToken).ConfigureAwait(false);
        result?.HttpStatus = response.StatusCode;

        return result;
    }

    /// <summary>
    /// Inserts an ad cuepoint into a live broadcast via <c>liveBroadcasts.cuepoint</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the cuepoint insertion.</param>
    /// <param name="broadcastId">The ID of the live broadcast.</param>
    /// <param name="cueType">The cuepoint type (defaults to <c>cueTypeAd</c>).</param>
    /// <param name="durationSeconds">Optional duration of the ad break in seconds.</param>
    /// <param name="walltimeMs">Optional UTC wall-clock insertion timestamp in milliseconds.</param>
    /// <param name="insertionOffsetTimeMs">Optional stream offset insertion time in milliseconds.</param>
    /// <returns>A <see cref="LiveBroadcastCuepoint"/> describing the inserted cuepoint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="broadcastId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit (<see cref="YouTubeQuotaCosts.LiveBroadcastsCuepoint"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully inserted the cuepoint.</description>
    /// </item>
    /// <item>
    /// <term>403 Forbidden</term>
    /// <description>Monetization/cuepoint insertion is not permitted on this broadcast.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<LiveBroadcastCuepoint?> InsertCuepointAsync(
        YouTubeSession session,
        string broadcastId,
        string cueType = "cueTypeAd",
        long? durationSeconds = null,
        long? walltimeMs = null,
        long? insertionOffsetTimeMs = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(broadcastId))
        {
            throw new ArgumentNullException(nameof(broadcastId));
        }

        session.RequireUserToken(YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);

        NameValueCollection query = new()
        {
            { "id", broadcastId },
            { "cueType", string.IsNullOrWhiteSpace(cueType) ? "cueTypeAd" : cueType }
        };

        if (durationSeconds.HasValue)
        {
            query.Add("durationSecs", durationSeconds.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (walltimeMs.HasValue)
        {
            query.Add("walltimeMs", walltimeMs.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (insertionOffsetTimeMs.HasValue)
        {
            query.Add("insertionOffsetTimeMs", insertionOffsetTimeMs.Value.ToString(CultureInfo.InvariantCulture));
        }

        Uri requestUri = Util.BuildUri(new("liveBroadcasts/cuepoint", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Post,
            requestUri,
            session,
            quotaOperation: "liveBroadcasts.cuepoint",
            quotaCost: YouTubeQuotaCosts.LiveBroadcastsCuepoint).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<LiveBroadcastCuepoint>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Derives the comma-separated <c>part</c> list from populated sections of <paramref name="request"/>.
    /// </summary>
    /// <param name="request">The update payload.</param>
    /// <returns>The resolved <c>part</c> parameter.</returns>
    private static string BuildUpdatePartList(LiveBroadcastUpdateRequest request)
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

        if (request.ContentDetails is not null)
        {
            parts.Add("contentDetails");
        }

        return parts.Count > 0 ? string.Join(',', parts) : "snippet,status";
    }

    #endregion Private Methods
}
