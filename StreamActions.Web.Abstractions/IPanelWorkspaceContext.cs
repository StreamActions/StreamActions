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

namespace StreamActions.Web.Abstractions;

/// <summary>
/// Exposes active workspace metadata and permission evaluation for decoupled web UI plugin components.
/// </summary>
public interface IPanelWorkspaceContext
{
    /// <summary>
    /// Gets the identifier of the currently active workspace, or <see langword="null"/> if none is active.
    /// </summary>
    Guid? ActiveWorkspaceId { get; }

    /// <summary>
    /// Gets the display name of the currently active workspace, or <see langword="null"/> if none is active.
    /// </summary>
    string? ActiveWorkspaceName { get; }

    /// <summary>
    /// Gets the URL slug of the currently active workspace, or <see langword="null"/> if none is active.
    /// </summary>
    string? ActiveWorkspaceSlug { get; }

    /// <summary>
    /// Gets the primary platform identifier of the currently active workspace, or <see langword="null"/> if none is active.
    /// </summary>
    string? PrimaryPlatformId { get; }

    /// <summary>
    /// Occurs when the active workspace or user session context changes.
    /// </summary>
    event EventHandler? WorkspaceChanged;

    /// <summary>
    /// Initializes the workspace context if it has not yet been loaded.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous initialization operation.</returns>
    ValueTask InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates whether the current authenticated panel user is allowed the specified <paramref name="permissionKey"/> in the active workspace.
    /// </summary>
    /// <param name="permissionKey">The permission key to evaluate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if allowed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default);
}
