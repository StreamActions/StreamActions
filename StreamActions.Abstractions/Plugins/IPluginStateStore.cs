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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Represents the persisted per-workspace enablement state for a specific plugin.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="PluginId">The unique plugin identifier.</param>
/// <param name="IsEnabled">Whether the plugin is enabled for the workspace.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the state was last updated.</param>
public sealed record PluginWorkspaceState(
    Guid WorkspaceId,
    string PluginId,
    bool IsEnabled,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Persists and queries per-workspace enable/disable state for installed plugins.
/// </summary>
public interface IPluginStateStore
{
    /// <summary>
    /// Retrieves the stored enablement state for a specific plugin within a workspace, if configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pluginId">The unique plugin identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The stored <see cref="PluginWorkspaceState"/>, or <see langword="null"/> if not explicitly set.</returns>
    ValueTask<PluginWorkspaceState?> GetStateAsync(
        Guid workspaceId,
        string pluginId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all explicitly stored plugin enablement states for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="PluginWorkspaceState"/> entries for the workspace.</returns>
    ValueTask<IReadOnlyList<PluginWorkspaceState>> GetStatesForWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets whether a plugin is enabled for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pluginId">The unique plugin identifier.</param>
    /// <param name="isEnabled"><see langword="true"/> to enable the plugin; <see langword="false"/> to disable it.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask SetEnabledAsync(
        Guid workspaceId,
        string pluginId,
        bool isEnabled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether a plugin is enabled for a workspace, falling back to <paramref name="defaultEnabled"/> when no override exists.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pluginId">The unique plugin identifier.</param>
    /// <param name="defaultEnabled">The default enablement state when no workspace override is stored.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if enabled; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> IsEnabledForWorkspaceAsync(
        Guid workspaceId,
        string pluginId,
        bool defaultEnabled = true,
        CancellationToken cancellationToken = default);
}
