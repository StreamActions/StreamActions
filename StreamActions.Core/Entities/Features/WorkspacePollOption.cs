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
/// Represents an individual selectable option within a <see cref="WorkspacePoll"/>.
/// </summary>
public sealed class WorkspacePollOption
{
    /// <summary>
    /// Gets or sets the unique poll option identifier.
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
    /// Gets or sets the 1-based display and chat selection number for this option.
    /// </summary>
    public int OptionNumber { get; set; }

    /// <summary>
    /// Gets or sets the display label for this option.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase trimmed form of <see cref="Label"/> for case-insensitive option-text voting.
    /// </summary>
    public string NormalizedLabel { get; set; } = string.Empty;
}
