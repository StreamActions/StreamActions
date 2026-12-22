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
using StreamActions.Core.Overlays;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a unified browser-source overlay canvas persisted for a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceOverlay
{
    /// <summary>
    /// Gets or sets the unique overlay identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable overlay display name (max 128 characters).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase URL slug unique within <see cref="WorkspaceId"/> (max 128 characters).
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the canvas width in pixels (<c>1..7680</c>).
    /// </summary>
    public int Width { get; set; } = 1920;

    /// <summary>
    /// Gets or sets the canvas height in pixels (<c>1..4320</c>).
    /// </summary>
    public int Height { get; set; } = 1080;

    /// <summary>
    /// Gets or sets how the overlay canvas scales inside browser sources of differing viewport dimensions.
    /// </summary>
    public OverlayScalingMode ScalingMode { get; set; } = OverlayScalingMode.ProportionalFit;

    /// <summary>
    /// Gets or sets the optimistic concurrency revision counter, starting at <c>1</c> and incrementing on every save.
    /// </summary>
    public int Revision { get; set; } = 1;

    /// <summary>
    /// Gets or sets the serialized <see cref="OverlayDefinitionDocument"/> JSON payload.
    /// </summary>
    public string DefinitionJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the sanitized canvas-wide custom CSS stylesheet, if configured.
    /// </summary>
    public string? CustomCss { get; set; }

    /// <summary>
    /// Gets or sets the optional serialized JSON array of allowlisted external font URLs.
    /// </summary>
    public string? ExternalFontUrlsJson { get; set; }

    /// <summary>
    /// Gets or sets the optional Media VFS asset identifier used as an editor-only background preview reference.
    /// </summary>
    public Guid? EditorReferenceAssetId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the overlay was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the overlay was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
