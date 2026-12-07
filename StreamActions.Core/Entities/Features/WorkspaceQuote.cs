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
/// Represents a workspace quote with an immutable, monotonically assigned integer <see cref="QuoteNumber"/>.
/// </summary>
public sealed class WorkspaceQuote
{
    /// <summary>
    /// Gets or sets the unique quote record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the immutable workspace-scoped sequential quote number.
    /// </summary>
    public int QuoteNumber { get; set; }

    /// <summary>
    /// Gets or sets the quote text content.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name of the author or submitter who recorded the quote.
    /// </summary>
    public string AuthorDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the active stream game or category captured when the quote was created, if any.
    /// </summary>
    public string? GameCategory { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the quote was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
}
