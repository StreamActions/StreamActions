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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Manages trusted plugin repositories, trusted publisher signing keys, catalog browsing,
/// and verified staging of external <c>.saplugin</c> package installations, updates, and removals.
/// </summary>
public interface IPluginRepositoryManager
{
    /// <summary>
    /// Gets a value indicating whether one or more staged plugin operations require a host restart to take effect.
    /// </summary>
    bool HasPendingRestart { get; }

    /// <summary>
    /// Lists all configured plugin repository sources.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The configured <see cref="PluginRepositorySource"/> entries.</returns>
    ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds or updates a trusted plugin repository source.
    /// </summary>
    /// <param name="repository">The repository source configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask AddOrUpdateRepositoryAsync(
        PluginRepositorySource repository,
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
    /// Lists all registered trusted publisher signing keys.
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

    /// <summary>
    /// Fetches and aggregates catalog indexes from all enabled plugin repositories.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The fetched <see cref="PluginRepositoryIndex"/> documents.</returns>
    ValueTask<IReadOnlyList<PluginRepositoryIndex>> FetchCatalogAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads, verifies, and stages a plugin package from a configured repository for installation or update on next restart.
    /// </summary>
    /// <param name="repositoryId">The source repository identifier.</param>
    /// <param name="pluginId">The plugin identifier to install or update.</param>
    /// <param name="version">The optional specific version to stage (defaults to latest compatible).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="PluginArchiveVerificationResult"/> detailing verification and staging status.</returns>
    ValueTask<PluginArchiveVerificationResult> StageInstallFromRepositoryAsync(
        string repositoryId,
        string pluginId,
        string? version = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates, verifies, and stages a manually uploaded <c>.saplugin</c> archive stream for installation or update on next restart.
    /// </summary>
    /// <param name="archiveStream">The readable <c>.saplugin</c> package stream.</param>
    /// <param name="signatureEnvelope">The optional detached <see cref="PluginSignatureEnvelope"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="PluginArchiveVerificationResult"/> detailing verification and staging status.</returns>
    ValueTask<PluginArchiveVerificationResult> StageManualUploadAsync(
        Stream archiveStream,
        PluginSignatureEnvelope? signatureEnvelope = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stages an installed external plugin for removal on next host restart.
    /// </summary>
    /// <param name="pluginId">The plugin identifier to uninstall.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if staged for removal; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> StageUninstallAsync(
        string pluginId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all installed plugins alongside any pending staged operations.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The combined list of <see cref="InstalledPluginInfo"/> records.</returns>
    ValueTask<IReadOnlyList<InstalledPluginInfo>> GetInstalledPluginsAsync(
        CancellationToken cancellationToken = default);
}
