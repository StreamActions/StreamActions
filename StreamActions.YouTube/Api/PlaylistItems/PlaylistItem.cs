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
using StreamActions.YouTube.Api.PlaylistItems.Objects;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.PlaylistItems;

/// <summary>
/// Represents a YouTube playlist item resource and provides access to <c>playlistItems.list</c>.
/// </summary>
public sealed record PlaylistItem
{
    #region Public Properties

    /// <summary>
    /// Video-specific details for the playlist item.
    /// </summary>
    [JsonPropertyName("contentDetails")]
    public PlaylistItemContentDetails? ContentDetails { get; init; }

    /// <summary>
    /// The ETag of this playlist item resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique ID of the playlist item.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#playlistItem</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Basic details about the playlist item.
    /// </summary>
    [JsonPropertyName("snippet")]
    public PlaylistItemSnippet? Snippet { get; init; }

    /// <summary>
    /// Privacy status details for the playlist item.
    /// </summary>
    [JsonPropertyName("status")]
    public PlaylistItemStatus? Status { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves items from a YouTube playlist or by playlist item IDs via <c>playlistItems.list</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="playlistId">The playlist ID whose items should be retrieved.</param>
    /// <param name="ids">Optional playlist item IDs to retrieve.</param>
    /// <param name="videoId">Optional video ID filter within the specified <paramref name="playlistId"/>.</param>
    /// <param name="part">Comma-separated resource parts to request. Defaults to <c>snippet,contentDetails,status</c>.</param>
    /// <param name="maxResults">Optional maximum number of items to return (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="PlaylistItem"/> entries.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or neither <paramref name="playlistId"/> nor <paramref name="ids"/> is provided.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Both <paramref name="playlistId"/> and <paramref name="ids"/> are provided, or <paramref name="maxResults"/> is outside 1..50.</exception>
    /// <exception cref="InvalidOperationException">Required authentication credentials are missing from <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit per call (<see cref="YouTubeQuotaCosts.PlaylistItemsList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved playlist items.</description>
    /// </item>
    /// <item>
    /// <term>404 Not Found</term>
    /// <description>The specified playlist ID does not exist.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<PlaylistItem>?> GetAsync(
        YouTubeSession session,
        string? playlistId = null,
        IEnumerable<string>? ids = null,
        string? videoId = null,
        string? part = "snippet,contentDetails,status",
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        IReadOnlyList<string> idList = ids is not null
            ? [.. ids.Where(static id => !string.IsNullOrWhiteSpace(id))]
            : [];

        bool hasPlaylistId = !string.IsNullOrWhiteSpace(playlistId);
        bool hasIds = idList.Count > 0;

        if (!hasPlaylistId && !hasIds)
        {
            throw new ArgumentNullException(nameof(playlistId) + "," + nameof(ids), "Either playlistId or ids must be specified.");
        }

        if (hasPlaylistId && hasIds)
        {
            throw new ArgumentOutOfRangeException(nameof(playlistId) + "," + nameof(ids), 2, "Only one of playlistId or ids may be specified.");
        }

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        session.RequireApiKeyOrUserToken();

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet,contentDetails,status" : part }
        };

        if (hasPlaylistId)
        {
            query.Add("playlistId", playlistId);
        }

        if (hasIds)
        {
            query.Add("id", string.Join(',', idList));
        }

        if (!string.IsNullOrWhiteSpace(videoId))
        {
            query.Add("videoId", videoId);
        }

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("playlistItems", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "playlistItems.list",
            quotaCost: YouTubeQuotaCosts.PlaylistItemsList,
            useApiKeyWhenNoToken: true).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<PlaylistItem>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
