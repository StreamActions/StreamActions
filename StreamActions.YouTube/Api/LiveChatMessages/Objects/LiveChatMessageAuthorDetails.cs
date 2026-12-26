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

namespace StreamActions.YouTube.Api.LiveChatMessages.Objects;

/// <summary>
/// Contains profile and role information about the author of a YouTube live chat message.
/// </summary>
public sealed record LiveChatMessageAuthorDetails
{
    /// <summary>
    /// The author's YouTube channel ID.
    /// </summary>
    [JsonPropertyName("channelId")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// The URL of the author's YouTube channel.
    /// </summary>
    [JsonPropertyName("channelUrl")]
    public Uri? ChannelUrl { get; init; }

    /// <summary>
    /// The author's display name.
    /// </summary>
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    /// <summary>
    /// Whether the author is a moderator in the live chat.
    /// </summary>
    [JsonPropertyName("isChatModerator")]
    public bool? IsChatModerator { get; init; }

    /// <summary>
    /// Whether the author is the owner of the live chat broadcast.
    /// </summary>
    [JsonPropertyName("isChatOwner")]
    public bool? IsChatOwner { get; init; }

    /// <summary>
    /// Whether the author is a channel member (sponsor) in the live chat.
    /// </summary>
    [JsonPropertyName("isChatSponsor")]
    public bool? IsChatSponsor { get; init; }

    /// <summary>
    /// Whether the author's identity has been verified by YouTube.
    /// </summary>
    [JsonPropertyName("isVerified")]
    public bool? IsVerified { get; init; }

    /// <summary>
    /// The URL of the author's avatar image.
    /// </summary>
    [JsonPropertyName("profileImageUrl")]
    public Uri? ProfileImageUrl { get; init; }
}
