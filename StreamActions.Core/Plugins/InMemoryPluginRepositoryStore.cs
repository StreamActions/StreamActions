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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Thread-safe default in-memory <see cref="IPluginRepositoryStore"/> used when no database store is registered.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InMemoryPluginRepositoryStore"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider used for UTC timestamps.</param>
public sealed class InMemoryPluginRepositoryStore(TimeProvider? timeProvider = null) : IPluginRepositoryStore
{
    /// <summary>
    /// Time provider used for UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Configured plugin repository sources keyed by normalized repository identifier.
    /// </summary>
    private readonly ConcurrentDictionary<string, StoredRepository> _repositories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Registered trusted publisher public keys keyed by trimmed key identifier.
    /// </summary>
    private readonly ConcurrentDictionary<string, PluginTrustedKey> _trustedKeys = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<PluginRepositorySource> result =
        [
            .. this._repositories.Values
                .Select(static r => r.Source)
                .OrderBy(static r => r.Id, StringComparer.OrdinalIgnoreCase),
        ];

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Repository identifiers are canonically lowercase invariant.")]
    public ValueTask AddOrUpdateRepositoryAsync(PluginRepositorySource repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.IndexUrl);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedId = repository.Id.Trim().ToLowerInvariant();
        PluginRepositorySource normalized = repository with
        {
            Id = normalizedId,
            Name = repository.Name.Trim(),
            IndexUrl = repository.IndexUrl.Trim(),
            ETag = string.IsNullOrWhiteSpace(repository.ETag) ? null : repository.ETag.Trim(),
        };

        _ = this._repositories.AddOrUpdate(
            normalizedId,
            static (_, state) => new StoredRepository(state, LastError: null),
            static (_, existing, state) => new StoredRepository(
                state with
                {
                    ETag = state.ETag ?? existing.Source.ETag,
                    LastFetchedAtUtc = state.LastFetchedAtUtc ?? existing.Source.LastFetchedAtUtc,
                },
                existing.LastError),
            normalized);

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Repository identifiers are canonically lowercase invariant.")]
    public ValueTask UpdateRepositoryFetchStateAsync(
        string repositoryId,
        string? eTag,
        DateTimeOffset? fetchedAtUtc,
        string? lastError,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedId = repositoryId.Trim().ToLowerInvariant();
        if (this._repositories.TryGetValue(normalizedId, out StoredRepository? existing))
        {
            PluginRepositorySource updatedSource = existing.Source with
            {
                ETag = string.IsNullOrWhiteSpace(eTag) ? existing.Source.ETag : eTag.Trim(),
                LastFetchedAtUtc = fetchedAtUtc ?? existing.Source.LastFetchedAtUtc,
            };

            string? normalizedError = string.IsNullOrWhiteSpace(lastError) ? null : lastError.Trim();
            this._repositories[normalizedId] = new StoredRepository(updatedSource, normalizedError);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Repository identifiers are canonically lowercase invariant.")]
    public ValueTask<bool> RemoveRepositoryAsync(string repositoryId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedId = repositoryId.Trim().ToLowerInvariant();
        return ValueTask.FromResult(this._repositories.TryRemove(normalizedId, out _));
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PluginTrustedKey>> GetTrustedKeysAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<PluginTrustedKey> result =
        [
            .. this._trustedKeys.Values
                .OrderBy(static k => k.PublisherId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static k => k.KeyId, StringComparer.Ordinal),
        ];

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc/>
    public ValueTask AddOrUpdateTrustedKeyAsync(PluginTrustedKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.KeyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.PublisherId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Algorithm);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.PublicKeyPem);
        cancellationToken.ThrowIfCancellationRequested();

        string trimmedKeyId = key.KeyId.Trim();
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        PluginTrustedKey normalized = key with
        {
            KeyId = trimmedKeyId,
            PublisherId = key.PublisherId.Trim(),
            Algorithm = key.Algorithm.Trim(),
            PublicKeyPem = key.PublicKeyPem.Trim(),
            AddedAtUtc = key.AddedAtUtc ?? now,
            Notes = string.IsNullOrWhiteSpace(key.Notes) ? null : key.Notes.Trim(),
        };

        this._trustedKeys[trimmedKeyId] = normalized;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<bool> RevokeTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        cancellationToken.ThrowIfCancellationRequested();

        string trimmedKeyId = keyId.Trim();
        if (!this._trustedKeys.TryGetValue(trimmedKeyId, out PluginTrustedKey? existing))
        {
            return ValueTask.FromResult(false);
        }

        this._trustedKeys[trimmedKeyId] = existing with { IsRevoked = true };
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc/>
    public ValueTask<bool> RemoveTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        cancellationToken.ThrowIfCancellationRequested();

        return ValueTask.FromResult(this._trustedKeys.TryRemove(keyId.Trim(), out _));
    }

    /// <summary>
    /// Internal repository entry tracking both <see cref="PluginRepositorySource"/> and the latest fetch error.
    /// </summary>
    /// <param name="Source">The public repository source descriptor.</param>
    /// <param name="LastError">The optional latest fetch error diagnostic.</param>
    private sealed record StoredRepository(PluginRepositorySource Source, string? LastError);
}
