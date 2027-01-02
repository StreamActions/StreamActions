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
/// Request payload for creating a message in a Discord channel (<c>POST /channels/{channel_id}/messages</c>).
/// </summary>
public sealed record DiscordCreateMessageRequest
{
    #region Public Properties

    /// <summary>
    /// Gets the allowed mentions policy for this message.
    /// </summary>
    [JsonPropertyName("allowed_mentions")]
    public DiscordAllowedMentions? AllowedMentions { get; init; }

    /// <summary>
    /// Gets interactive component rows to include with the message.
    /// </summary>
    [JsonPropertyName("components")]
    public IReadOnlyList<DiscordMessageComponent>? Components { get; init; }

    /// <summary>
    /// Gets the message text content (up to 2000 characters).
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>
    /// Gets rich embeds attached to the message (up to 10 embeds).
    /// </summary>
    [JsonPropertyName("embeds")]
    public IReadOnlyList<DiscordEmbed>? Embeds { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordMessageFlags"/> bitfield for the message.
    /// </summary>
    [JsonPropertyName("flags")]
    public DiscordMessageFlags? Flags { get; init; }

    /// <summary>
    /// Gets the message reference when replying to or forwarding an existing message.
    /// </summary>
    [JsonPropertyName("message_reference")]
    public DiscordMessageReference? MessageReference { get; init; }

    /// <summary>
    /// Gets an optional client nonce used for deduplicating message sends.
    /// </summary>
    [JsonPropertyName("nonce")]
    public string? Nonce { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is a TTS message.
    /// </summary>
    [JsonPropertyName("tts")]
    public bool? Tts { get; init; }

    #endregion Public Properties
}
