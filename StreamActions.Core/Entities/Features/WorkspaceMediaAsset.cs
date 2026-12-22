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
/// Represents an uploaded media asset in a <see cref="Workspace"/> virtual file system.
/// </summary>
public sealed class WorkspaceMediaAsset
{
    /// <summary>
    /// Gets or sets the unique media asset identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the normalized virtual file system path relative to the workspace media root.
    /// </summary>
    public string VfsPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the human-readable display name for the media asset.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server-sniffed MIME content type.
    /// </summary>
    public string MimeType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the file size in bytes.
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the lowercase hexadecimal SHA-256 content digest.
    /// </summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional pixel width for image or video assets.
    /// </summary>
    public int? Width { get; set; }

    /// <summary>
    /// Gets or sets the optional pixel height for image or video assets.
    /// </summary>
    public int? Height { get; set; }

    /// <summary>
    /// Gets or sets the optional playback duration in milliseconds for audio or video assets.
    /// </summary>
    public int? DurationMs { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the media asset was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
}
