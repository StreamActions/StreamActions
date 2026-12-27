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
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents command or component invocation details inside a <see cref="DiscordInteraction"/>.
/// </summary>
public sealed record DiscordInteractionData
{
    #region Public Properties

    /// <summary>
    /// Gets the <see cref="DiscordComponentTypes"/> when the interaction came from a message component.
    /// </summary>
    [JsonPropertyName("component_type")]
    public DiscordComponentTypes? ComponentType { get; init; }

    /// <summary>
    /// Gets the developer-defined custom ID of the invoked component or modal.
    /// </summary>
    [JsonPropertyName("custom_id")]
    public string? CustomId { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID if the command is guild-scoped.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the invoked command snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the name of the invoked application command.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the parameters submitted to the command.
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyList<DiscordInteractionDataOption>? Options { get; init; }

    /// <summary>
    /// Gets the target user or message snowflake ID for context menu commands.
    /// </summary>
    [JsonPropertyName("target_id")]
    public string? TargetId { get; init; }

    /// <summary>
    /// Gets the command type discriminator when invoking an application command.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordApplicationCommand.DiscordApplicationCommandTypes? Type { get; init; }

    /// <summary>
    /// Gets the selected string values when invoking a <see cref="DiscordStringSelectComponent"/>.
    /// </summary>
    [JsonPropertyName("values")]
    public IReadOnlyList<string>? Values { get; init; }

    #endregion Public Properties
}
