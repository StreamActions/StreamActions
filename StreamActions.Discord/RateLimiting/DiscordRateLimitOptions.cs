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

namespace StreamActions.Discord.RateLimiting;

/// <summary>
/// Configures global bot rate limiting, retry limits, and default per-workspace REST quota policies for <see cref="DiscordRateLimiter"/>.
/// </summary>
public sealed record DiscordRateLimitOptions
{
    #region Public Properties

    /// <summary>
    /// Gets the optional default quota policy applied to workspace keys that do not have an explicit override.
    /// </summary>
    public DiscordWorkspaceRateLimitPolicy? DefaultWorkspacePolicy { get; init; }

    /// <summary>
    /// Gets the maximum number of global requests allowed per bot token scope within <see cref="GlobalWindow"/>. Defaults to <c>50</c>.
    /// </summary>
    public int? GlobalRequestsPerWindow { get; init; }

    /// <summary>
    /// Gets the sliding window duration for the global bot token cap. Defaults to <c>1</c> second.
    /// </summary>
    public TimeSpan? GlobalWindow { get; init; }

    /// <summary>
    /// Gets the maximum number of automatic retries performed when Discord returns HTTP <c>429 Too Many Requests</c>. Defaults to <c>3</c>.
    /// </summary>
    public int? MaxRateLimitRetries { get; init; }

    /// <summary>
    /// Gets the <see cref="System.TimeProvider"/> used for window calculations and retry delays. Defaults to <see cref="System.TimeProvider.System"/>.
    /// </summary>
    public TimeProvider? TimeProvider { get; init; }

    #endregion Public Properties
}
