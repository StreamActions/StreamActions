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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Platforms;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IPluginStateStore"/> backed by <see cref="StreamActionsDbContext.PluginStates"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DatabasePluginStateStore"/> class.
/// </remarks>
/// <param name="dbContextFactory">The database context factory.</param>
/// <param name="timeProvider">Optional time provider used for UTC timestamps.</param>
public sealed class DatabasePluginStateStore(
    IDbContextFactory<StreamActionsDbContext> dbContextFactory,
    TimeProvider? timeProvider = null) : IPluginStateStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory =
        dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));

    /// <summary>
    /// The time provider used for UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public async ValueTask<PluginWorkspaceState?> GetStateAsync(
        Guid workspaceId,
        string pluginId,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        string normalizedId = NormalizePluginId(pluginId);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginState? entity = await db.PluginStates
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.PluginId == normalizedId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null
                ? null
                : new PluginWorkspaceState(workspaceId, entity.PluginId, entity.IsEnabled, entity.UpdatedAtUtc);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<PluginWorkspaceState>> GetStatesForWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<PluginState> entities = await db.PluginStates
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.PluginId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. entities.Select(e => new PluginWorkspaceState(workspaceId, e.PluginId, e.IsEnabled, e.UpdatedAtUtc)),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask SetEnabledAsync(
        Guid workspaceId,
        string pluginId,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspaceId(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        string normalizedId = NormalizePluginId(pluginId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginState? existing = await db.PluginStates
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.PluginId == normalizedId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                _ = db.PluginStates.Add(new PluginState
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PluginId = normalizedId,
                    IsEnabled = isEnabled,
                    SettingsJson = "{}",
                    UpdatedAtUtc = now,
                });
            }
            else
            {
                existing.IsEnabled = isEnabled;
                existing.UpdatedAtUtc = now;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> IsEnabledForWorkspaceAsync(
        Guid workspaceId,
        string pluginId,
        bool defaultEnabled = true,
        CancellationToken cancellationToken = default)
    {
        PluginWorkspaceState? state = await this.GetStateAsync(workspaceId, pluginId, cancellationToken).ConfigureAwait(false);
        return state?.IsEnabled ?? defaultEnabled;
    }

    /// <summary>
    /// Validates that <paramref name="workspaceId"/> is non-empty.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to validate.</param>
    private static void ValidateWorkspaceId(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier must not be empty.", nameof(workspaceId));
        }
    }

    /// <summary>
    /// Normalizes a plugin identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="pluginId">The raw plugin identifier.</param>
    /// <returns>The normalized plugin identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Plugin identifiers are canonically lowercase invariant.")]
    private static string NormalizePluginId(string pluginId) => pluginId.Trim().ToLowerInvariant();
}
