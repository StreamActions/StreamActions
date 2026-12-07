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
/// Represents a requested or backup-playlist media item in a <see cref="Workspace"/> song queue.
/// </summary>
public sealed class WorkspaceSongQueueItem
{
    /// <summary>
    /// Gets or sets the unique queue item identifier.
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
    /// Gets or sets the display title of the video.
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
    /// Gets or sets the video duration in seconds.
    /// </summary>
    public int DurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional canonical <see cref="WorkspaceViewerProfile"/> identifier of the requester.
    /// </summary>
    public Guid? RequesterViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier through which the song was requested.
    /// </summary>
    public string RequesterPlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier of the requester.
    /// </summary>
    public string RequesterPlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the requester's display name captured at request time.
    /// </summary>
    public string RequesterDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the priority tier used to order playback (<c>PriorityTier DESC, Position ASC</c>).
    /// </summary>
    public int PriorityTier { get; set; }

    /// <summary>
    /// Gets or sets the monotonically increasing FIFO queue sequence number.
    /// </summary>
    public int Position { get; set; }

    /// <summary>
    /// Gets or sets the current lifecycle status of this song queue item.
    /// </summary>
    public SongQueueItemStatus Status { get; set; } = SongQueueItemStatus.Queued;

    /// <summary>
    /// Gets or sets a value indicating whether this item was auto-queued from the workspace backup playlist.
    /// </summary>
    public bool IsBackupPlaylistItem { get; set; }

    /// <summary>
    /// Gets or sets the canonical loyalty points spent when requesting this song.
    /// </summary>
    public long PointsPaid { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="PointsPaid"/> has been refunded.
    /// </summary>
    public bool PointsRefunded { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this item was requested or generated.
    /// </summary>
    public DateTimeOffset RequestedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when playback started, if started.
    /// </summary>
    public DateTimeOffset? StartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when playback finished, skipped, or removed, if completed.
    /// </summary>
    public DateTimeOffset? CompletedAtUtc { get; set; }
}
