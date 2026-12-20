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

namespace StreamActions.Core.Obs;

/// <summary>
/// Manages per-workspace OBS WebSocket v5 connections and executes outbound scene, source, hotkey, and text commands.
/// </summary>
public interface IObsWebSocketService
{
    /// <summary>
    /// Returns the current OBS WebSocket connection status snapshot for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The current <see cref="ObsConnectionStatus"/>.</returns>
    ObsConnectionStatus GetStatus(Guid workspaceId);

    /// <summary>
    /// Connects or reconnects the OBS WebSocket v5 session for <paramref name="workspaceId"/> using stored workspace settings.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous connection operation.</returns>
    Task ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects any active OBS WebSocket v5 session and cancels pending reconnect attempts for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous disconnection operation.</returns>
    Task DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Switches the active OBS Studio program scene via <c>SetCurrentProgramScene</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sceneName">The target OBS scene name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous scene switch operation.</returns>
    Task SwitchSceneAsync(Guid workspaceId, string sceneName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets or toggles visibility of a scene item in OBS Studio via <c>GetSceneItemId</c>, optional <c>GetSceneItemEnabled</c>, and <c>SetSceneItemEnabled</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sceneName">The scene containing the source.</param>
    /// <param name="sourceName">The source name within the scene.</param>
    /// <param name="enabled">The desired visibility state, or <see langword="null"/> to toggle the current state.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resulting visibility state (<see langword="true"/> if visible, <see langword="false"/> if hidden).</returns>
    Task<bool> SetSourceVisibilityAsync(
        Guid workspaceId,
        string sceneName,
        string sourceName,
        bool? enabled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Triggers a named OBS Studio hotkey via <c>TriggerHotkeyByName</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="hotkeyName">The OBS hotkey name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous hotkey trigger operation.</returns>
    Task TriggerHotkeyAsync(Guid workspaceId, string hotkeyName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the <c>text</c> setting on an OBS Studio text input via <c>SetInputSettings</c> with <c>overlay: true</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="inputName">The OBS input/source name.</param>
    /// <param name="text">The text content to set.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous input update operation.</returns>
    Task SetTextGdiAsync(Guid workspaceId, string inputName, string text, CancellationToken cancellationToken = default);
}
