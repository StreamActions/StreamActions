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

namespace StreamActions.Core.Updates;

/// <summary>
/// Captures the cached result of comparing the running StreamActions version against the latest stable GitHub Release.
/// </summary>
/// <param name="CurrentVersion">The running application semantic version with build metadata stripped.</param>
/// <param name="LatestVersionTag">The latest stable GitHub Release tag name, if discovered and valid.</param>
/// <param name="ReleaseUrl">The validated GitHub Release HTML URL, if available and permitted.</param>
/// <param name="IsUpdateAvailable">Whether <paramref name="LatestVersionTag"/> is strictly newer than <paramref name="CurrentVersion"/> under SemVer 2.0.0 precedence.</param>
/// <param name="LastCheckedAtUtc">The UTC timestamp of the most recent update check attempt, or <see langword="null"/> if never checked.</param>
/// <param name="NextAllowedCheckAtUtc">The UTC timestamp before which outbound update checks are paused due to rate limiting, if active.</param>
/// <param name="LastError">A sanitized diagnostic summary if the most recent check failed.</param>
public sealed record AppUpdateAvailabilitySnapshot(
    string CurrentVersion,
    string? LatestVersionTag,
    Uri? ReleaseUrl,
    bool IsUpdateAvailable,
    DateTimeOffset? LastCheckedAtUtc,
    DateTimeOffset? NextAllowedCheckAtUtc = null,
    string? LastError = null);

/// <summary>
/// Checks for newer stable StreamActions releases and caches the latest availability snapshot.
/// </summary>
public interface IAppUpdateScanner
{
    /// <summary>
    /// Gets the most recently cached application update availability snapshot without performing network I/O.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest cached <see cref="AppUpdateAvailabilitySnapshot"/>.</returns>
    ValueTask<AppUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Triggers a serialized on-demand check for newer stable StreamActions releases, honoring conditional ETags and rate-limit backoff.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The refreshed <see cref="AppUpdateAvailabilitySnapshot"/>.</returns>
    ValueTask<AppUpdateAvailabilitySnapshot> ScanNowAsync(
        CancellationToken cancellationToken = default) => this.GetLatestSnapshotAsync(cancellationToken);
}
