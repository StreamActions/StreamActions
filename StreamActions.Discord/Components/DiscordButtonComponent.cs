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

using StreamActions.Discord.Models;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Components;

/// <summary>
/// Represents a clickable Discord button component inside an <see cref="DiscordActionRowComponent"/>.
/// </summary>
public sealed record DiscordButtonComponent : DiscordMessageComponent
{
    #region Public Enums

    /// <summary>
    /// Identifies the visual style of a Discord button component.
    /// </summary>
    public enum DiscordButtonStyles
    {
        /// <summary>
        /// Blurple primary action button.
        /// </summary>
        Primary = 1,

        /// <summary>
        /// Grey secondary action button.
        /// </summary>
        Secondary = 2,

        /// <summary>
        /// Green confirmation button.
        /// </summary>
        Success = 3,

        /// <summary>
        /// Red destructive button.
        /// </summary>
        Danger = 4,

        /// <summary>
        /// Grey link button navigating to <see cref="Url"/>.
        /// </summary>
        Link = 5,

        /// <summary>
        /// Blurple SKU purchase button.
        /// </summary>
        Premium = 6
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the developer-defined custom identifier for non-link buttons (up to 100 characters).
    /// </summary>
    [JsonPropertyName("custom_id")]
    public string? CustomId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the button is disabled.
    /// </summary>
    [JsonPropertyName("disabled")]
    public bool? Disabled { get; init; }

    /// <summary>
    /// Gets the partial emoji displayed on the button.
    /// </summary>
    [JsonPropertyName("emoji")]
    public DiscordEmoji? Emoji { get; init; }

    /// <summary>
    /// Gets the text that appears on the button (up to 80 characters).
    /// </summary>
    [JsonPropertyName("label")]
    public string? Label { get; init; }

    /// <summary>
    /// Gets the visual <see cref="DiscordButtonStyles"/> of the button.
    /// </summary>
    [JsonPropertyName("style")]
    public DiscordButtonStyles? Style { get; init; }

    /// <summary>
    /// Gets the component type discriminator (<see cref="DiscordComponentTypes.Button"/>).
    /// </summary>
    [JsonPropertyName("type")]
    public override DiscordComponentTypes Type => DiscordComponentTypes.Button;

    /// <summary>
    /// Gets the target URL for <see cref="DiscordButtonStyles.Link"/> buttons.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    #endregion Public Properties
}
