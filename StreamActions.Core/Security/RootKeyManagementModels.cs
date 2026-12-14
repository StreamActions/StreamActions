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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Security;

/// <summary>
/// Represents the result of exporting a passphrase-protected <c>.sarootkey</c> backup bundle for a DPAPI-protected Data Protection root key.
/// </summary>
/// <param name="BundleBytes">The serialized UTF-8 <c>.sarootkey</c> encrypted backup bundle bytes.</param>
/// <param name="RootKeyFingerprint">The 64-character lowercase SHA-256 hex fingerprint of the backed-up root key.</param>
/// <param name="ExportedAtUtc">The UTC timestamp when the backup bundle was generated.</param>
[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Transfer record carrying serialized .sarootkey backup payload bytes.")]
public sealed record RootKeyBackupResult(
    byte[] BundleBytes,
    string RootKeyFingerprint,
    DateTimeOffset ExportedAtUtc);

/// <summary>
/// Represents the outcome of restoring a Data Protection root key from a <c>.sarootkey</c> backup bundle.
/// </summary>
/// <param name="RootKeyFingerprint">The 64-character lowercase SHA-256 hex fingerprint of the restored root key.</param>
/// <param name="RequiresRestart">Whether the daemon should be restarted so in-memory Data Protection key-ring caches reload with the restored root key.</param>
public sealed record RootKeyRestoreResult(
    string RootKeyFingerprint,
    bool RequiresRestart);

/// <summary>
/// Represents the outcome of an explicit, zero-downtime Data Protection root key rotation.
/// </summary>
/// <param name="PreviousFingerprint">The 64-character lowercase SHA-256 hex fingerprint of the retired root key.</param>
/// <param name="NewFingerprint">The 64-character lowercase SHA-256 hex fingerprint of the newly active root key.</param>
/// <param name="ReEncryptedKeyCount">The number of persisted key-ring XML files atomically re-encrypted with the new root key.</param>
/// <param name="RotatedAtUtc">The UTC timestamp when the rotation completed.</param>
public sealed record RootKeyRotationResult(
    string PreviousFingerprint,
    string NewFingerprint,
    int ReEncryptedKeyCount,
    DateTimeOffset RotatedAtUtc);
