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

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents an action executed when a <see cref="DiscordAutoModerationRule"/> is triggered.
/// </summary>
public sealed record DiscordAutoModerationAction
{
    #region Public Enums

    /// <summary>
    /// Identifies the action type taken by Discord Auto Moderation.
    /// </summary>
    public enum DiscordAutoModerationActionTypes
    {
        /// <summary>
        /// Blocks a member's message and prevents it from being posted.
        /// </summary>
        BlockMessage = 1,

        /// <summary>
        /// Logs flagged content to a specified channel.
        /// </summary>
        SendAlertMessage = 2,

        /// <summary>
        /// Times out a user from sending or reacting to messages.
        /// </summary>
        Timeout = 3,

        /// <summary>
        /// Prevents a member from using text, voice, or other interactions.
        /// </summary>
        BlockMemberInteraction = 4
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets additional metadata needed during execution for this action type.
    /// </summary>
    [JsonPropertyName("metadata")]
    public DiscordAutoModerationActionMetadata? Metadata { get; init; }

    /// <summary>
    /// Gets the type of action to execute.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordAutoModerationActionTypes? Type { get; init; }

    #endregion Public Properties
}
