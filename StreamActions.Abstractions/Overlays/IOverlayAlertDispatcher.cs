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

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Dispatches overlay alerts, text overlays, and soundboard hooks for a workspace.
/// </summary>
public interface IOverlayAlertDispatcher
{
    /// <summary>
    /// Dispatches a media alert to the workspace overlay queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="file">The registered media file name or key.</param>
    /// <param name="durationSeconds">The display duration in seconds.</param>
    /// <param name="volume">The playback volume multiplier or percentage.</param>
    /// <param name="css">Optional sanitized custom CSS styling.</param>
    /// <param name="message">Optional sanitized overlay message text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    ValueTask DispatchAlertAsync(
        Guid workspaceId,
        string file,
        double durationSeconds = 5d,
        double volume = 1d,
        string? css = null,
        string? message = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a text-only alert banner to the workspace overlay queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="message">The sanitized alert message text.</param>
    /// <param name="durationSeconds">The display duration in seconds.</param>
    /// <param name="css">Optional sanitized custom CSS styling.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    ValueTask DispatchAlertTextAsync(
        Guid workspaceId,
        string message,
        double durationSeconds = 5d,
        string? css = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a registered soundboard hook playback event to the workspace overlay queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="hook">The registered soundboard hook identifier.</param>
    /// <param name="volume">The playback volume multiplier or percentage.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    ValueTask DispatchSoundAsync(
        Guid workspaceId,
        string hook,
        double volume = 1d,
        CancellationToken cancellationToken = default);
}

