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
/// Represents per-<see cref="Workspace"/> configuration and guardrails for Song Requests and the Media Queue.
/// </summary>
public sealed class WorkspaceSongRequestSettings
{
    /// <summary>
    /// Gets or sets the unique settings record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether viewer song requests are enabled for this workspace.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum allowed song duration in seconds (0 disables the duration cap).
    /// </summary>
    public int MaxDurationSeconds { get; set; } = 480;

    /// <summary>
    /// Gets or sets the minimum required YouTube view count (0 disables the view-count check).
    /// </summary>
    public long MinViewCount { get; set; }

    /// <summary>
    /// Gets or sets the minimum required like-to-view ratio (0.0 disables the ratio check).
    /// </summary>
    public double MinLikeToViewRatio { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether requested videos must allow embedding.
    /// </summary>
    public bool RequireEmbeddable { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether live and upcoming live streams are blocked from being requested.
    /// </summary>
    public bool BlockLiveStreams { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether age-restricted videos are blocked from being requested.
    /// </summary>
    public bool BlockAgeRestricted { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum number of queued songs permitted concurrently in the workspace.
    /// </summary>
    public int MaxQueueSize { get; set; } = 50;

    /// <summary>
    /// Gets or sets the maximum number of concurrent queued songs allowed per canonical viewer.
    /// </summary>
    public int MaxRequestsPerViewer { get; set; } = 3;

    /// <summary>
    /// Gets or sets the loyalty points cost deducted when a viewer submits a song request.
    /// </summary>
    public long RequestCostPoints { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether loyalty points are refunded when a viewer removes their request with <c>!wrongsong</c>.
    /// </summary>
    public bool RefundOnWrongSong { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether subscribers receive queue priority promotion.
    /// </summary>
    public bool AllowPriorityPromotionForSubscribers { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether VIPs receive queue priority promotion.
    /// </summary>
    public bool AllowPriorityPromotionForVips { get; set; } = true;

    /// <summary>
    /// Gets or sets the number of unique viewer skip votes required to automatically skip and advance the playing song.
    /// </summary>
    public int VoteSkipThreshold { get; set; } = 3;

    /// <summary>
    /// Gets or sets a value indicating whether the workspace backup playlist plays automatically when the viewer queue is empty.
    /// </summary>
    public bool BackupPlaylistEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether backup playlist tracks are selected using cryptographic shuffle instead of sequential wrap-around.
    /// </summary>
    public bool BackupPlaylistShuffle { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when these settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
