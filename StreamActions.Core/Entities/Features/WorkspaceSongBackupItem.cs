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
/// Represents a track in a <see cref="Workspace"/> backup playlist played automatically when the viewer queue is empty.
/// </summary>
public sealed class WorkspaceSongBackupItem
{
    /// <summary>
    /// Gets or sets the unique backup playlist item identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the validated 11-character YouTube video identifier.
    /// </summary>
    public string VideoId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the track title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the YouTube channel identifier of the uploader.
    /// </summary>
    public string ChannelId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the YouTube channel display title of the uploader.
    /// </summary>
    public string ChannelTitle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the track duration in seconds.
    /// </summary>
    public int DurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the 1-based sequential sort order within the backup playlist.
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this track was added to the backup playlist.
    /// </summary>
    public DateTimeOffset AddedAtUtc { get; set; }
}
