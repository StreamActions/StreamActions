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
using StreamActions.YouTube.Api.LiveStreams.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveStreams;

/// <summary>
/// Represents a YouTube live ingestion stream resource and provides <c>liveStreams.list</c>.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Matches YouTube Live Streaming API liveStreams resource name.")]
public sealed record LiveStream
{
    #region Public Properties

    /// <summary>
    /// CDN ingestion settings and stream key details.
    /// </summary>
    [JsonPropertyName("cdn")]
    public LiveStreamCdn? Cdn { get; init; }

    /// <summary>
    /// The ETag of this live stream resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique YouTube live stream ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#liveStream</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Descriptive metadata for the live stream.
    /// </summary>
    [JsonPropertyName("snippet")]
    public LiveStreamSnippet? Snippet { get; init; }

    /// <summary>
    /// Current stream and health status information.
    /// </summary>
    [JsonPropertyName("status")]
    public LiveStreamStatus? StreamStatus { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves live streams owned by the authenticated user or matching specified IDs via <c>liveStreams.list</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="ids">Optional live stream IDs to retrieve.</param>
    /// <param name="mine">Optional flag to return only streams owned by the authenticated user.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>snippet,cdn,status</c>.</param>
    /// <param name="maxResults">Optional maximum results per page (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="LiveStream"/> items.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or neither <paramref name="ids"/> nor <paramref name="mine"/> is provided.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Both <paramref name="ids"/> and <paramref name="mine"/> are provided, or <paramref name="maxResults"/> is outside 1..50.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit (<see cref="YouTubeQuotaCosts.LiveStreamsList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved live streams.</description>
    /// </item>
    /// <item>
    /// <term>401 Unauthorized</term>
    /// <description>The OAuth token is missing or expired.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<LiveStream>?> GetAsync(
        YouTubeSession session,
        IEnumerable<string>? ids = null,
        bool? mine = null,
        string? part = "snippet,cdn,status",
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.RequireUserToken(YouTubeScope.YouTubeReadonly, YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl, YouTubeScope.YouTubePartner);

        IReadOnlyList<string> idList = ids is not null
            ? [.. ids.Where(static id => !string.IsNullOrWhiteSpace(id))]
            : [];

        if (idList.Count == 0 && mine != true)
        {
            throw new ArgumentNullException(nameof(ids) + "," + nameof(mine), "Either ids or mine=true must be specified.");
        }

        if (idList.Count > 0 && mine == true)
        {
            throw new ArgumentOutOfRangeException(nameof(ids) + "," + nameof(mine), 2, "ids and mine cannot both be specified.");
        }

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "snippet,cdn,status" : part }
        };

        if (idList.Count > 0)
        {
            query.Add("id", string.Join(',', idList));
        }

        if (mine == true)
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

        Uri requestUri = Util.BuildUri(new("liveStreams", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "liveStreams.list",
            quotaCost: YouTubeQuotaCosts.LiveStreamsList).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<LiveStream>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
