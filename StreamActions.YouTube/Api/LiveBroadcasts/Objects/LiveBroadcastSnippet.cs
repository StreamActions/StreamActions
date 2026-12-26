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

using StreamActions.YouTube.Api.Common;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveBroadcasts.Objects;

/// <summary>
/// Contains descriptive metadata, scheduling timestamps, and the active live chat ID for a YouTube live broadcast.
/// </summary>
public sealed record LiveBroadcastSnippet
{
    /// <summary>
    /// The UTC date and time when the broadcast actually ended.
    /// </summary>
    [JsonPropertyName("actualEndTime")]
    public DateTime? ActualEndTime { get; init; }

    /// <summary>
    /// The UTC date and time when the broadcast actually started.
    /// </summary>
    [JsonPropertyName("actualStartTime")]
    public DateTime? ActualStartTime { get; init; }

    /// <summary>
    /// The YouTube channel ID owning the broadcast.
    /// </summary>
    [JsonPropertyName("channelId")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// The broadcast's description.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Whether this broadcast is the channel's default broadcast.
    /// </summary>
    [JsonPropertyName("isDefaultBroadcast")]
    public bool? IsDefaultBroadcast { get; init; }

    /// <summary>
    /// The live chat ID bound to this broadcast, used by <c>liveChatMessages</c> endpoints and gRPC streaming.
    /// </summary>
    [JsonPropertyName("liveChatId")]
    public string? LiveChatId { get; init; }

    /// <summary>
    /// The UTC date and time when the broadcast was created/published.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTime? PublishedAt { get; init; }

    /// <summary>
    /// The UTC date and time when the broadcast is scheduled to end.
    /// </summary>
    [JsonPropertyName("scheduledEndTime")]
    public DateTime? ScheduledEndTime { get; init; }

    /// <summary>
    /// The UTC date and time when the broadcast is scheduled to begin.
    /// </summary>
    [JsonPropertyName("scheduledStartTime")]
    public DateTime? ScheduledStartTime { get; init; }

    /// <summary>
    /// A map of thumbnail images for the broadcast.
    /// </summary>
    [JsonPropertyName("thumbnails")]
    public YouTubeThumbnails? Thumbnails { get; init; }

    /// <summary>
    /// The broadcast's title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }
}
