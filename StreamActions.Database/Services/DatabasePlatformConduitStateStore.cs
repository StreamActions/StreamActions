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
using StreamActions.Database.Security;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Cross-provider Entity Framework Core implementation of <see cref="IPlatformConduitStateStore"/> with Data Protection encryption for webhook secrets.
/// </summary>
public sealed class DatabasePlatformConduitStateStore : IPlatformConduitStateStore
{
    /// <summary>
    /// Database context factory used to create short-lived per-operation contexts.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Secret protection service used to encrypt and decrypt conduit webhook signing secrets at rest.
    /// </summary>
    private readonly SecretProtectionService _secretProtection;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabasePlatformConduitStateStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="secretProtection">The secret protection service.</param>
    public DatabasePlatformConduitStateStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        SecretProtectionService secretProtection)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(secretProtection);

        this._dbContextFactory = dbContextFactory;
        this._secretProtection = secretProtection;
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformConduitState?> GetAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PlatformConduitStateEntity? entity = await db.PlatformConduitStates
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey,
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : this.ToModel(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformConduitState?> GetByConduitIdAsync(
        string platformId,
        string conduitId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conduitId);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedConduitId = conduitId.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PlatformConduitStateEntity? entity = await db.PlatformConduitStates
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.PlatformId == normalizedPlatformId && x.ConduitId == normalizedConduitId,
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : this.ToModel(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<PlatformConduitState>> GetAllForPlatformAsync(
        string platformId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<PlatformConduitStateEntity> entities = await db.PlatformConduitStates
                .AsNoTracking()
                .Where(x => x.PlatformId == normalizedPlatformId)
                .OrderBy(static x => x.ScopeKey)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<PlatformConduitState> results = new(entities.Count);
            foreach (PlatformConduitStateEntity entity in entities)
            {
                results.Add(this.ToModel(entity));
            }

            return results;
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpsertAsync(
        PlatformConduitState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(state.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(state.ScopeKey);

        string normalizedPlatformId = NormalizePlatformId(state.PlatformId);
        string normalizedScopeKey = state.ScopeKey.Trim();
        string? normalizedConduitId = string.IsNullOrWhiteSpace(state.ConduitId) ? null : state.ConduitId.Trim();
        string? protectedSecret = string.IsNullOrWhiteSpace(state.WebhookSecret)
            ? null
            : this._secretProtection.ProtectPlatformWebhookSecret(
                normalizedPlatformId,
                normalizedScopeKey,
                state.WebhookSecret);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.PlatformConduitStates
                .Where(x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.ConduitId, normalizedConduitId)
                    .SetProperty(static x => x.DesiredShardCount, state.DesiredShardCount)
                    .SetProperty(static x => x.ActiveShardCount, state.ActiveShardCount)
                    .SetProperty(static x => x.PreferredTransportKind, state.PreferredTransportKind)
                    .SetProperty(static x => x.ProtectedWebhookSecret, protectedSecret)
                    .SetProperty(static x => x.ScaleDownCandidateSinceUtc, state.ScaleDownCandidateSinceUtc)
                    .SetProperty(static x => x.UpdatedAtUtc, state.UpdatedAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated > 0)
            {
                return;
            }

            _ = db.PlatformConduitStates.Add(new PlatformConduitStateEntity
            {
                PlatformId = normalizedPlatformId,
                ScopeKey = normalizedScopeKey,
                ConduitId = normalizedConduitId,
                DesiredShardCount = state.DesiredShardCount,
                ActiveShardCount = state.ActiveShardCount,
                PreferredTransportKind = state.PreferredTransportKind,
                ProtectedWebhookSecret = protectedSecret,
                ScaleDownCandidateSinceUtc = state.ScaleDownCandidateSinceUtc,
                CreatedAtUtc = state.CreatedAtUtc,
                UpdatedAtUtc = state.UpdatedAtUtc,
            });

            try
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                _ = await db.PlatformConduitStates
                    .Where(x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(static x => x.ConduitId, normalizedConduitId)
                        .SetProperty(static x => x.DesiredShardCount, state.DesiredShardCount)
                        .SetProperty(static x => x.ActiveShardCount, state.ActiveShardCount)
                        .SetProperty(static x => x.PreferredTransportKind, state.PreferredTransportKind)
                        .SetProperty(static x => x.ProtectedWebhookSecret, protectedSecret)
                        .SetProperty(static x => x.ScaleDownCandidateSinceUtc, state.ScaleDownCandidateSinceUtc)
                        .SetProperty(static x => x.UpdatedAtUtc, state.UpdatedAtUtc),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DeleteAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.PlatformConduitStates
                .Where(x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Normalizes a platform identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Maps <paramref name="entity"/> to a <see cref="PlatformConduitState"/> record with <see cref="PlatformConduitStateEntity.ProtectedWebhookSecret"/> unprotected.
    /// </summary>
    /// <param name="entity">The persisted entity loaded from the database.</param>
    /// <returns>A <see cref="PlatformConduitState"/> containing the unprotected webhook secret, or <see langword="null"/> if unset or undecryptable.</returns>
    private PlatformConduitState ToModel(PlatformConduitStateEntity entity)
    {
        string? plaintextSecret = null;
        if (!string.IsNullOrWhiteSpace(entity.ProtectedWebhookSecret))
        {
            (bool success, string? unprotected, CredentialStatus _) = this._secretProtection
                .TryUnprotectPlatformWebhookSecret(
                    entity.PlatformId,
                    entity.ScopeKey,
                    entity.ProtectedWebhookSecret);
            plaintextSecret = success ? unprotected : null;
        }

        return new PlatformConduitState(
            entity.PlatformId,
            entity.ScopeKey,
            entity.ConduitId,
            entity.DesiredShardCount,
            entity.ActiveShardCount,
            entity.PreferredTransportKind,
            plaintextSecret,
            entity.ScaleDownCandidateSinceUtc,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);
    }
}
