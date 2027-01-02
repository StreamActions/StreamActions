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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents an initial response payload sent to Discord's interaction callback endpoint.
/// </summary>
public sealed record DiscordInteractionResponse
{
    #region Public Enums

    /// <summary>
    /// Identifies the Discord interaction response callback type.
    /// </summary>
    public enum DiscordInteractionCallbackTypes
    {
        /// <summary>
        /// Acknowledges a <c>PING</c> interaction.
        /// </summary>
        Pong = 1,

        /// <summary>
        /// Responds to an interaction with an immediate channel message.
        /// </summary>
        ChannelMessageWithSource = 4,

        /// <summary>
        /// Acknowledges an interaction and displays a loading indicator while the bot prepares an edit.
        /// </summary>
        DeferredChannelMessageWithSource = 5,

        /// <summary>
        /// Acknowledges a component interaction without displaying a loading state; the original message may be edited later.
        /// </summary>
        DeferredUpdateMessage = 6,

        /// <summary>
        /// Updates the message a component interaction was attached to.
        /// </summary>
        UpdateMessage = 7,

        /// <summary>
        /// Returns autocomplete choices for an application command option.
        /// </summary>
        ApplicationCommandAutocompleteResult = 8,

        /// <summary>
        /// Displays a popup modal dialog to the invoking user.
        /// </summary>
        Modal = 9
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the response message, autocomplete choices, or modal payload data.
    /// </summary>
    [JsonPropertyName("data")]
    public DiscordInteractionCallbackData? Data { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordInteractionCallbackTypes"/> callback type.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordInteractionCallbackTypes? Type { get; init; }

    #endregion Public Properties
}
