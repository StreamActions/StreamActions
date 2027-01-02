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

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents Discord Gateway bitwise intent flags subscribed to during <c>IDENTIFY</c>.
/// </summary>
[Flags]
public enum DiscordGatewayIntents
{
    /// <summary>
    /// No Gateway intents enabled.
    /// </summary>
    None = 0,

    /// <summary>
    /// Guild lifecycle, roles, channels, and threads events.
    /// </summary>
    Guilds = 1 << 0,

    /// <summary>
    /// Privileged guild member add, update, and remove events (does not require full-guild chunking).
    /// </summary>
    GuildMembers = 1 << 1,

    /// <summary>
    /// Guild ban and audit log entry events.
    /// </summary>
    GuildModeration = 1 << 2,

    /// <summary>
    /// Guild emoji, sticker, and soundboard expression events.
    /// </summary>
    GuildExpressions = 1 << 3,

    /// <summary>
    /// Guild integration events.
    /// </summary>
    GuildIntegrations = 1 << 4,

    /// <summary>
    /// Guild webhook update events.
    /// </summary>
    GuildWebhooks = 1 << 5,

    /// <summary>
    /// Guild invite create and delete events.
    /// </summary>
    GuildInvites = 1 << 6,

    /// <summary>
    /// Guild voice state and channel server update events.
    /// </summary>
    GuildVoiceStates = 1 << 7,

    /// <summary>
    /// Privileged presence update intent; disallowed by <see cref="DiscordGatewayShardClient"/>.
    /// </summary>
    GuildPresences = 1 << 8,

    /// <summary>
    /// Guild message create, update, and delete events.
    /// </summary>
    GuildMessages = 1 << 9,

    /// <summary>
    /// Guild message reaction add, remove, and clear events.
    /// </summary>
    GuildMessageReactions = 1 << 10,

    /// <summary>
    /// Guild typing start events.
    /// </summary>
    GuildMessageTyping = 1 << 11,

    /// <summary>
    /// Direct message create, update, and delete events.
    /// </summary>
    DirectMessages = 1 << 12,

    /// <summary>
    /// Direct message reaction events.
    /// </summary>
    DirectMessageReactions = 1 << 13,

    /// <summary>
    /// Direct message typing events.
    /// </summary>
    DirectMessageTyping = 1 << 14,

    /// <summary>
    /// Privileged opt-in intent required to receive non-empty message content in guild messages.
    /// </summary>
    MessageContent = 1 << 15,

    /// <summary>
    /// Guild scheduled event notifications.
    /// </summary>
    GuildScheduledEvents = 1 << 16,

    /// <summary>
    /// Auto Moderation rule create, update, and delete events.
    /// </summary>
    AutoModerationConfiguration = 1 << 20,

    /// <summary>
    /// Auto Moderation action execution events.
    /// </summary>
    AutoModerationExecution = 1 << 21,

    /// <summary>
    /// Guild poll vote add and remove events.
    /// </summary>
    GuildMessagePolls = 1 << 24,

    /// <summary>
    /// Direct message poll vote add and remove events.
    /// </summary>
    DirectMessagePolls = 1 << 25
}
