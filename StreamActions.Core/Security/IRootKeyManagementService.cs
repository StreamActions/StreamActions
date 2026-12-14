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

namespace StreamActions.Core.Security;

/// <summary>
/// Provides Data Protection root key backup (<c>.sarootkey</c>), cross-host restore, and explicit zero-downtime rotation operations.
/// </summary>
public interface IRootKeyManagementService
{
    /// <summary>
    /// Gets a value indicating whether root key backup (<c>.sarootkey</c>) is permitted in the active protection mode.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returns <see langword="true"/> only when Windows DPAPI root key wrapping is active, because portable root keys are already stored directly in the configuration directory.
    /// </para>
    /// </remarks>
    bool CanBackupRootKey { get; }

    /// <summary>
    /// Gets a value indicating whether restoring a root key from a <c>.sarootkey</c> backup bundle is supported in the active protection mode.
    /// </summary>
    bool CanRestoreRootKey { get; }

    /// <summary>
    /// Gets a value indicating whether rotating the active root key and re-encrypting the persisted key ring is supported in the active protection mode.
    /// </summary>
    bool CanRotateRootKey { get; }

    /// <summary>
    /// Exports the active Windows DPAPI-protected Data Protection root key into a passphrase-encrypted <c>.sarootkey</c> bundle.
    /// </summary>
    /// <param name="passphrase">The encryption passphrase (at least 12 characters).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The encrypted <c>.sarootkey</c> backup bundle and root key metadata.</returns>
    Task<RootKeyBackupResult> BackupRootKeyAsync(
        string passphrase,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Decrypts a passphrase-protected <c>.sarootkey</c> backup bundle and installs the restored 256-bit root key into the active root key store.
    /// </summary>
    /// <param name="bundleBytes">The raw <c>.sarootkey</c> bundle bytes.</param>
    /// <param name="passphrase">The passphrase used when creating the backup bundle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The restored root key fingerprint and restart guidance.</returns>
    Task<RootKeyRestoreResult> RestoreRootKeyAsync(
        ReadOnlyMemory<byte> bundleBytes,
        string passphrase,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates a fresh 256-bit root key, atomically replaces the active root key, and re-encrypts all persisted Data Protection key-ring XML files with zero downtime.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The rotation summary including previous and new root key fingerprints.</returns>
    Task<RootKeyRotationResult> RotateRootKeyAsync(CancellationToken cancellationToken = default);
}
