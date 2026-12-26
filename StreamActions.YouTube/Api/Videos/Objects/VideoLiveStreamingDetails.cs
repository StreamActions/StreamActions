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
/// Contains live broadcast timing and chat metadata associated with a live or archived YouTube video.
/// </summary>
public sealed record VideoLiveStreamingDetails
{
    /// <summary>
    /// The ID of the currently active live chat associated with the video, if the broadcast has an active chat.
    /// </summary>
    [JsonPropertyName("activeLiveChatId")]
    public string? ActiveLiveChatId { get; init; }

    /// <summary>
    /// The UTC time that the broadcast actually ended.
    /// </summary>
    [JsonPropertyName("actualEndTime")]
    public DateTime? ActualEndTime { get; init; }

    /// <summary>
    /// The UTC time that the broadcast actually started.
    /// </summary>
    [JsonPropertyName("actualStartTime")]
    public DateTime? ActualStartTime { get; init; }

    /// <summary>
    /// The number of viewers currently watching the live stream.
    /// </summary>
    [JsonPropertyName("concurrentViewers")]
    public ulong? ConcurrentViewers { get; init; }

    /// <summary>
    /// The UTC time that the broadcast is scheduled to end.
    /// </summary>
    [JsonPropertyName("scheduledEndTime")]
    public DateTime? ScheduledEndTime { get; init; }

    /// <summary>
    /// The UTC time that the broadcast is scheduled to begin.
    /// </summary>
    [JsonPropertyName("scheduledStartTime")]
    public DateTime? ScheduledStartTime { get; init; }
}
