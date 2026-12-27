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

namespace StreamActions.Core.Permissions;

/// <summary>
/// Default <see cref="IPlatformRoleRosterSync"/> backed by <see cref="IPermissionStore"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PlatformRoleRosterSync"/> class.
/// </remarks>
/// <param name="permissionStore">Optional permission store.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class PlatformRoleRosterSync(
    IPermissionStore? permissionStore = null,
    TimeProvider? timeProvider = null) : IPlatformRoleRosterSync
{
    /// <summary>
    /// Optional permission store persisting role roster entries.
    /// </summary>
    private readonly IPermissionStore? _permissionStore = permissionStore;

    /// <summary>
    /// Time provider used to stamp roster updates.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask UpsertRosterEntryAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? username,
        PlatformUserDesignations designations,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(workspaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        if (this._permissionStore is null)
        {
            return;
        }

        WorkspacePlatformRoleRoster entry = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = platformId.Trim().ToLowerInvariant(),
            PlatformUserId = platformUserId.Trim().ToLowerInvariant(),
            Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim(),
            Designations = designations,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };

        await this._permissionStore.UpsertRoleRosterAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask<IReadOnlyList<PlatformRoleRosterEntry>> GetRosterAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        if (this._permissionStore is null)
        {
            return [];
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        IReadOnlyList<WorkspacePlatformRoleRoster> rows = await this._permissionStore
            .GetPlatformRoleRosterByPlatformAsync(workspaceId, normalizedPlatformId, cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
        {
            return [];
        }

        List<PlatformRoleRosterEntry> entries = new(rows.Count);
        foreach (WorkspacePlatformRoleRoster row in rows)
        {
            entries.Add(new PlatformRoleRosterEntry(
                row.WorkspaceId,
                row.PlatformId,
                row.PlatformUserId,
                row.Username,
                row.Designations,
                row.UpdatedAtUtc));
        }

        return entries;
    }
}
