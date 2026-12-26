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
/// Represents an individual error item within a Google/YouTube API error payload.
/// </summary>
public sealed record YouTubeApiErrorItem
{
    /// <summary>
    /// The error domain (for example, <c>global</c> or <c>youtube.quota</c>).
    /// </summary>
    [JsonPropertyName("domain")]
    public string? Domain { get; init; }

    /// <summary>
    /// The location of the invalid parameter or field, if applicable.
    /// </summary>
    [JsonPropertyName("location")]
    public string? Location { get; init; }

    /// <summary>
    /// The type of location (for example, <c>parameter</c> or <c>header</c>).
    /// </summary>
    [JsonPropertyName("locationType")]
    public string? LocationType { get; init; }

    /// <summary>
    /// The human-readable error message.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// The machine-readable error reason code (for example, <c>quotaExceeded</c> or <c>forbidden</c>).
    /// </summary>
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }
}
