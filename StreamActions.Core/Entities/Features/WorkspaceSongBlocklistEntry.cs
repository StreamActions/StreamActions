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
using StreamActions.Core.SongRequests;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a blocked YouTube video or channel entry for a <see cref="Workspace"/> song request queue.
/// </summary>
public sealed class WorkspaceSongBlocklistEntry
{
    /// <summary>
    /// Gets or sets the unique blocklist entry identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets whether this entry blocks a video ID or a channel ID.
    /// </summary>
    public SongBlocklistEntryType EntryType { get; set; } = SongBlocklistEntryType.VideoId;

    /// <summary>
    /// Gets or sets the blocked video identifier or channel identifier.
    /// </summary>
    public string TargetId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional moderator reason explaining why the target was blocked.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the blocklist entry was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
}
