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

namespace StreamActions.YouTube.Api.LiveChatModerators.Objects;

/// <summary>
/// Contains the live chat ID and moderator profile details for a <see cref="LiveChatModerator"/> resource.
/// </summary>
public sealed record LiveChatModeratorSnippet
{
    /// <summary>
    /// The live chat ID to which the moderator is assigned.
    /// </summary>
    [JsonPropertyName("liveChatId")]
    public string? LiveChatId { get; init; }

    /// <summary>
    /// Channel profile details identifying the moderator.
    /// </summary>
    [JsonPropertyName("moderatorDetails")]
    public YouTubeChannelProfileDetails? ModeratorDetails { get; init; }
}
