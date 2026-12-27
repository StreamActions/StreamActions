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

using StreamActions.Discord.Components;
using StreamActions.Discord.Models;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Rest;

/// <summary>
/// Request payload for executing a webhook or creating an interaction follow-up message.
/// </summary>
public sealed record DiscordExecuteWebhookRequest
{
    #region Public Properties

    /// <summary>
    /// Gets the allowed mentions policy for this message.
    /// </summary>
    [JsonPropertyName("allowed_mentions")]
    public DiscordAllowedMentions? AllowedMentions { get; init; }

    /// <summary>
    /// Gets an override avatar URL for the webhook execution.
    /// </summary>
    [JsonPropertyName("avatar_url")]
    public Uri? AvatarUrl { get; init; }

    /// <summary>
    /// Gets interactive component rows attached to the message.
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
    /// Gets the <see cref="DiscordMessageFlags"/> bitfield (for example, <see cref="DiscordMessageFlags.Ephemeral"/> for interaction follow-ups).
    /// </summary>
    [JsonPropertyName("flags")]
    public DiscordMessageFlags? Flags { get; init; }

    /// <summary>
    /// Gets the thread name when posting to a forum or media channel webhook.
    /// </summary>
    [JsonPropertyName("thread_name")]
    public string? ThreadName { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is a TTS message.
    /// </summary>
    [JsonPropertyName("tts")]
    public bool? Tts { get; init; }

    /// <summary>
    /// Gets an override username for the webhook execution.
    /// </summary>
    [JsonPropertyName("username")]
    public string? Username { get; init; }

    #endregion Public Properties
}
