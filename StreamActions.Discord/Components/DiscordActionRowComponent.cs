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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Components;

/// <summary>
/// Represents a Discord Action Row container holding interactive child components.
/// </summary>
public sealed record DiscordActionRowComponent : DiscordMessageComponent
{
    #region Public Properties

    /// <summary>
    /// Gets the child components contained in this Action Row.
    /// </summary>
    [JsonPropertyName("components")]
    public IReadOnlyList<DiscordMessageComponent>? Components { get; init; }

    /// <summary>
    /// Gets the component type discriminator (<see cref="DiscordComponentTypes.ActionRow"/>).
    /// </summary>
    [JsonPropertyName("type")]
    public override DiscordComponentTypes Type => DiscordComponentTypes.ActionRow;

    #endregion Public Properties
}
