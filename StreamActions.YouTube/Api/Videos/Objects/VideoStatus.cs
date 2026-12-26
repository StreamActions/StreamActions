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
/// Contains upload, privacy, and licensing status information for a YouTube video.
/// </summary>
public sealed record VideoStatus
{
    /// <summary>
    /// Whether the video can be embedded on external sites.
    /// </summary>
    [JsonPropertyName("embeddable")]
    public bool? Embeddable { get; init; }

    /// <summary>
    /// The video license (<c>youtube</c> or <c>creativeCommon</c>).
    /// </summary>
    [JsonPropertyName("license")]
    public string? License { get; init; }

    /// <summary>
    /// Whether the video is designated as made for kids.
    /// </summary>
    [JsonPropertyName("madeForKids")]
    public bool? MadeForKids { get; init; }

    /// <summary>
    /// The privacy status of the video (<c>public</c>, <c>unlisted</c>, or <c>private</c>).
    /// </summary>
    [JsonPropertyName("privacyStatus")]
    public string? PrivacyStatus { get; init; }

    /// <summary>
    /// Whether extended video statistics are publicly visible.
    /// </summary>
    [JsonPropertyName("publicStatsViewable")]
    public bool? PublicStatsViewable { get; init; }

    /// <summary>
    /// The UTC date and time when a private video is scheduled to become public.
    /// </summary>
    [JsonPropertyName("publishAt")]
    public DateTime? PublishAt { get; init; }

    /// <summary>
    /// The upload processing status (for example, <c>processed</c> or <c>uploaded</c>).
    /// </summary>
    [JsonPropertyName("uploadStatus")]
    public string? UploadStatus { get; init; }
}
