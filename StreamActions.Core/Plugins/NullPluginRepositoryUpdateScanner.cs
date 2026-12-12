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

namespace StreamActions.Core.Plugins;

/// <summary>
/// Default no-op <see cref="IPluginRepositoryUpdateScanner"/> used when no remote plugin update scanner is registered.
/// </summary>
public sealed class NullPluginRepositoryUpdateScanner : IPluginRepositoryUpdateScanner
{
    /// <summary>
    /// Cached empty snapshot returned by <see cref="GetLatestSnapshotAsync"/>.
    /// </summary>
    private static readonly PluginUpdateAvailabilitySnapshot _emptySnapshot = new([], LastCheckedAtUtc: null);

    /// <inheritdoc/>
    public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_emptySnapshot);
    }
}

