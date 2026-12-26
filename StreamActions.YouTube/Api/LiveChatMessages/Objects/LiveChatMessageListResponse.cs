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

namespace StreamActions.YouTube.Api.LiveChatMessages.Objects;

/// <summary>
/// Represents a paginated or streamed response of YouTube live chat messages, including polling interval and stream offline metadata.
/// </summary>
public sealed record LiveChatMessageListResponse : YouTubeListResponse<LiveChatMessage>
{
    /// <summary>
    /// The currently active live chat poll message, if a poll is running.
    /// </summary>
    [JsonPropertyName("activePollItem")]
    public LiveChatMessage? ActivePollItem { get; init; }

    /// <summary>
    /// The UTC timestamp when the associated live broadcast ended, indicating chat streaming should stop.
    /// </summary>
    [JsonPropertyName("offlineAt")]
    public DateTime? OfflineAt { get; init; }

    /// <summary>
    /// Recommended wait interval in milliseconds before issuing the next REST <c>liveChatMessages.list</c> poll.
    /// </summary>
    [JsonPropertyName("pollingIntervalMillis")]
    public long? PollingIntervalMillis { get; init; }
}
