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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Represents a single cryptographic signature entry inside a <see cref="PluginSignatureEnvelope"/>.
/// </summary>
/// <param name="KeyId">The deterministic identifier of the signing key.</param>
/// <param name="Algorithm">The canonical algorithm name from <see cref="PluginSignatureAlgorithms"/>.</param>
/// <param name="Signature">The Base64-encoded signature bytes over the canonical signing payload.</param>
public sealed record PluginSignatureEntry(
    string KeyId,
    string Algorithm,
    string Signature);

/// <summary>
/// Represents a versioned multi-signature envelope attesting a <c>.saplugin</c> archive and its metadata.
/// </summary>
/// <param name="PluginId">The plugin slug identifier covered by the signature.</param>
/// <param name="Version">The plugin semantic version covered by the signature.</param>
/// <param name="Sha256">The 64-character lowercase hexadecimal SHA-256 digest of the <c>.saplugin</c> archive.</param>
/// <param name="SignedAtUtc">The UTC timestamp when the envelope was signed.</param>
/// <param name="Signatures">The collection of co-signed signature entries (for example, post-quantum and classical fallback).</param>
/// <param name="CatalogUrl">The optional repository catalog URL associated with this release.</param>
/// <param name="SchemaVersion">The envelope schema version (currently <see cref="CurrentSchemaVersion"/>).</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "CatalogUrl is signed verbatim as a nullable string in the canonical signature payload.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "CatalogUrl is signed verbatim as a nullable string in the canonical signature payload.")]
public sealed record PluginSignatureEnvelope(
    string PluginId,
    string Version,
    string Sha256,
    DateTimeOffset SignedAtUtc,
    IReadOnlyList<PluginSignatureEntry> Signatures,
    string? CatalogUrl = null,
    int SchemaVersion = PluginSignatureEnvelope.CurrentSchemaVersion)
{
    /// <summary>
    /// Current supported schema version for plugin signature envelopes.
    /// </summary>
    public const int CurrentSchemaVersion = 2;
}

/// <summary>
/// Represents a trusted publisher public key used to verify signed plugin packages.
/// </summary>
/// <param name="KeyId">The deterministic SHA-256 identifier of the SPKI public key.</param>
/// <param name="PublisherId">The publisher identifier owning this key.</param>
/// <param name="Algorithm">The canonical algorithm name from <see cref="PluginSignatureAlgorithms"/>.</param>
/// <param name="PublicKeyPem">The SubjectPublicKeyInfo PEM-encoded public key.</param>
/// <param name="IsRevoked">Whether this key has been explicitly revoked.</param>
/// <param name="AddedAtUtc">The optional UTC timestamp when the key was registered.</param>
/// <param name="Notes">Optional operator notes describing key provenance or rotation status.</param>
public sealed record PluginTrustedKey(
    string KeyId,
    string PublisherId,
    string Algorithm,
    string PublicKeyPem,
    bool IsRevoked = false,
    DateTimeOffset? AddedAtUtc = null,
    string? Notes = null);

/// <summary>
/// Represents the outcome of verifying a <see cref="PluginSignatureEnvelope"/> against trusted publisher keys.
/// </summary>
/// <param name="IsValid"><see langword="true"/> if an active trusted signature verified successfully under policy; otherwise, <see langword="false"/>.</param>
/// <param name="UsedClassicalFallback"><see langword="true"/> if verification succeeded via a classical fallback signature rather than PQC/hybrid; otherwise, <see langword="false"/>.</param>
/// <param name="VerifiedKeyId">The identifier of the trusted key that verified the envelope, when <see cref="IsValid"/> is <see langword="true"/>.</param>
/// <param name="VerifiedAlgorithm">The algorithm of the signature entry that verified the envelope, when <see cref="IsValid"/> is <see langword="true"/>.</param>
/// <param name="FailureReason">The diagnostic reason when verification failed.</param>
/// <param name="WarningMessage">An optional advisory warning when classical fallback was used.</param>
public sealed record PluginSignatureVerificationResult(
    bool IsValid,
    bool UsedClassicalFallback,
    string? VerifiedKeyId = null,
    string? VerifiedAlgorithm = null,
    string? FailureReason = null,
    string? WarningMessage = null);

/// <summary>
/// Represents the combined structural, manifest, and signature verification outcome for a <c>.saplugin</c> archive.
/// </summary>
/// <param name="IsValid"><see langword="true"/> if archive validation and signature policy checks succeeded; otherwise, <see langword="false"/>.</param>
/// <param name="Manifest">The parsed <see cref="PluginPackageManifest"/> when <c>plugin.json</c> was readable.</param>
/// <param name="Sha256">The computed lowercase hexadecimal SHA-256 digest of the archive stream.</param>
/// <param name="IsUnsigned"><see langword="true"/> if no signature envelope was supplied for verification.</param>
/// <param name="SignatureResult">The detailed signature verification result when a signature envelope was evaluated.</param>
/// <param name="FailureReason">The diagnostic reason when validation or verification failed.</param>
/// <param name="WarningMessage">An optional advisory warning (for example, unsigned local override or classical fallback).</param>
public sealed record PluginArchiveVerificationResult(
    bool IsValid,
    PluginPackageManifest? Manifest = null,
    string? Sha256 = null,
    bool IsUnsigned = false,
    PluginSignatureVerificationResult? SignatureResult = null,
    string? FailureReason = null,
    string? WarningMessage = null);
