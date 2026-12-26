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
/// Contains moderation details for a <see cref="LiveChatMessageTypes.UserBannedEvent"/> message.
/// </summary>
public sealed record LiveChatUserBannedDetails
{
    /// <summary>
    /// The parsed <see cref="TimeSpan"/> corresponding to <see cref="BanDurationSeconds"/>, when <see cref="BanType"/> is <see cref="LiveChatBanTypes.Temporary"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? BanDuration => this.BanDurationSeconds.HasValue ? TimeSpan.FromSeconds(this.BanDurationSeconds.Value) : null;

    /// <summary>
    /// The duration of the timeout in seconds when <see cref="BanType"/> is <see cref="LiveChatBanTypes.Temporary"/>.
    /// </summary>
    [JsonPropertyName("banDurationSeconds")]
    public ulong? BanDurationSeconds { get; init; }

    /// <summary>
    /// The type of ban applied (<see cref="LiveChatBanTypes.Permanent"/> or <see cref="LiveChatBanTypes.Temporary"/>).
    /// </summary>
    [JsonPropertyName("banType")]
    public LiveChatBanTypes? BanType { get; init; }

    /// <summary>
    /// Profile details of the banned user.
    /// </summary>
    [JsonPropertyName("bannedUserDetails")]
    public YouTubeChannelProfileDetails? BannedUserDetails { get; init; }
}
