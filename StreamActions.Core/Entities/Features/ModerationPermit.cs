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
using StreamActions.Core.Moderation;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a temporary moderation filter bypass permit granted to a platform user within a <see cref="Workspace"/>.
/// </summary>
public sealed class ModerationPermit
{
    /// <summary>
    /// Gets or sets the unique permit identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier (for example, <c>twitch</c>).
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional username associated with the permitted user.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// Gets or sets the moderation filter category bypassed by this permit.
    /// </summary>
    public ModerationFilterCategory FilterCategory { get; set; } = ModerationFilterCategory.Links;

    /// <summary>
    /// Gets or sets the remaining number of filter bypasses allowed by this permit.
    /// </summary>
    public int RemainingUses { get; set; } = 1;

    /// <summary>
    /// Gets or sets the UTC timestamp when this permit expires.
    /// </summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional identifier of the moderator or operator who granted the permit.
    /// </summary>
    public string? GrantedByUserId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this permit was granted.
    /// </summary>
    public DateTimeOffset GrantedAtUtc { get; set; }
}
