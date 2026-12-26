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
using StreamActions.Core.Plugins;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IPluginRepositoryStore"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DatabasePluginRepositoryStore"/> class.
/// </remarks>
/// <param name="dbContextFactory">The database context factory.</param>
/// <param name="timeProvider">Optional time provider used for UTC timestamps.</param>
public sealed class DatabasePluginRepositoryStore(
    IDbContextFactory<StreamActionsDbContext> dbContextFactory,
    TimeProvider? timeProvider = null) : IPluginRepositoryStore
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
    public async ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<PluginRepositoryEntity> entities = await db.PluginRepositories
                .OrderBy(static x => x.RepositoryId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. entities.Select(static e => new PluginRepositorySource(
                    e.RepositoryId,
                    e.Name,
                    e.IndexUrl,
                    e.IsEnabled,
                    e.IsBuiltIn,
                    e.LastETag,
                    e.LastFetchedAtUtc)),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask AddOrUpdateRepositoryAsync(PluginRepositorySource repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.IndexUrl);

        string normalizedId = NormalizeRepositoryId(repository.Id);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginRepositoryEntity? existing = await db.PluginRepositories
                .AsTracking()
                .FirstOrDefaultAsync(x => x.RepositoryId == normalizedId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                _ = db.PluginRepositories.Add(new PluginRepositoryEntity
                {
                    Id = Guid.CreateVersion7(),
                    RepositoryId = normalizedId,
                    Name = repository.Name.Trim(),
                    IndexUrl = repository.IndexUrl.Trim(),
                    IsEnabled = repository.IsEnabled,
                    IsBuiltIn = repository.IsBuiltIn,
                    LastETag = string.IsNullOrWhiteSpace(repository.ETag) ? null : repository.ETag.Trim(),
                    LastFetchedAtUtc = repository.LastFetchedAtUtc,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                });
            }
            else
            {
                existing.Name = repository.Name.Trim();
                existing.IndexUrl = repository.IndexUrl.Trim();
                existing.IsEnabled = repository.IsEnabled;
                existing.IsBuiltIn = repository.IsBuiltIn;
                if (!string.IsNullOrWhiteSpace(repository.ETag))
                {
                    existing.LastETag = repository.ETag.Trim();
                }

                if (repository.LastFetchedAtUtc.HasValue)
                {
                    existing.LastFetchedAtUtc = repository.LastFetchedAtUtc;
                }

                existing.UpdatedAtUtc = now;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpdateRepositoryFetchStateAsync(
        string repositoryId,
        string? eTag,
        DateTimeOffset? fetchedAtUtc,
        string? lastError,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryId);

        string normalizedId = NormalizeRepositoryId(repositoryId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginRepositoryEntity? existing = await db.PluginRepositories
                .AsTracking()
                .FirstOrDefaultAsync(x => x.RepositoryId == normalizedId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(eTag))
            {
                existing.LastETag = eTag.Trim();
            }

            if (fetchedAtUtc.HasValue)
            {
                existing.LastFetchedAtUtc = fetchedAtUtc.Value;
            }

            existing.LastError = string.IsNullOrWhiteSpace(lastError) ? null : Truncate(lastError.Trim(), 1024);
            existing.UpdatedAtUtc = now;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveRepositoryAsync(string repositoryId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryId);

        string normalizedId = NormalizeRepositoryId(repositoryId);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginRepositoryEntity? existing = await db.PluginRepositories
                .AsTracking()
                .FirstOrDefaultAsync(x => x.RepositoryId == normalizedId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            _ = db.PluginRepositories.Remove(existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<PluginTrustedKey>> GetTrustedKeysAsync(CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<PluginTrustedKeyEntity> entities = await db.PluginTrustedKeys
                .OrderBy(static x => x.PublisherId)
                .ThenBy(static x => x.KeyId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. entities.Select(static e => new PluginTrustedKey(
                    e.KeyId,
                    e.PublisherId,
                    e.Algorithm,
                    e.PublicKeyPem,
                    e.IsRevoked,
                    e.AddedAtUtc,
                    e.Notes)),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask AddOrUpdateTrustedKeyAsync(PluginTrustedKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.KeyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.PublisherId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Algorithm);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.PublicKeyPem);

        string trimmedKeyId = key.KeyId.Trim();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginTrustedKeyEntity? existing = await db.PluginTrustedKeys
                .AsTracking()
                .FirstOrDefaultAsync(x => x.KeyId == trimmedKeyId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                _ = db.PluginTrustedKeys.Add(new PluginTrustedKeyEntity
                {
                    Id = Guid.CreateVersion7(),
                    KeyId = trimmedKeyId,
                    PublisherId = key.PublisherId.Trim(),
                    Algorithm = key.Algorithm.Trim(),
                    PublicKeyPem = key.PublicKeyPem.Trim(),
                    IsRevoked = key.IsRevoked,
                    Notes = string.IsNullOrWhiteSpace(key.Notes) ? null : key.Notes.Trim(),
                    AddedAtUtc = key.AddedAtUtc ?? now,
                    UpdatedAtUtc = now,
                });
            }
            else
            {
                existing.PublisherId = key.PublisherId.Trim();
                existing.Algorithm = key.Algorithm.Trim();
                existing.PublicKeyPem = key.PublicKeyPem.Trim();
                existing.IsRevoked = key.IsRevoked;
                existing.Notes = string.IsNullOrWhiteSpace(key.Notes) ? null : key.Notes.Trim();
                existing.UpdatedAtUtc = now;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokeTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);

        string trimmedKeyId = keyId.Trim();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginTrustedKeyEntity? existing = await db.PluginTrustedKeys
                .AsTracking()
                .FirstOrDefaultAsync(x => x.KeyId == trimmedKeyId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            existing.IsRevoked = true;
            existing.UpdatedAtUtc = now;
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);

        string trimmedKeyId = keyId.Trim();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PluginTrustedKeyEntity? existing = await db.PluginTrustedKeys
                .AsTracking()
                .FirstOrDefaultAsync(x => x.KeyId == trimmedKeyId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            _ = db.PluginTrustedKeys.Remove(existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <summary>
    /// Normalizes a repository identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="repositoryId">The raw repository identifier.</param>
    /// <returns>The normalized repository identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Repository identifiers are canonically lowercase invariant.")]
    private static string NormalizeRepositoryId(string repositoryId) => repositoryId.Trim().ToLowerInvariant();

    /// <summary>
    /// Truncates a diagnostic string to <paramref name="maxLength"/> characters.
    /// </summary>
    /// <param name="value">The input string.</param>
    /// <param name="maxLength">The maximum permitted length.</param>
    /// <returns>The bounded string.</returns>
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
