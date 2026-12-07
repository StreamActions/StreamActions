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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a platform-specific viewer identity linked to a canonical <see cref="WorkspaceViewerProfile"/> within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceViewerIdentity
{
    /// <summary>
    /// Gets or sets the unique viewer identity record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the canonical <see cref="WorkspaceViewerProfile"/> identifier.
    /// </summary>
    public Guid ViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the immutable normalized platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase login handle for this platform identity.
    /// </summary>
    public string NormalizedLogin { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the last known display name for this platform identity.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this identity is the primary identity on the canonical <see cref="WorkspaceViewerProfile"/>.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this identity was linked to its current <see cref="WorkspaceViewerProfile"/>.
    /// </summary>
    public DateTimeOffset LinkedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this identity was last unlinked from a multi-identity profile, if ever.
    /// </summary>
    public DateTimeOffset? LastUnlinkedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the canonical <see cref="WorkspaceViewerProfile"/> navigation property.
    /// </summary>
    public WorkspaceViewerProfile? ViewerProfile { get; set; }
}
