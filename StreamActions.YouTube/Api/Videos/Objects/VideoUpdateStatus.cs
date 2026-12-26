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

namespace StreamActions.YouTube.Api.Videos.Objects;

/// <summary>
/// Represents the writable status fields accepted by <c>videos.update</c>.
/// </summary>
public sealed record VideoUpdateStatus
{
    /// <summary>
    /// Whether the video can be embedded on external sites.
    /// </summary>
    [JsonPropertyName("embeddable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Embeddable { get; init; }

    /// <summary>
    /// The video license (<c>youtube</c> or <c>creativeCommon</c>).
    /// </summary>
    [JsonPropertyName("license")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? License { get; init; }

    /// <summary>
    /// The updated privacy status (<c>public</c>, <c>unlisted</c>, or <c>private</c>).
    /// </summary>
    [JsonPropertyName("privacyStatus")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrivacyStatus { get; init; }

    /// <summary>
    /// Whether extended statistics are publicly visible.
    /// </summary>
    [JsonPropertyName("publicStatsViewable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PublicStatsViewable { get; init; }

    /// <summary>
    /// The UTC date and time when a private video is scheduled to become public.
    /// </summary>
    [JsonPropertyName("publishAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PublishAt { get; init; }
}
