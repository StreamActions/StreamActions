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
using StreamActions.YouTube.Api.Channels.Objects;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.Channels;

/// <summary>
/// Represents a YouTube channel resource and provides access to <c>channels.list</c>.
/// </summary>
public sealed record Channel
{
    #region Private Constants

    /// <summary>
    /// Maximum number of channel IDs accepted by YouTube in a single <c>channels.list</c> request.
    /// </summary>
    private const int _maxIdsPerRequest = 50;

    #endregion Private Constants

    #region Public Properties

    /// <summary>
    /// Content details for the channel, including its uploads playlist ID.
    /// </summary>
    [JsonPropertyName("contentDetails")]
    public ChannelContentDetails? ContentDetails { get; init; }

    /// <summary>
    /// The ETag of this channel resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique YouTube channel ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#channel</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Basic profile details for the channel.
    /// </summary>
    [JsonPropertyName("snippet")]
    public ChannelSnippet? Snippet { get; init; }

    /// <summary>
    /// Aggregate view, video, and subscriber statistics for the channel.
    /// </summary>
    [JsonPropertyName("statistics")]
    public ChannelStatistics? Statistics { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves one or more YouTube channels via <c>channels.list</c>, automatically batching channel ID lookups in chunks of up to 50 IDs.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="ids">Optional YouTube channel IDs to retrieve (batched in groups of up to 50 per HTTP request).</param>
    /// <param name="forHandle">Optional YouTube handle (for example, <c>@handle</c>) to resolve.</param>
    /// <param name="forUsername">Optional legacy YouTube username to resolve.</param>
    /// <param name="mine"><see langword="true"/> to retrieve the authenticated user's channel (requires OAuth user token).</param>
    /// <param name="part">Comma-separated resource parts to request. Defaults to <c>snippet,contentDetails,statistics</c>.</param>
    /// <param name="maxResults">Optional maximum items per page (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="Channel"/> items, or error details.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or no filter (<paramref name="ids"/>, <paramref name="forHandle"/>, <paramref name="forUsername"/>, or <paramref name="mine"/>) is supplied.</exception>
    /// <exception cref="ArgumentOutOfRangeException">More than one mutually exclusive filter parameter is provided, or <paramref name="maxResults"/> is outside 1..50.</exception>
    /// <exception cref="InvalidOperationException">Required authentication credentials are missing from <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit per HTTP request (<see cref="YouTubeQuotaCosts.ChannelsList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved channel resources.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>Invalid query parameters or part specification.</description>
    /// </item>
    /// <item>
    /// <term>401 Unauthorized</term>
    /// <description>The OAuth token or API key is missing or invalid.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<Channel>?> GetAsync(
        YouTubeSession session,
        IEnumerable<string>? ids = null,
        string? forHandle = null,
        string? forUsername = null,
        bool mine = false,
        string? part = "snippet,contentDetails,statistics",
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        IReadOnlyList<string> idList = ids is not null
            ? [.. ids.Where(static id => !string.IsNullOrWhiteSpace(id))]
            : [];

        int filterCount = (idList.Count > 0 ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(forHandle) ? 1 : 0)
            + (!string.IsNullOrWhiteSpace(forUsername) ? 1 : 0)
            + (mine ? 1 : 0);

        if (filterCount == 0)
        {
            throw new ArgumentNullException(
                nameof(ids) + "," + nameof(forHandle) + "," + nameof(forUsername) + "," + nameof(mine),
                "Exactly one of ids, forHandle, forUsername, or mine must be specified.");
        }

        if (filterCount > 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ids) + "," + nameof(forHandle) + "," + nameof(forUsername) + "," + nameof(mine),
                filterCount,
                "Only one of ids, forHandle, forUsername, or mine may be specified in a single call.");
        }

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        if (mine)
        {
            session.RequireUserToken(YouTubeScope.YouTubeReadonly, YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);
        }
        else
        {
            session.RequireApiKeyOrUserToken();
        }

        string effectivePart = string.IsNullOrWhiteSpace(part) ? "snippet,contentDetails,statistics" : part;

        if (idList.Count > _maxIdsPerRequest)
        {
            List<Channel> allItems = [];
            YouTubeListResponse<Channel>? lastResponse = null;

            for (int offset = 0; offset < idList.Count; offset += _maxIdsPerRequest)
            {
                int count = Math.Min(_maxIdsPerRequest, idList.Count - offset);
                string[] batch = [.. idList.Skip(offset).Take(count)];
                YouTubeListResponse<Channel>? batchResponse = await ExecuteSingleRequestAsync(
                    session,
                    effectivePart,
                    batch,
                    forHandle: null,
                    forUsername: null,
                    mine: false,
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

        return await ExecuteSingleRequestAsync(
            session,
            effectivePart,
            idList,
            forHandle,
            forUsername,
            mine,
            maxResults,
            pageToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Executes a single <c>channels.list</c> HTTP request for up to 50 IDs or a single channel filter.
    /// </summary>
    /// <param name="session">The active <see cref="YouTubeSession"/>.</param>
    /// <param name="part">The resource parts parameter.</param>
    /// <param name="idList">Zero to 50 channel IDs.</param>
    /// <param name="forHandle">Optional handle filter.</param>
    /// <param name="forUsername">Optional legacy username filter.</param>
    /// <param name="mine">Whether to query the authenticated channel.</param>
    /// <param name="maxResults">Optional maximum page size.</param>
    /// <param name="pageToken">Optional pagination cursor.</param>
    /// <returns>The deserialized <see cref="YouTubeListResponse{TItem}"/>.</returns>
    private static async Task<YouTubeListResponse<Channel>?> ExecuteSingleRequestAsync(
        YouTubeSession session,
        string part,
        IReadOnlyList<string> idList,
        string? forHandle,
        string? forUsername,
        bool mine,
        int? maxResults,
        string? pageToken)
    {
        NameValueCollection query = new() { { "part", part } };

        if (idList.Count > 0)
        {
            query.Add("id", string.Join(',', idList));
        }

        if (!string.IsNullOrWhiteSpace(forHandle))
        {
            query.Add("forHandle", forHandle);
        }

        if (!string.IsNullOrWhiteSpace(forUsername))
        {
            query.Add("forUsername", forUsername);
        }

        if (mine)
        {
            query.Add("mine", "true");
        }

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("channels", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "channels.list",
            quotaCost: YouTubeQuotaCosts.ChannelsList,
            useApiKeyWhenNoToken: !mine).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<Channel>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Private Methods
}
