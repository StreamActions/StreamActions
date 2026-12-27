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

using StreamActions.Discord.Models;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway.Events;

/// <summary>
/// Represents the Gateway <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> dispatch event payload.
/// </summary>
public sealed record DiscordGuildAuditLogEntryCreateEvent
{
    #region Public Properties

    /// <summary>
    /// Gets the Discord audit log action type integer code.
    /// </summary>
    [JsonPropertyName("action_type")]
    public int? ActionType { get; init; }

    /// <summary>
    /// Gets the property changes recorded by this audit log entry.
    /// </summary>
    [JsonPropertyName("changes")]
    public IReadOnlyList<DiscordAuditLogChange>? Changes { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID where the audit log entry was created.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the audit log entry snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets optional extra metadata keyed by Discord option name.
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyDictionary<string, string>? Options { get; init; }

    /// <summary>
    /// Gets the reason specified by the moderator.
    /// </summary>
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    /// <summary>
    /// Gets the target entity snowflake ID.
    /// </summary>
    [JsonPropertyName("target_id")]
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the user or application snowflake ID that performed the action.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    #endregion Public Properties
}
