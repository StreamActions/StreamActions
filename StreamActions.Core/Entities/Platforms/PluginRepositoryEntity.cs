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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Entities.Platforms;

/// <summary>
/// Represents a configured remote plugin repository feed persisted in the database.
/// </summary>
public sealed class PluginRepositoryEntity
{
    /// <summary>
    /// Gets or sets the unique database record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the unique repository slug identifier.
    /// </summary>
    public string RepositoryId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the human-readable display name of the repository.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the HTTPS URL of the repository's JSON catalog index.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Persisted as a normalized URL string for EF Core compatibility.")]
    public string IndexUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this repository is included in catalog queries and update scans.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether this repository is a default host-registered repository.
    /// </summary>
    public bool IsBuiltIn { get; set; }

    /// <summary>
    /// Gets or sets the last observed HTTP <c>ETag</c> for conditional index fetches.
    /// </summary>
    public string? LastETag { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp of the most recent successful fetch.
    /// </summary>
    public DateTimeOffset? LastFetchedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional error message captured during the last failed repository fetch.
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this repository entry was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this repository entry was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
