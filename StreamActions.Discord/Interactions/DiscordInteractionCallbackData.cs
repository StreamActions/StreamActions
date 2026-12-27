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

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents the <c>data</c> payload of a <see cref="DiscordInteractionResponse"/>.
/// </summary>
public sealed record DiscordInteractionCallbackData
{
    #region Public Properties

    /// <summary>
    /// Gets the allowed mentions policy for the response message.
    /// </summary>
    [JsonPropertyName("allowed_mentions")]
    public DiscordAllowedMentions? AllowedMentions { get; init; }

    /// <summary>
    /// Gets autocomplete suggestion choices when responding with <see cref="DiscordInteractionResponse.DiscordInteractionCallbackTypes.ApplicationCommandAutocompleteResult"/>.
    /// </summary>
    [JsonPropertyName("choices")]
    public IReadOnlyList<DiscordApplicationCommandOptionChoice>? Choices { get; init; }

    /// <summary>
    /// Gets interactive components attached to the response message or modal.
    /// </summary>
    [JsonPropertyName("components")]
    public IReadOnlyList<DiscordMessageComponent>? Components { get; init; }

    /// <summary>
    /// Gets the text content of the response message.
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>
    /// Gets the developer-defined custom ID when responding with a modal.
    /// </summary>
    [JsonPropertyName("custom_id")]
    public string? CustomId { get; init; }

    /// <summary>
    /// Gets rich embeds attached to the response message.
    /// </summary>
    [JsonPropertyName("embeds")]
    public IReadOnlyList<DiscordEmbed>? Embeds { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordMessageFlags"/> bitfield (for example, <see cref="DiscordMessageFlags.Ephemeral"/>).
    /// </summary>
    [JsonPropertyName("flags")]
    public DiscordMessageFlags? Flags { get; init; }

    /// <summary>
    /// Gets the modal dialog title when responding with a modal.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>
    /// Gets a value indicating whether the response is a TTS message.
    /// </summary>
    [JsonPropertyName("tts")]
    public bool? Tts { get; init; }

    #endregion Public Properties
}
