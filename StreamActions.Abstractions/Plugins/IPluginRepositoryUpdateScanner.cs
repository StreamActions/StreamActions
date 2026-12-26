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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Represents an available update discovered for an installed plugin.
/// </summary>
/// <param name="PluginId">The unique identifier of the installed plugin.</param>
/// <param name="CurrentVersion">The currently installed version string.</param>
/// <param name="LatestVersion">The latest available version string.</param>
/// <param name="ReleaseNotesUrl">Optional URL to release notes for the update.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "ReleaseNotesUrl is serialized as a nullable string in the plugin update contract.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "ReleaseNotesUrl is serialized as a nullable string in the plugin update contract.")]
public sealed record AvailablePluginUpdate(
    string PluginId,
    string CurrentVersion,
    string LatestVersion,
    string? ReleaseNotesUrl = null);

/// <summary>
/// Represents the most recent snapshot of available plugin updates returned by <see cref="IPluginRepositoryUpdateScanner"/>.
/// </summary>
/// <param name="AvailableUpdates">The list of plugins with newer versions available.</param>
/// <param name="LastCheckedAtUtc">The optional UTC timestamp when the repository scan completed.</param>
public sealed record PluginUpdateAvailabilitySnapshot(
    IReadOnlyList<AvailablePluginUpdate> AvailableUpdates,
    DateTimeOffset? LastCheckedAtUtc = null);

/// <summary>
/// Provides read-only access to the latest discovered plugin update availability snapshot.
/// </summary>
public interface IPluginRepositoryUpdateScanner
{
    /// <summary>
    /// Retrieves the most recent plugin update availability snapshot.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="PluginUpdateAvailabilitySnapshot"/>.</returns>
    ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Triggers an immediate repository scan for plugin updates, falling back to <see cref="GetLatestSnapshotAsync"/> by default.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="PluginUpdateAvailabilitySnapshot"/>.</returns>
    ValueTask<PluginUpdateAvailabilitySnapshot> ScanNowAsync(
        CancellationToken cancellationToken = default) =>
        this.GetLatestSnapshotAsync(cancellationToken);
}

