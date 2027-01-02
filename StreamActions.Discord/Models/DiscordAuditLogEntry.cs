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
/// Represents an individual entry in a Discord guild audit log.
/// </summary>
public sealed record DiscordAuditLogEntry
{
    #region Public Properties

    /// <summary>
    /// Gets the Discord audit log action type integer code.
    /// </summary>
    [JsonPropertyName("action_type")]
    public int? ActionType { get; init; }

    /// <summary>
    /// Gets the list of property changes recorded by this entry.
    /// </summary>
    [JsonPropertyName("changes")]
    public IReadOnlyList<DiscordAuditLogChange>? Changes { get; init; }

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
    /// Gets the reason specified by the moderator for this action.
    /// </summary>
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    /// <summary>
    /// Gets the snowflake ID of the affected entity (user, channel, role, webhook, etc.).
    /// </summary>
    [JsonPropertyName("target_id")]
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the snowflake ID of the user or application that performed the action.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    #endregion Public Properties
}
