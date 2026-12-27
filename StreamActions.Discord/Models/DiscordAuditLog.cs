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

using StreamActions.Common.Attributes;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild audit log response payload.
/// </summary>
[DocParser("Discord Audit Log Resource", 282, "https://docs.discord.com/developers/resources/audit-log", "discord/DiscordParser")]
public sealed record DiscordAuditLog
{
    #region Public Properties

    /// <summary>
    /// Gets the list of audit log entries matching the query.
    /// </summary>
    [JsonPropertyName("audit_log_entries")]
    public IReadOnlyList<DiscordAuditLogEntry>? AuditLogEntries { get; init; }

    /// <summary>
    /// Gets referenced Auto Moderation rules.
    /// </summary>
    [JsonPropertyName("auto_moderation_rules")]
    public IReadOnlyList<DiscordAutoModerationRule>? AutoModerationRules { get; init; }

    /// <summary>
    /// Gets referenced thread channels.
    /// </summary>
    [JsonPropertyName("threads")]
    public IReadOnlyList<DiscordChannel>? Threads { get; init; }

    /// <summary>
    /// Gets referenced users.
    /// </summary>
    [JsonPropertyName("users")]
    public IReadOnlyList<DiscordUser>? Users { get; init; }

    /// <summary>
    /// Gets referenced webhooks.
    /// </summary>
    [JsonPropertyName("webhooks")]
    public IReadOnlyList<DiscordWebhook>? Webhooks { get; init; }

    #endregion Public Properties
}
