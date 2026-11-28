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
/// Describes a browser-source overlay widget or layer contributed by a plugin or platform module.
/// </summary>
/// <param name="ComponentId">The unique overlay component identifier.</param>
/// <param name="PlatformId">The owning platform or module identifier.</param>
/// <param name="DisplayName">The human-readable display name.</param>
/// <param name="Description">A concise description of the overlay component.</param>
/// <param name="DefaultRoute">Optional relative browser-source route path for the overlay component.</param>
/// <param name="RequiredPermissionKey">Optional permission key required to configure this overlay component.</param>
public sealed record OverlayComponentDescriptor(
    string ComponentId,
    string PlatformId,
    string DisplayName,
    string Description,
    string? DefaultRoute = null,
    string? RequiredPermissionKey = null);

/// <summary>
/// Contributes browser-source overlay components from a plugin or platform module.
/// </summary>
public interface IOverlayComponentProvider
{
    /// <summary>
    /// Returns the overlay component descriptors provided by this module.
    /// </summary>
    /// <returns>A read-only list of <see cref="OverlayComponentDescriptor"/> records.</returns>
    IReadOnlyList<OverlayComponentDescriptor> GetOverlayComponents();
}

