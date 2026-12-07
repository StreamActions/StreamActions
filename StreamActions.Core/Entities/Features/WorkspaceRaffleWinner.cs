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
/// Represents a drawn winner record for a <see cref="WorkspaceRaffle"/>, including cross-platform Live Winner Chat Catch claim tracking.
/// </summary>
public sealed class WorkspaceRaffleWinner
{
    /// <summary>
    /// Gets or sets the unique winner record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspaceRaffle"/> identifier.
    /// </summary>
    public Guid RaffleId { get; set; }

    /// <summary>
    /// Gets or sets the canonical <see cref="WorkspaceViewerProfile"/> identifier of the winning viewer.
    /// </summary>
    public Guid ViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier on which the winning entry was submitted.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier on which the winning entry was submitted.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the winning viewer's display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the 1-based draw sequence number within the raffle.
    /// </summary>
    public int DrawSequence { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this draw was triggered as a reroll.
    /// </summary>
    public bool IsReroll { get; set; }

    /// <summary>
    /// Gets or sets the UTC expiration timestamp for the Live Winner Chat Catch window, or <see langword="null"/> when disabled.
    /// </summary>
    public DateTimeOffset? ClaimDeadlineUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the winner sent their first post-draw chat message across any linked platform, or <see langword="null"/> if unclaimed.
    /// </summary>
    public DateTimeOffset? ClaimedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier where the winner sent their first claiming chat message, if claimed.
    /// </summary>
    public string? ClaimedPlatformId { get; set; }

    /// <summary>
    /// Gets or sets the text of the winner's first claiming chat message (truncated to 500 characters), if claimed.
    /// </summary>
    public string? ClaimedMessage { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this winner was drawn.
    /// </summary>
    public DateTimeOffset DrawnAtUtc { get; set; }
}

