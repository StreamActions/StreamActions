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
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Http;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IExternalHttpAllowlistService"/> for managing and matching
/// exact private-network HTTP endpoint allowlist entries.
/// </summary>
public sealed class ExternalHttpAllowlistService : IExternalHttpAllowlistService
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// The time provider used to stamp created and updated timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalHttpAllowlistService"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public ExternalHttpAllowlistService(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ExternalHttpAllowlistEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.ExternalHttpAllowlistEntries
                .OrderBy(static x => x.Label)
                .ThenBy(static x => x.Authority)
                .ThenBy(static x => x.AbsolutePath)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ExternalHttpAllowlistEntry?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.ExternalHttpAllowlistEntries
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ExternalHttpAllowlistEntry> UpsertAsync(
        ExternalHttpAllowlistEntry entry,
        CancellationToken cancellationToken = default)
    {
        ExternalHttpAllowlistEntry normalized = ExternalHttpAllowlistValidator.ValidateAndNormalize(entry);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            ExternalHttpAllowlistEntry? existing = null;
            if (normalized.Id != Guid.Empty)
            {
                existing = await db.ExternalHttpAllowlistEntries
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.Id == normalized.Id, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (existing is null)
            {
                ExternalHttpAllowlistEntry created = new()
                {
                    Id = normalized.Id == Guid.Empty ? Guid.CreateVersion7() : normalized.Id,
                    Label = normalized.Label,
                    Scheme = normalized.Scheme,
                    Authority = normalized.Authority,
                    AbsolutePath = normalized.AbsolutePath,
                    AuthorizedWorkspaceIdsJson = normalized.AuthorizedWorkspaceIdsJson,
                    AllowSecrets = normalized.AllowSecrets,
                    IsEnabled = normalized.IsEnabled,
                    CreatedAtUtc = normalized.CreatedAtUtc == default ? now : normalized.CreatedAtUtc,
                    UpdatedAtUtc = now,
                };

                _ = db.ExternalHttpAllowlistEntries.Add(created);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return created;
            }

            existing.Label = normalized.Label;
            existing.Scheme = normalized.Scheme;
            existing.Authority = normalized.Authority;
            existing.AbsolutePath = normalized.AbsolutePath;
            existing.AuthorizedWorkspaceIdsJson = normalized.AuthorizedWorkspaceIdsJson;
            existing.AllowSecrets = normalized.AllowSecrets;
            existing.IsEnabled = normalized.IsEnabled;
            existing.UpdatedAtUtc = now;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.ExternalHttpAllowlistEntries
                .Where(x => x.Id == id)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return deleted > 0;
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "URI schemes are canonicalized to lowercase ASCII.")]
    public async ValueTask<ExternalHttpAllowlistEntry?> FindMatchingEntryAsync(
        Guid workspaceId,
        Uri targetUri,
        string rawTargetUri,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetUri);

        if ((workspaceId == Guid.Empty)
            || string.IsNullOrWhiteSpace(rawTargetUri)
            || !string.IsNullOrEmpty(targetUri.UserInfo)
            || ExternalHttpAllowlistValidator.HasUnsafePathTraversal(rawTargetUri))
        {
            return null;
        }

        string targetScheme = targetUri.Scheme.ToLowerInvariant();
        if (targetScheme is not ("http" or "https"))
        {
            return null;
        }

        string? targetAuthority = ExternalHttpAllowlistValidator.NormalizeTargetAuthority(targetUri);
        if (targetAuthority is null)
        {
            return null;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<ExternalHttpAllowlistEntry> candidates = await db.ExternalHttpAllowlistEntries
                .Where(x => x.IsEnabled
                    && (x.Scheme == targetScheme)
                    && (x.Authority == targetAuthority)
                    && (x.AbsolutePath == targetUri.AbsolutePath))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (ExternalHttpAllowlistEntry candidate in candidates)
            {
                if (ExternalHttpAllowlistValidator.IsExactMatch(candidate, workspaceId, targetUri, rawTargetUri))
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
