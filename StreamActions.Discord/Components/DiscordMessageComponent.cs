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

using StreamActions.Common.Attributes;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Components;

/// <summary>
/// Base record for Discord interactive message components.
/// </summary>
[DocParser("Discord Message Components Reference", 284, "https://docs.discord.com/developers/components/reference", "discord/DiscordParser")]
[JsonConverter(typeof(DiscordMessageComponentJsonConverter))]
public abstract record DiscordMessageComponent
{
    #region Public Properties

    /// <summary>
    /// Gets the component type discriminator.
    /// </summary>
    [JsonPropertyName("type")]
    public abstract DiscordComponentTypes Type { get; }

    #endregion Public Properties
}
