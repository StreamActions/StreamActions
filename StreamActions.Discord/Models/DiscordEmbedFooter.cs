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

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents the footer block of a <see cref="DiscordEmbed"/>.
/// </summary>
public sealed record DiscordEmbedFooter
{
    #region Public Properties

    /// <summary>
    /// Gets the URL of the footer icon.
    /// </summary>
    [JsonPropertyName("icon_url")]
    public Uri? IconUrl { get; init; }

    /// <summary>
    /// Gets a proxied URL of the footer icon.
    /// </summary>
    [JsonPropertyName("proxy_icon_url")]
    public Uri? ProxyIconUrl { get; init; }

    /// <summary>
    /// Gets the footer text (up to 2048 characters).
    /// </summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    #endregion Public Properties
}
