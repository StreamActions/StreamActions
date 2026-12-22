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
/// Represents the persisted state and configuration of an overlay 2D physics cup for a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceOverlayCupState
{
    /// <summary>
    /// Gets or sets the unique cup state identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the normalized lowercase cup slug unique within <see cref="WorkspaceId"/> (max 128 characters).
    /// </summary>
    public string CupSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional associated <see cref="WorkspaceOverlay"/> identifier.
    /// </summary>
    public Guid? OverlayId { get; set; }

    /// <summary>
    /// Gets or sets the optional associated overlay component identifier.
    /// </summary>
    public Guid? ComponentId { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of active rigid bodies retained inside the cup.
    /// </summary>
    public int MaxActiveBodies { get; set; } = 150;

    /// <summary>
    /// Gets or sets the maximum number of tokens accepted per drop request.
    /// </summary>
    public int MaxTokensPerDrop { get; set; } = 50;

    /// <summary>
    /// Gets or sets the overflow policy applied when active bodies exceed <see cref="MaxActiveBodies"/>.
    /// </summary>
    public CupOverflowBehavior OverflowBehavior { get; set; } = CupOverflowBehavior.SpillOver;

    /// <summary>
    /// Gets or sets the container geometry preset (<c>glass</c>, <c>cup</c>, <c>jar</c>, or <c>pint</c>).
    /// </summary>
    public string ContainerPreset { get; set; } = "pint";

    /// <summary>
    /// Gets or sets the optional Media VFS asset identifier rendered behind the physics canvas.
    /// </summary>
    public Guid? BackgroundAssetId { get; set; }

    /// <summary>
    /// Gets or sets the optional Media VFS asset identifier rendered in front of the physics canvas as a cup rim.
    /// </summary>
    public Guid? ForegroundAssetId { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of active <see cref="CupTokenState"/> entries.
    /// </summary>
    public string TokensJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the UTC timestamp when the cup state was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
