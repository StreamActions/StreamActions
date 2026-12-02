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
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents an external community moderation blocklist subscription for a <see cref="Workspace"/> or the entire instance.
/// </summary>
public sealed class BlocklistSubscription
{
    /// <summary>
    /// Gets or sets the unique subscription identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier, or <see langword="null"/> for an instance-wide subscription.
    /// </summary>
    public Guid? WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the operator-assigned display name for this blocklist subscription.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the external HTTPS URL from which blocklist entries are fetched.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Persisted as a string column in EF Core.")]
    public string SourceUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether periodic synchronization for this subscription is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the refresh interval in minutes between background fetch attempts.
    /// </summary>
    public int RefreshIntervalMinutes { get; set; } = 60;

    /// <summary>
    /// Gets or sets the HTTP <c>ETag</c> header value returned by the last successful fetch.
    /// </summary>
    public string? ETag { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the last fetch attempt.
    /// </summary>
    public DateTimeOffset? LastFetchedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the HTTP status code returned by the last fetch attempt, if any.
    /// </summary>
    public int? LastStatusCode { get; set; }

    /// <summary>
    /// Gets or sets the error message from the last failed fetch attempt, if any.
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    /// Gets or sets the count of parsed entries currently cached from this subscription.
    /// </summary>
    public int EntryCount { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of cached normalized blocklist entries.
    /// </summary>
    public string CachedEntriesJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the UTC timestamp when this subscription was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this subscription was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
