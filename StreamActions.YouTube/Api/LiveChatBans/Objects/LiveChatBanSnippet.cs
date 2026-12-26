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
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatBans.Objects;

/// <summary>
/// Contains target user, duration, and ban type details for a YouTube live chat ban.
/// </summary>
public sealed record LiveChatBanSnippet
{
    /// <summary>
    /// The parsed <see cref="TimeSpan"/> corresponding to <see cref="BanDurationSeconds"/> when <see cref="Type"/> is <see cref="LiveChatBanTypes.Temporary"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? BanDuration => this.BanDurationSeconds.HasValue ? TimeSpan.FromSeconds(this.BanDurationSeconds.Value) : null;

    /// <summary>
    /// The ban duration in seconds, required when <see cref="Type"/> is <see cref="LiveChatBanTypes.Temporary"/>.
    /// </summary>
    [JsonPropertyName("banDurationSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ulong? BanDurationSeconds { get; init; }

    /// <summary>
    /// Profile details of the banned user.
    /// </summary>
    [JsonPropertyName("bannedUserDetails")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public YouTubeChannelProfileDetails? BannedUserDetails { get; init; }

    /// <summary>
    /// The live chat ID where the ban applies.
    /// </summary>
    [JsonPropertyName("liveChatId")]
    public string? LiveChatId { get; init; }

    /// <summary>
    /// The ban type (<see cref="LiveChatBanTypes.Permanent"/> or <see cref="LiveChatBanTypes.Temporary"/>).
    /// </summary>
    [JsonPropertyName("type")]
    public LiveChatBanTypes? Type { get; init; }
}
