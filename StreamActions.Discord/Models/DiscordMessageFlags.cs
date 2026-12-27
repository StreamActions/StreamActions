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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents bitwise flags applied to a <see cref="DiscordMessage"/>.
/// </summary>
[Flags]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Matches Discord API Message Flags bitfield naming.")]
public enum DiscordMessageFlags
{
    /// <summary>
    /// No message flags.
    /// </summary>
    None = 0,

    /// <summary>
    /// This message has been published to subscribed channels.
    /// </summary>
    Crossposted = 1 << 0,

    /// <summary>
    /// This message originated from a message in another channel.
    /// </summary>
    IsCrosspost = 1 << 1,

    /// <summary>
    /// Do not include any embeds when serializing this message.
    /// </summary>
    SuppressEmbeds = 1 << 2,

    /// <summary>
    /// The source message for this crosspost has been deleted.
    /// </summary>
    SourceMessageDeleted = 1 << 3,

    /// <summary>
    /// This message came from the urgent message system.
    /// </summary>
    Urgent = 1 << 4,

    /// <summary>
    /// This message has an associated thread with the same ID as the message.
    /// </summary>
    HasThread = 1 << 5,

    /// <summary>
    /// This message is only visible to the user who invoked the interaction.
    /// </summary>
    Ephemeral = 1 << 6,

    /// <summary>
    /// This message is an interaction response and the bot is thinking.
    /// </summary>
    Loading = 1 << 7,

    /// <summary>
    /// This message failed to mention some roles and add their members to the thread.
    /// </summary>
    FailedToMentionSomeRolesInThread = 1 << 8,

    /// <summary>
    /// This message will not trigger push and desktop notifications.
    /// </summary>
    SuppressNotifications = 1 << 12,

    /// <summary>
    /// This message is a voice message.
    /// </summary>
    IsVoiceMessage = 1 << 13,

    /// <summary>
    /// Allows sending components using the v2 component layout system.
    /// </summary>
    IsComponentsV2 = 1 << 15
}
