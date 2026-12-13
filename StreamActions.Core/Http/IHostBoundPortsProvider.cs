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

namespace StreamActions.Core.Http;

/// <summary>
/// Exposes the TCP ports actively bound by the current StreamActions host process (for example, Kestrel HTTP/HTTPS listeners)
/// so outbound HTTP requests can never target self-hosted loopback endpoints even when an allowlist entry exists.
/// </summary>
public interface IHostBoundPortsProvider
{
    /// <summary>
    /// Returns the collection of TCP ports currently bound by this host process.
    /// </summary>
    /// <returns>A read-only collection of bound TCP port numbers.</returns>
    IReadOnlyCollection<int> GetBoundPorts();
}

/// <summary>
/// Default <see cref="IHostBoundPortsProvider"/> implementation reporting no bound host ports.
/// </summary>
public sealed class EmptyHostBoundPortsProvider : IHostBoundPortsProvider
{
    /// <summary>
    /// Shared singleton instance of <see cref="EmptyHostBoundPortsProvider"/>.
    /// </summary>
    public static readonly EmptyHostBoundPortsProvider Instance = new();

    /// <inheritdoc/>
    public IReadOnlyCollection<int> GetBoundPorts() => [];
}
