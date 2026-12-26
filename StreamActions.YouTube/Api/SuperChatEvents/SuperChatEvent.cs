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
using StreamActions.YouTube.Api.SuperChatEvents.Objects;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.SuperChatEvents;

/// <summary>
/// Represents a YouTube Super Chat / Super Sticker event resource and provides <c>superChatEvents.list</c>.
/// </summary>
public sealed record SuperChatEvent
{
    #region Public Properties

    /// <summary>
    /// The ETag of this Super Chat event resource.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique ID assigned to the Super Chat event.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The resource kind identifier (<c>youtube#superChatEvent</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Detailed purchase, supporter, and sticker metadata for the event.
    /// </summary>
    [JsonPropertyName("snippet")]
    public SuperChatEventSnippet? Snippet { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Lists Super Chat and Super Sticker events for the authenticated channel via <c>superChatEvents.list</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the request.</param>
    /// <param name="part">Comma-separated resource parts. Defaults to <c>id,snippet</c>.</param>
    /// <param name="hl">Optional BCP-47 localization language code.</param>
    /// <param name="maxResults">Optional maximum results per page (1 to 50).</param>
    /// <param name="pageToken">Optional pagination token.</param>
    /// <returns>A <see cref="YouTubeListResponse{TItem}"/> containing matching <see cref="SuperChatEvent"/> items.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxResults"/> is outside 1..50.</exception>
    /// <exception cref="InvalidOperationException">No valid user OAuth token is configured on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Quota cost: 1 unit (<see cref="YouTubeQuotaCosts.SuperChatEventsList"/>).
    /// </para>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved Super Chat events.</description>
    /// </item>
    /// <item>
    /// <term>401 Unauthorized</term>
    /// <description>The OAuth token is missing or expired.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<YouTubeListResponse<SuperChatEvent>?> GetAsync(
        YouTubeSession session,
        string? part = "id,snippet",
        string? hl = null,
        int? maxResults = null,
        string? pageToken = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (maxResults is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), maxResults, "maxResults must be between 1 and 50.");
        }

        session.RequireUserToken(YouTubeScope.YouTubeReadonly, YouTubeScope.YouTube, YouTubeScope.YouTubeForceSsl);

        NameValueCollection query = new()
        {
            { "part", string.IsNullOrWhiteSpace(part) ? "id,snippet" : part }
        };

        if (!string.IsNullOrWhiteSpace(hl))
        {
            query.Add("hl", hl);
        }

        if (maxResults.HasValue)
        {
            query.Add("maxResults", maxResults.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add("pageToken", pageToken);
        }

        Uri requestUri = Util.BuildUri(new("superChatEvents", UriKind.Relative), query);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(
            HttpMethod.Get,
            requestUri,
            session,
            quotaOperation: "superChatEvents.list",
            quotaCost: YouTubeQuotaCosts.SuperChatEventsList).ConfigureAwait(false);

        return await response.ReadFromJsonAsync<YouTubeListResponse<SuperChatEvent>>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
