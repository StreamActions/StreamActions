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
using System.Security.Cryptography;

namespace StreamActions.Core.Security;

/// <summary>
/// Specifies the mechanism protecting persisted ASP.NET Core Data Protection key-ring XML files at rest.
/// </summary>
public enum DataProtectionKeyProtectionMode
{
    /// <summary>
    /// Keys are protected using Windows DPAPI.
    /// </summary>
    WindowsDpapi,

    /// <summary>
    /// Keys are protected using AES-256-GCM with HKDF-SHA256 derived subkeys from a 256-bit local root key file.
    /// </summary>
    Aes256GcmRootKey,

    /// <summary>
    /// Keys are protected using a classical X.509 certificate via RSA <c>EncryptedXml</c> wrapping (legacy fallback).
    /// </summary>
    LegacyX509Certificate,

    /// <summary>
    /// Keys are stored unencrypted on disk.
    /// </summary>
    Unprotected,
}

/// <summary>
/// Mutable configuration describing the active Data Protection key-ring protection mode and cryptographic posture advisories.
/// </summary>
public sealed class CryptoPostureOptions
{
    /// <summary>
    /// Gets or sets the active key-ring protection mechanism.
    /// </summary>
    public DataProtectionKeyProtectionMode KeyRingProtectionMode { get; set; } = DataProtectionKeyProtectionMode.Unprotected;

    /// <summary>
    /// Gets or sets the authenticated encryption algorithm used for Data Protection payloads.
    /// </summary>
    public string DataProtectionPayloadAlgorithm { get; set; } = "AES-256-CBC + HMAC-SHA256";

    /// <summary>
    /// Gets additional cryptographic posture warnings recorded during host startup configuration.
    /// </summary>
    [SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Mutable warning list populated during host startup Data Protection configuration.")]
    public List<string> AdditionalWarnings { get; } = [];

    /// <summary>
    /// Gets or sets an optional delegate returning the live SHA-256 fingerprint of the active Data Protection root key.
    /// </summary>
    public Func<string?>? RootKeyFingerprintProvider { get; set; }
}

/// <summary>
/// Provides runtime detection of native OS post-quantum cryptographic algorithm availability.
/// </summary>
public interface IPqcRuntimeCapabilities
{
    /// <summary>
    /// Gets a value indicating whether ML-KEM is supported on the current runtime and OS.
    /// </summary>
    bool MlKemSupported { get; }

    /// <summary>
    /// Gets a value indicating whether ML-DSA is supported on the current runtime and OS.
    /// </summary>
    bool MlDsaSupported { get; }

    /// <summary>
    /// Gets a value indicating whether Composite ML-DSA is supported on the current runtime and OS.
    /// </summary>
    bool CompositeMlDsaSupported { get; }

    /// <summary>
    /// Gets a value indicating whether SLH-DSA is supported on the current runtime and OS.
    /// </summary>
    bool SlhDsaSupported { get; }
}

/// <summary>
/// Default <see cref="IPqcRuntimeCapabilities"/> implementation querying .NET runtime cryptographic primitives.
/// </summary>
public sealed class RuntimePqcCapabilities : IPqcRuntimeCapabilities
{
    /// <inheritdoc />
    public bool MlKemSupported => MLKem.IsSupported;

    /// <inheritdoc />
    public bool MlDsaSupported => MLDsa.IsSupported;

    /// <inheritdoc />
    public bool CompositeMlDsaSupported =>
#pragma warning disable SYSLIB5006
            CompositeMLDsa.IsSupported;
#pragma warning restore SYSLIB5006


    /// <inheritdoc />
    public bool SlhDsaSupported =>
#pragma warning disable SYSLIB5006
            SlhDsa.IsSupported;
#pragma warning restore SYSLIB5006

}

/// <summary>
/// Snapshot of host post-quantum cryptographic readiness, Data Protection configuration, and active advisories.
/// </summary>
/// <param name="MlKemSupported">Whether ML-KEM is natively supported on the current runtime and OS.</param>
/// <param name="MlDsaSupported">Whether ML-DSA is natively supported on the current runtime and OS.</param>
/// <param name="CompositeMlDsaSupported">Whether Composite ML-DSA is natively supported on the current runtime and OS.</param>
/// <param name="SlhDsaSupported">Whether SLH-DSA is natively supported on the current runtime and OS.</param>
/// <param name="KeyRingProtectionMode">The active Data Protection key-ring protection mechanism.</param>
/// <param name="DataProtectionPayloadAlgorithm">The Data Protection payload cipher suite.</param>
/// <param name="RuntimeDescription">The .NET runtime framework description.</param>
/// <param name="OsDescription">The host operating system description.</param>
/// <param name="Warnings">Actionable warnings or deprecation advisories for operators.</param>
/// <param name="RootKeyFingerprint">The 64-character lowercase SHA-256 hex fingerprint of the active Data Protection root key, or <see langword="null"/> when no root key is used.</param>
public sealed record CryptoPostureReport(
    bool MlKemSupported,
    bool MlDsaSupported,
    bool CompositeMlDsaSupported,
    bool SlhDsaSupported,
    DataProtectionKeyProtectionMode KeyRingProtectionMode,
    string DataProtectionPayloadAlgorithm,
    string RuntimeDescription,
    string OsDescription,
    IReadOnlyList<string> Warnings,
    string? RootKeyFingerprint = null)
{
    /// <summary>
    /// Gets a value indicating whether native ML-KEM and ML-DSA primitives are both supported on the current runtime and OS.
    /// </summary>
    public bool IsNativePqcReady => this.MlKemSupported && this.MlDsaSupported;
}
