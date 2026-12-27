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
/// Represents a Discord standard or custom guild emoji object.
/// </summary>
[DocParser("Discord Emoji Resource", 282, "https://docs.discord.com/developers/resources/emoji", "discord/DiscordParser")]
public sealed record DiscordEmoji
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether this emoji is animated.
    /// </summary>
    [JsonPropertyName("animated")]
    public bool? Animated { get; init; }

    /// <summary>
    /// Gets a value indicating whether this emoji can be used; may be <see langword="false"/> due to loss of Server Boosts.
    /// </summary>
    [JsonPropertyName("available")]
    public bool? Available { get; init; }

    /// <summary>
    /// Gets the custom emoji snowflake ID, or <see langword="null"/> for standard Unicode emojis.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets a value indicating whether this emoji is managed by an integration.
    /// </summary>
    [JsonPropertyName("managed")]
    public bool? Managed { get; init; }

    /// <summary>
    /// Gets the emoji name or Unicode glyph.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether this emoji must be wrapped in colons.
    /// </summary>
    [JsonPropertyName("require_colons")]
    public bool? RequireColons { get; init; }

    /// <summary>
    /// Gets the role IDs allowed to use this emoji.
    /// </summary>
    [JsonPropertyName("roles")]
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>
    /// Gets the user that created this emoji.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    #endregion Public Properties
}
