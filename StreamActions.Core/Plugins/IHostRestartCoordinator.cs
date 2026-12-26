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
/// Coordinates a graceful host shutdown or restart after staged plugin or configuration mutations.
/// </summary>
public interface IHostRestartCoordinator
{
    /// <summary>
    /// Gets a value indicating whether a graceful restart has already been requested.
    /// </summary>
    bool IsRestartRequested { get; }

    /// <summary>
    /// Requests a graceful host shutdown/restart for the specified <paramref name="reason"/>.
    /// </summary>
    /// <param name="reason">The diagnostic reason explaining why a restart was requested.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous request.</returns>
    ValueTask RequestGracefulRestartAsync(string reason, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default no-op <see cref="IHostRestartCoordinator"/> registered when no daemon host lifetime coordinator overrides it.
/// </summary>
public sealed class NullHostRestartCoordinator : IHostRestartCoordinator
{
    /// <inheritdoc/>
    public bool IsRestartRequested => false;

    /// <inheritdoc/>
    public ValueTask RequestGracefulRestartAsync(string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
