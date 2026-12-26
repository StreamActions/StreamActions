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

namespace StreamActions.Core.Plugins;

/// <summary>
/// Persists configured remote plugin repositories and trusted publisher public signing keys.
/// </summary>
public interface IPluginRepositoryStore
{
    /// <summary>
    /// Lists all configured plugin repository sources ordered deterministically.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The configured <see cref="PluginRepositorySource"/> entries.</returns>
    ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds or updates a configured plugin repository source.
    /// </summary>
    /// <param name="repository">The repository source configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask AddOrUpdateRepositoryAsync(
        PluginRepositorySource repository,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the HTTP <c>ETag</c>, fetch timestamp, and error state for a configured plugin repository.
    /// </summary>
    /// <param name="repositoryId">The unique repository identifier.</param>
    /// <param name="eTag">The latest HTTP <c>ETag</c>, or <see langword="null"/> to preserve the existing value.</param>
    /// <param name="fetchedAtUtc">The UTC timestamp of a successful fetch, or <see langword="null"/> to preserve the existing timestamp.</param>
    /// <param name="lastError">The error diagnostic from the last failed fetch, or <see langword="null"/> to clear errors.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpdateRepositoryFetchStateAsync(
        string repositoryId,
        string? eTag,
        DateTimeOffset? fetchedAtUtc,
        string? lastError,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a configured plugin repository source by identifier.
    /// </summary>
    /// <param name="repositoryId">The unique repository identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if removed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RemoveRepositoryAsync(
        string repositoryId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all registered trusted publisher public signing keys.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The registered <see cref="PluginTrustedKey"/> entries.</returns>
    ValueTask<IReadOnlyList<PluginTrustedKey>> GetTrustedKeysAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers or updates a trusted publisher signing key.
    /// </summary>
    /// <param name="key">The trusted publisher key entry.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask AddOrUpdateTrustedKeyAsync(
        PluginTrustedKey key,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a trusted publisher key as revoked without removing its historical record.
    /// </summary>
    /// <param name="keyId">The key identifier to revoke.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the key existed and was revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokeTrustedKeyAsync(
        string keyId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a trusted publisher key by identifier.
    /// </summary>
    /// <param name="keyId">The key identifier to remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if removed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RemoveTrustedKeyAsync(
        string keyId,
        CancellationToken cancellationToken = default);
}
