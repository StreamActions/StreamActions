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
/// Defines a per-workspace REST request quota window for isolating noisy workspaces from shared bot traffic.
/// </summary>
public sealed record DiscordWorkspaceRateLimitPolicy
{
    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWorkspaceRateLimitPolicy"/> record.
    /// </summary>
    public DiscordWorkspaceRateLimitPolicy()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWorkspaceRateLimitPolicy"/> record with explicit limits.
    /// </summary>
    /// <param name="maxRequestsPerWindow">The maximum number of requests permitted per <paramref name="window"/>.</param>
    /// <param name="window">The duration of the sliding quota window.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRequestsPerWindow"/> or <paramref name="window"/> is less than or equal to zero.</exception>
    public DiscordWorkspaceRateLimitPolicy(int maxRequestsPerWindow, TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequestsPerWindow);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);

        this.MaxRequestsPerWindow = maxRequestsPerWindow;
        this.Window = window;
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the maximum number of REST requests allowed within <see cref="Window"/> for a single workspace.
    /// </summary>
    public int? MaxRequestsPerWindow { get; init; }

    /// <summary>
    /// Gets the sliding window duration for <see cref="MaxRequestsPerWindow"/>.
    /// </summary>
    public TimeSpan? Window { get; init; }

    #endregion Public Properties
}
