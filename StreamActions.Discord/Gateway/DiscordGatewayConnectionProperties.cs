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

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents connection properties transmitted inside a Gateway <c>IDENTIFY</c> payload.
/// </summary>
public sealed record DiscordGatewayConnectionProperties
{
    #region Public Properties

    /// <summary>
    /// Gets the library name (<c>browser</c>).
    /// </summary>
    [JsonPropertyName("browser")]
    public string? Browser { get; init; }

    /// <summary>
    /// Gets the device name (<c>device</c>).
    /// </summary>
    [JsonPropertyName("device")]
    public string? Device { get; init; }

    /// <summary>
    /// Gets the operating system identifier (<c>os</c>).
    /// </summary>
    [JsonPropertyName("os")]
    public string? Os { get; init; }

    #endregion Public Properties
}
