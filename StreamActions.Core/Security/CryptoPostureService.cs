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

using System.Runtime.InteropServices;

namespace StreamActions.Core.Security;

/// <summary>
/// Evaluates runtime post-quantum algorithm support and Data Protection key-ring security posture.
/// </summary>
public sealed class CryptoPostureService : ICryptoPostureService
{
    /// <summary>
    /// Default Data Protection payload encryption and validation suite.
    /// </summary>
    private const string _defaultPayloadAlgorithm = "AES-256-CBC + HMAC-SHA256";

    /// <summary>
    /// Runtime PQC primitive capability probe.
    /// </summary>
    private readonly IPqcRuntimeCapabilities _capabilities;

    /// <summary>
    /// Configured Data Protection posture options.
    /// </summary>
    private readonly CryptoPostureOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="CryptoPostureService"/> class.
    /// </summary>
    /// <param name="capabilities">The PQC runtime capability probe.</param>
    /// <param name="options">The configured cryptographic posture options.</param>
    public CryptoPostureService(
        IPqcRuntimeCapabilities capabilities,
        CryptoPostureOptions options)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(options);

        this._capabilities = capabilities;
        this._options = options;
    }

    /// <inheritdoc />
    public CryptoPostureReport GetPosture()
    {
        bool mlKemSupported = this._capabilities.MlKemSupported;
        bool mlDsaSupported = this._capabilities.MlDsaSupported;
        bool compositeMlDsaSupported = this._capabilities.CompositeMlDsaSupported;
        bool slhDsaSupported = this._capabilities.SlhDsaSupported;

        List<string> warnings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        if (!mlKemSupported || !mlDsaSupported)
        {
            AddWarning(
                warnings,
                seen,
                "Native OS post-quantum primitives (ML-KEM / ML-DSA) are unavailable on this runtime or OS; automatic classical fallback is active.");
        }

        if (this._options.KeyRingProtectionMode == DataProtectionKeyProtectionMode.LegacyX509Certificate)
        {
            AddWarning(
                warnings,
                seen,
                "Data Protection key ring uses legacy X.509 certificate wrapping (classical RSA EncryptedXml), which is deprecated under NIST IR 8547. Migrate to Bootstrap:DataProtection:RootKeyPath (AES-256-GCM) or Windows DPAPI.");
        }
        else if (this._options.KeyRingProtectionMode == DataProtectionKeyProtectionMode.Unprotected)
        {
            AddWarning(
                warnings,
                seen,
                "Data Protection key ring is currently unprotected at rest. Configure Windows DPAPI or an AES-256-GCM root key.");
        }

        foreach (string additionalWarning in this._options.AdditionalWarnings)
        {
            if (!string.IsNullOrWhiteSpace(additionalWarning))
            {
                AddWarning(warnings, seen, additionalWarning.Trim());
            }
        }

        string payloadAlgorithm = string.IsNullOrWhiteSpace(this._options.DataProtectionPayloadAlgorithm)
            ? _defaultPayloadAlgorithm
            : this._options.DataProtectionPayloadAlgorithm;

        string? rootKeyFingerprint = null;
        if (this._options.KeyRingProtectionMode is DataProtectionKeyProtectionMode.Aes256GcmRootKey
            or DataProtectionKeyProtectionMode.WindowsDpapi)
        {
            string? provided = this._options.RootKeyFingerprintProvider?.Invoke();
            if (!string.IsNullOrWhiteSpace(provided))
            {
                rootKeyFingerprint = provided.Trim();
            }
        }

        return new CryptoPostureReport(
            mlKemSupported,
            mlDsaSupported,
            compositeMlDsaSupported,
            slhDsaSupported,
            this._options.KeyRingProtectionMode,
            payloadAlgorithm,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            warnings,
            rootKeyFingerprint);
    }

    /// <summary>
    /// Adds a warning message if it has not already been recorded.
    /// </summary>
    /// <param name="warnings">The destination list of warnings.</param>
    /// <param name="seen">The deduplication set of warning strings.</param>
    /// <param name="message">The warning message to add.</param>
    private static void AddWarning(List<string> warnings, HashSet<string> seen, string message)
    {
        if (seen.Add(message))
        {
            warnings.Add(message);
        }
    }
}
