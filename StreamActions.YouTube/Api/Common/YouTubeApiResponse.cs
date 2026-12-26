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

using StreamActions.Common.Net;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.Common;

/// <summary>
/// Base record for YouTube Data API v3 JSON responses, adding structured <see cref="YouTubeApiError"/> details on top of <see cref="JsonApiResponse"/>.
/// </summary>
public record YouTubeApiResponse : JsonApiResponse
{
    /// <summary>
    /// The structured Google API error details normalized from failed responses, if present.
    /// </summary>
    [JsonPropertyName("api_error")]
    public YouTubeApiError? ApiError { get; init; }
}
