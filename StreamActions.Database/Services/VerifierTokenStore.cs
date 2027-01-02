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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IVerifierTokenStore"/>.
/// </summary>
public sealed class VerifierTokenStore : IVerifierTokenStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="VerifierTokenStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public VerifierTokenStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceVerifierToken> CreateAsync(
        WorkspaceVerifierToken token,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);

        if (token.Id == Guid.Empty)
        {
            token.Id = Guid.CreateVersion7();
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = db.WorkspaceVerifierTokens.Add(token);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return token;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceVerifierToken?> GetByIdAsync(
        Guid workspaceId,
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceVerifierTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.ScopeLevel == VerifierTokenOwnerScope.Workspace
                        && x.WorkspaceId == workspaceId
                        && x.Id == tokenId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceVerifierToken?> GetByHashAsync(
        string tokenHashSha256,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tokenHashSha256))
        {
            return null;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceVerifierTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.TokenHashSha256 == tokenHashSha256, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceVerifierToken> tokens = await db.WorkspaceVerifierTokens
                .AsNoTracking()
                .Where(x => x.ScopeLevel == VerifierTokenOwnerScope.Workspace && x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. tokens
                .OrderByDescending(static x => x.CreatedAtUtc)
                .ThenBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask TouchLastUsedAsync(
        Guid tokenId,
        DateTimeOffset lastUsedAtUtc,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.WorkspaceVerifierTokens
                .Where(x => x.Id == tokenId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(static x => x.LastUsedAtUtc, lastUsedAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokeAsync(
        Guid workspaceId,
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.WorkspaceVerifierTokens
                .Where(x => x.ScopeLevel == VerifierTokenOwnerScope.Workspace
                    && x.WorkspaceId == workspaceId
                    && x.Id == tokenId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            return deleted > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceVerifierToken?> RotateAsync(
        Guid workspaceId,
        Guid tokenId,
        string newTokenHashSha256,
        DateTimeOffset? newExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newTokenHashSha256);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceVerifierToken? existing = await db.WorkspaceVerifierTokens
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.ScopeLevel == VerifierTokenOwnerScope.Workspace
                        && x.WorkspaceId == workspaceId
                        && x.Id == tokenId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                return null;
            }

            existing.TokenHashSha256 = newTokenHashSha256;
            existing.ExpiresAtUtc = newExpiresAtUtc;
            existing.LastUsedAtUtc = null;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceVerifierTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.ScopeLevel == VerifierTokenOwnerScope.Root
                        && x.WorkspaceId == null
                        && x.Id == tokenId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceVerifierToken> tokens = await db.WorkspaceVerifierTokens
                .AsNoTracking()
                .Where(x => x.ScopeLevel == VerifierTokenOwnerScope.Root && x.WorkspaceId == null)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. tokens
                .OrderByDescending(static x => x.CreatedAtUtc)
                .ThenBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokeRootAsync(
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.WorkspaceVerifierTokens
                .Where(x => x.ScopeLevel == VerifierTokenOwnerScope.Root
                    && x.WorkspaceId == null
                    && x.Id == tokenId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            return deleted > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceVerifierToken?> RotateRootAsync(
        Guid tokenId,
        string newTokenHashSha256,
        DateTimeOffset? newExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newTokenHashSha256);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceVerifierToken? existing = await db.WorkspaceVerifierTokens
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.ScopeLevel == VerifierTokenOwnerScope.Root
                        && x.WorkspaceId == null
                        && x.Id == tokenId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                return null;
            }

            existing.TokenHashSha256 = newTokenHashSha256;
            existing.ExpiresAtUtc = newExpiresAtUtc;
            existing.LastUsedAtUtc = null;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }
}
