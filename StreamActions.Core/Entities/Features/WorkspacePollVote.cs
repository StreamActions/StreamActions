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
/// Represents an individual option selection cast by a viewer in a <see cref="WorkspacePoll"/>.
/// </summary>
public sealed class WorkspacePollVote
{
    /// <summary>
    /// Gets or sets the unique vote record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspacePoll"/> identifier.
    /// </summary>
    public Guid PollId { get; set; }

    /// <summary>
    /// Gets or sets the selected <see cref="WorkspacePollOption"/> identifier.
    /// </summary>
    public Guid OptionId { get; set; }

    /// <summary>
    /// Gets or sets the canonical <see cref="WorkspaceViewerProfile"/> identifier (or deterministic per-viewer key) used for cross-platform deduplication.
    /// </summary>
    public Guid ViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier through which the vote was cast.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier of the voter.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the voter's display name captured when voting.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC timestamp when the vote was initially cast.
    /// </summary>
    public DateTimeOffset VotedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the vote was last updated or replaced.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
