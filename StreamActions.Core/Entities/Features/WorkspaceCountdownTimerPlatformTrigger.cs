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

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents per-platform or third-party trigger rules bound to a <see cref="WorkspaceCountdownTimer"/>.
/// </summary>
public sealed class WorkspaceCountdownTimerPlatformTrigger
{
    /// <summary>
    /// Gets or sets the unique platform trigger rule identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspaceCountdownTimer"/> identifier.
    /// </summary>
    public Guid TimerId { get; set; }

    /// <summary>
    /// Gets or sets the normalized lowercase platform or third-party integration identifier (max 64 characters).
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether triggers from this platform are enabled for the timer.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the serialized JSON trigger configuration matrix for this platform.
    /// </summary>
    public string ConfigJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the UTC timestamp when this platform trigger rule was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
