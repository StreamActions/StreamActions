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

using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.Models;
using System.Text.Json;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Parses Gateway <c>DISPATCH</c> (<c>op: 0</c>) JSON payloads into strongly typed event models.
/// </summary>
public static class DiscordGatewayEventParser
{
    #region Public Methods

    /// <summary>
    /// Deserializes a Gateway <c>DISPATCH</c> <c>d</c> element based on <paramref name="eventName"/>.
    /// </summary>
    /// <param name="eventName">The Gateway dispatch event name (<c>t</c>).</param>
    /// <param name="data">The raw JSON payload element (<c>d</c>).</param>
    /// <returns>The strongly typed event object for supported events, or <see langword="null"/> if unrecognized or empty.</returns>
    public static object? ParseDispatch(string? eventName, JsonElement? data)
    {
        if (string.IsNullOrWhiteSpace(eventName) || !data.HasValue || data.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        JsonElement element = data.Value;
        JsonSerializerOptions options = DiscordApiConstants.SerializerOptions;

        return eventName switch
        {
            "READY" => element.Deserialize<DiscordReadyEvent>(options),
            "GUILD_CREATE" => element.Deserialize<DiscordGuildCreateEvent>(options),
            "INTERACTION_CREATE" => element.Deserialize<DiscordInteraction>(options),
            "MESSAGE_CREATE" => element.Deserialize<DiscordMessage>(options),
            "MESSAGE_UPDATE" => element.Deserialize<DiscordMessage>(options),
            "MESSAGE_DELETE" => element.Deserialize<DiscordMessageDeleteEvent>(options),
            "MESSAGE_DELETE_BULK" => element.Deserialize<DiscordMessageDeleteBulkEvent>(options),
            "GUILD_MEMBER_ADD" => element.Deserialize<DiscordGuildMemberEvent>(options),
            "GUILD_MEMBER_REMOVE" => element.Deserialize<DiscordGuildMemberRemoveEvent>(options),
            "GUILD_MEMBER_UPDATE" => element.Deserialize<DiscordGuildMemberUpdateEvent>(options),
            "MESSAGE_REACTION_ADD" => element.Deserialize<DiscordMessageReactionAddEvent>(options),
            "MESSAGE_REACTION_REMOVE" => element.Deserialize<DiscordMessageReactionRemoveEvent>(options),
            "THREAD_CREATE" => element.Deserialize<DiscordChannel>(options),
            "VOICE_STATE_UPDATE" => element.Deserialize<DiscordVoiceState>(options),
            "GUILD_AUDIT_LOG_ENTRY_CREATE" => element.Deserialize<DiscordGuildAuditLogEntryCreateEvent>(options),
            "AUTO_MODERATION_ACTION_EXECUTION" => element.Deserialize<DiscordAutoModerationActionExecutionEvent>(options),
            _ => null
        };
    }

    #endregion Public Methods
}
