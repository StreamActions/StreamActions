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

using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.Common;

/// <summary>
/// Represents a paginated YouTube Data API v3 list response.
/// </summary>
/// <typeparam name="TItem">The type of each item in <see cref="Items"/>.</typeparam>
public record YouTubeListResponse<TItem> : YouTubeApiResponse
{
    /// <summary>
    /// The ETag of this resource list.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The list of returned resource items.
    /// </summary>
    [JsonPropertyName("items")]
    public IReadOnlyList<TItem>? Items { get; init; }

    /// <summary>
    /// The resource kind identifier (for example, <c>youtube#channelListResponse</c>).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// The token that can be used as the <c>pageToken</c> parameter to retrieve the next page in the result set.
    /// </summary>
    [JsonPropertyName("nextPageToken")]
    public string? NextPageToken { get; init; }

    /// <summary>
    /// General pagination counts for the result set.
    /// </summary>
    [JsonPropertyName("pageInfo")]
    public YouTubePageInfo? PageInfo { get; init; }

    /// <summary>
    /// The token that can be used as the <c>pageToken</c> parameter to retrieve the previous page in the result set.
    /// </summary>
    [JsonPropertyName("prevPageToken")]
    public string? PrevPageToken { get; init; }
}
