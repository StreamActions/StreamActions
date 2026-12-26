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
/// Represents the structured Google API error object returned on failed YouTube Data API v3 calls.
/// </summary>
public sealed record YouTubeApiError
{
    /// <summary>
    /// The numeric HTTP status code reported by the Google API error payload.
    /// </summary>
    [JsonPropertyName("code")]
    public int? Code { get; init; }

    /// <summary>
    /// The list of specific error entries associated with the failure.
    /// </summary>
    [JsonPropertyName("errors")]
    public IReadOnlyList<YouTubeApiErrorItem>? Errors { get; init; }

    /// <summary>
    /// The summary error message.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }
}
