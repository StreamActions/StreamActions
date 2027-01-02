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
/// Represents session start quota metadata returned by <c>GET /gateway/bot</c>.
/// </summary>
public sealed record DiscordSessionStartLimit
{
    #region Public Properties

    /// <summary>
    /// Gets the number of identify requests allowed per 5 seconds.
    /// </summary>
    [JsonPropertyName("max_concurrency")]
    public int? MaxConcurrency { get; init; }

    /// <summary>
    /// Gets the remaining number of session starts allowed before <see cref="ResetAfterMilliseconds"/>.
    /// </summary>
    [JsonPropertyName("remaining")]
    public int? Remaining { get; init; }

    /// <summary>
    /// Gets the number of milliseconds after which the session start limit resets.
    /// </summary>
    [JsonPropertyName("reset_after")]
    public int? ResetAfterMilliseconds { get; init; }

    /// <summary>
    /// Gets the total number of session starts the current user is allowed.
    /// </summary>
    [JsonPropertyName("total")]
    public int? Total { get; init; }

    #endregion Public Properties
}
