/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using StreamActions.Discord.Components;
using StreamActions.Discord.Models;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Rest;

/// <summary>
/// Request payload for editing an existing channel message (<c>PATCH /channels/{channel_id}/messages/{message_id}</c>).
/// </summary>
public sealed record DiscordEditMessageRequest
{
    #region Public Properties

    /// <summary>
    /// Gets the updated allowed mentions policy.
    /// </summary>
    [JsonPropertyName("allowed_mentions")]
    public DiscordAllowedMentions? AllowedMentions { get; init; }

    /// <summary>
    /// Gets the updated interactive components.
    /// </summary>
    [JsonPropertyName("components")]
    public IReadOnlyList<DiscordMessageComponent>? Components { get; init; }

    /// <summary>
    /// Gets the updated message text content.
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>
    /// Gets the updated rich embeds.
    /// </summary>
    [JsonPropertyName("embeds")]
    public IReadOnlyList<DiscordEmbed>? Embeds { get; init; }

    /// <summary>
    /// Gets the updated <see cref="DiscordMessageFlags"/> bitfield.
    /// </summary>
    [JsonPropertyName("flags")]
    public DiscordMessageFlags? Flags { get; init; }

    #endregion Public Properties
}
