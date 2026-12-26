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

using StreamActions.Core.Security;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Represents a newly generated asymmetric key pair for plugin package signing.
/// </summary>
/// <param name="KeyId">The deterministic 64-character lowercase SHA-256 hex identifier of the SPKI public key.</param>
/// <param name="Algorithm">The canonical algorithm name from <see cref="PluginSignatureAlgorithms"/>.</param>
/// <param name="PublicKeyPem">The SubjectPublicKeyInfo PEM-encoded public key.</param>
/// <param name="PrivateKeyPem">The PKCS#8 PEM-encoded private key.</param>
public sealed record PluginSigningKeyPair(
    string KeyId,
    string Algorithm,
    string PublicKeyPem,
    string PrivateKeyPem);

/// <summary>
/// Represents a private signing key credential passed to <see cref="PluginSignatureService.CreateSignedEnvelope"/>.
/// </summary>
/// <param name="KeyId">The deterministic identifier of the signing key.</param>
/// <param name="Algorithm">The canonical algorithm name from <see cref="PluginSignatureAlgorithms"/>.</param>
/// <param name="PrivateKeyPem">The PKCS#8 PEM-encoded private key.</param>
public sealed record PluginSigningCredential(
    string KeyId,
    string Algorithm,
    string PrivateKeyPem);

/// <summary>
/// Represents metadata and SPKI public key PEM inspected from a signing key PEM.
/// </summary>
/// <param name="KeyId">The deterministic 64-character lowercase SHA-256 hex identifier of the SPKI public key.</param>
/// <param name="Algorithm">The canonical algorithm name from <see cref="PluginSignatureAlgorithms"/>.</param>
/// <param name="PublicKeyPem">The SubjectPublicKeyInfo PEM-encoded public key.</param>
public sealed record PluginSigningKeyMetadata(
    string KeyId,
    string Algorithm,
    string PublicKeyPem);

/// <summary>
/// Provides NIST IR 8547 post-quantum-first key generation, multi-key envelope signing, and
/// anti-downgrade signature verification for <c>.saplugin</c> packages using built-in .NET cryptography.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PluginSignatureService"/> class.
/// </remarks>
/// <param name="capabilities">Optional PQC runtime capability probe (defaults to <see cref="RuntimePqcCapabilities"/>).</param>
public sealed class PluginSignatureService(IPqcRuntimeCapabilities? capabilities = null)
{
    /// <summary>
    /// Expected length of a SHA-256 hexadecimal digest string.
    /// </summary>
    private const int _sha256HexLength = 64;

    /// <summary>
    /// Runtime PQC algorithm capability probe.
    /// </summary>
    private readonly IPqcRuntimeCapabilities _capabilities = capabilities ?? new RuntimePqcCapabilities();

    /// <summary>
    /// Computes the deterministic key identifier as the 64-character lowercase SHA-256 hex digest of SPKI DER bytes.
    /// </summary>
    /// <param name="spkiDerBytes">The ASN.1 DER-encoded SubjectPublicKeyInfo public key bytes.</param>
    /// <returns>The 64-character lowercase SHA-256 hexadecimal key identifier.</returns>
    public static string ComputeKeyId(ReadOnlySpan<byte> spkiDerBytes)
    {
        if (spkiDerBytes.IsEmpty)
        {
            throw new ArgumentException("SPKI public key bytes must not be empty.", nameof(spkiDerBytes));
        }

        byte[] digest = SHA256.HashData(spkiDerBytes);
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// Computes the deterministic key identifier from a SubjectPublicKeyInfo PEM string.
    /// </summary>
    /// <param name="publicKeyPem">The PEM-encoded SubjectPublicKeyInfo public key.</param>
    /// <returns>The 64-character lowercase SHA-256 hexadecimal key identifier.</returns>
    public static string ComputeKeyIdFromPem(string publicKeyPem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKeyPem);

        PemFields pemFields = PemEncoding.Find(publicKeyPem);
        ReadOnlySpan<char> label = publicKeyPem.AsSpan(pemFields.Label);
        if (!label.Equals("PUBLIC KEY", StringComparison.Ordinal))
        {
            throw new CryptographicException("Expected a SubjectPublicKeyInfo PEM block labeled 'PUBLIC KEY'.");
        }

        byte[] derBytes = Convert.FromBase64String(publicKeyPem[pemFields.Base64Data]);
        return ComputeKeyId(derBytes);
    }

    /// <summary>
    /// Inspects a PEM-encoded private key (PKCS#8 <c>PRIVATE KEY</c>, <c>EC PRIVATE KEY</c>, or <c>RSA PRIVATE KEY</c>)
    /// to infer its canonical <see cref="PluginSignatureAlgorithms"/> identifier, export its SPKI public key PEM,
    /// and compute its deterministic <c>keyId</c>.
    /// </summary>
    /// <param name="privateKeyPem">The PEM-encoded private key.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    public static PluginSigningKeyMetadata InspectPrivateKeyPem(string privateKeyPem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPem);

        PemFields pemFields = PemEncoding.Find(privateKeyPem);
        string label = privateKeyPem[pemFields.Label];
        byte[] derBytes = Convert.FromBase64String(privateKeyPem[pemFields.Base64Data]);

        if (string.Equals(label, "EC PRIVATE KEY", StringComparison.Ordinal))
        {
            return InspectEcdsaPrivateKey(privateKeyPem);
        }

        if (string.Equals(label, "RSA PRIVATE KEY", StringComparison.Ordinal))
        {
            return InspectRsaPrivateKey(privateKeyPem);
        }

        if (!string.Equals(label, "PRIVATE KEY", StringComparison.Ordinal))
        {
            throw new CryptographicException($"Expected a PKCS#8 'PRIVATE KEY' PEM block, but found '{label}'.");
        }

        string? oid = TryReadAlgorithmOid(derBytes, isPkcs8PrivateKey: true);
        return string.Equals(oid, "1.2.840.10045.2.1", StringComparison.Ordinal)
            ? InspectEcdsaPrivateKey(privateKeyPem)
            : string.Equals(oid, "1.2.840.113549.1.1.1", StringComparison.Ordinal)
            || string.Equals(oid, "1.2.840.113549.1.1.10", StringComparison.Ordinal)
            ? InspectRsaPrivateKey(privateKeyPem)
            : TryMapMlDsaOid(oid, out string? mlDsaAlg)
            ? !MLDsa.IsSupported
                ? throw new PlatformNotSupportedException($"Algorithm '{mlDsaAlg}' is not supported by the current host OS or runtime.")
                : InspectMlDsaPrivateKey(privateKeyPem)
            : InspectPqcPrivateKey(privateKeyPem);
    }

    /// <summary>
    /// Inspects a SubjectPublicKeyInfo (<c>PUBLIC KEY</c>) PEM string to infer its canonical
    /// <see cref="PluginSignatureAlgorithms"/> identifier and compute its deterministic <c>keyId</c>.
    /// </summary>
    /// <param name="publicKeyPem">The PEM-encoded SubjectPublicKeyInfo public key.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    public static PluginSigningKeyMetadata InspectPublicKeyPem(string publicKeyPem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKeyPem);

        PemFields pemFields = PemEncoding.Find(publicKeyPem);
        ReadOnlySpan<char> label = publicKeyPem.AsSpan(pemFields.Label);
        if (!label.Equals("PUBLIC KEY", StringComparison.Ordinal))
        {
            throw new CryptographicException("Expected a SubjectPublicKeyInfo PEM block labeled 'PUBLIC KEY'.");
        }

        byte[] derBytes = Convert.FromBase64String(publicKeyPem[pemFields.Base64Data]);
        string keyId = ComputeKeyId(derBytes);
        string normalizedPem = publicKeyPem.Trim();

        string? oid = TryReadAlgorithmOid(derBytes, isPkcs8PrivateKey: false);
        return string.Equals(oid, "1.2.840.10045.2.1", StringComparison.Ordinal)
            ? InspectEcdsaPublicKey(normalizedPem, keyId)
            : string.Equals(oid, "1.2.840.113549.1.1.1", StringComparison.Ordinal)
            || string.Equals(oid, "1.2.840.113549.1.1.10", StringComparison.Ordinal)
            ? InspectRsaPublicKey(normalizedPem, keyId)
            : TryMapMlDsaOid(oid, out string? mlDsaAlg)
            ? new PluginSigningKeyMetadata(keyId, mlDsaAlg!, normalizedPem)
            : InspectPqcPublicKey(normalizedPem, keyId);
    }

    /// <summary>
    /// Builds the deterministic domain-separated canonical signing payload covering envelope schema v2 metadata and archive digest.
    /// </summary>
    /// <param name="schemaVersion">The signature envelope schema version.</param>
    /// <param name="pluginId">The plugin slug identifier.</param>
    /// <param name="version">The plugin semantic version string.</param>
    /// <param name="catalogUrl">The optional catalog URL.</param>
    /// <param name="sha256Hex">The 64-character SHA-256 hex digest of the archive.</param>
    /// <param name="signedAtUtc">The UTC signing timestamp.</param>
    /// <returns>The UTF-8 canonical payload bytes to sign or verify.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "CatalogUrl is signed verbatim as a nullable string in the canonical signature payload.")]
    public static byte[] BuildCanonicalSigningPayload(
        int schemaVersion,
        string pluginId,
        string version,
        string? catalogUrl,
        string sha256Hex,
        DateTimeOffset signedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);

        string normalizedPluginId = pluginId.Trim();
        string normalizedVersion = version.Trim();
        string normalizedCatalog = string.IsNullOrWhiteSpace(catalogUrl) ? string.Empty : catalogUrl.Trim();
        string normalizedSha256 = NormalizeSha256Hex(sha256Hex)
            ?? throw new ArgumentException("SHA-256 digest must be a valid 64-character hex string.", nameof(sha256Hex));
        string normalizedTimestamp = signedAtUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

        string canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"StreamActions.PluginSignature.v2\nschemaVersion={schemaVersion}\npluginId={normalizedPluginId.Length}:{normalizedPluginId}\nversion={normalizedVersion.Length}:{normalizedVersion}\ncatalogUrl={normalizedCatalog.Length}:{normalizedCatalog}\nsha256={normalizedSha256}\nsignedAtUtc={normalizedTimestamp}\n");

        return Encoding.UTF8.GetBytes(canonical);
    }

    /// <summary>
    /// Generates a new key pair for the specified <see cref="PluginSignatureAlgorithms"/> constant.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm name.</param>
    /// <returns>A <see cref="PluginSigningKeyPair"/> containing SPKI public PEM, PKCS#8 private PEM, deterministic key ID, and algorithm.</returns>
    public PluginSigningKeyPair GenerateKeyPair(string algorithm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(algorithm);

        if (!PluginSignatureAlgorithms.IsSupportedAlgorithmName(algorithm))
        {
            throw new ArgumentException($"Unsupported plugin signing algorithm '{algorithm}'.", nameof(algorithm));
        }

        return PluginSignatureAlgorithms.IsPqcOrHybrid(algorithm) && !this.IsAlgorithmSupportedOnHost(algorithm)
            ? throw new PlatformNotSupportedException($"Algorithm '{algorithm}' is not supported by the current host OS or runtime.")
            : algorithm switch
            {
                PluginSignatureAlgorithms.CompositeMlDsa65Es384 => GenerateCompositeMlDsaKeyPair(
                    algorithm,
#pragma warning disable SYSLIB5006
                    CompositeMLDsaAlgorithm.MLDsa65WithECDsaP384),
#pragma warning restore SYSLIB5006
                PluginSignatureAlgorithms.CompositeMlDsa87Es384 => GenerateCompositeMlDsaKeyPair(
                    algorithm,
#pragma warning disable SYSLIB5006
                    CompositeMLDsaAlgorithm.MLDsa87WithECDsaP384),
#pragma warning restore SYSLIB5006
                PluginSignatureAlgorithms.MlDsa65 => GenerateMlDsaKeyPair(algorithm, MLDsaAlgorithm.MLDsa65),
                PluginSignatureAlgorithms.MlDsa87 => GenerateMlDsaKeyPair(algorithm, MLDsaAlgorithm.MLDsa87),
                PluginSignatureAlgorithms.Es384 => GenerateEcdsaKeyPair(algorithm, ECCurve.NamedCurves.nistP384),
                PluginSignatureAlgorithms.Es256 => GenerateEcdsaKeyPair(algorithm, ECCurve.NamedCurves.nistP256),
                PluginSignatureAlgorithms.Ps384 => GenerateRsaKeyPair(algorithm, 3072),
                PluginSignatureAlgorithms.Ps256 => GenerateRsaKeyPair(algorithm, 2048),
                _ => throw new ArgumentException($"Unsupported plugin signing algorithm '{algorithm}'.", nameof(algorithm)),
            };
    }

    /// <summary>
    /// Creates a schema v2 <see cref="PluginSignatureEnvelope"/> co-signed by all supplied <paramref name="signingKeys"/>.
    /// </summary>
    /// <param name="pluginId">The plugin slug identifier.</param>
    /// <param name="version">The plugin semantic version string.</param>
    /// <param name="sha256Hex">The 64-character SHA-256 hex digest of the <c>.saplugin</c> archive.</param>
    /// <param name="signingKeys">One or more signing credentials (for example, PQC plus classical fallback).</param>
    /// <param name="catalogUrl">Optional repository catalog URL.</param>
    /// <param name="signedAtUtc">Optional UTC timestamp (defaults to <see cref="DateTimeOffset.UtcNow"/>).</param>
    /// <returns>The signed <see cref="PluginSignatureEnvelope"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "CatalogUrl is signed verbatim as a nullable string in the canonical signature payload.")]
    public PluginSignatureEnvelope CreateSignedEnvelope(
        string pluginId,
        string version,
        string sha256Hex,
        IReadOnlyCollection<PluginSigningCredential> signingKeys,
        string? catalogUrl = null,
        DateTimeOffset? signedAtUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        ArgumentNullException.ThrowIfNull(signingKeys);

        if (signingKeys.Count == 0)
        {
            throw new ArgumentException("At least one signing credential must be provided.", nameof(signingKeys));
        }

        string normalizedSha256 = NormalizeSha256Hex(sha256Hex)
            ?? throw new ArgumentException("SHA-256 digest must be a valid 64-character hex string.", nameof(sha256Hex));
        DateTimeOffset effectiveSignedAtUtc = (signedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string? normalizedCatalogUrl = string.IsNullOrWhiteSpace(catalogUrl) ? null : catalogUrl.Trim();

        byte[] payload = BuildCanonicalSigningPayload(
            PluginSignatureEnvelope.CurrentSchemaVersion,
            pluginId,
            version,
            normalizedCatalogUrl,
            normalizedSha256,
            effectiveSignedAtUtc);

        List<PluginSignatureEntry> entries = new(signingKeys.Count);
        foreach (PluginSigningCredential credential in signingKeys)
        {
            if (credential is null)
            {
                throw new ArgumentException("Signing credential entries must not be null.", nameof(signingKeys));
            }

            if (string.IsNullOrWhiteSpace(credential.KeyId))
            {
                throw new ArgumentException("Signing credential KeyId must not be empty.", nameof(signingKeys));
            }

            if (!PluginSignatureAlgorithms.IsSupportedAlgorithmName(credential.Algorithm))
            {
                throw new ArgumentException($"Unsupported plugin signing algorithm '{credential.Algorithm}'.", nameof(signingKeys));
            }

            if (string.IsNullOrWhiteSpace(credential.PrivateKeyPem))
            {
                throw new ArgumentException("Signing credential PrivateKeyPem must not be empty.", nameof(signingKeys));
            }

            if (PluginSignatureAlgorithms.IsPqcOrHybrid(credential.Algorithm) && !this.IsAlgorithmSupportedOnHost(credential.Algorithm))
            {
                throw new PlatformNotSupportedException($"Algorithm '{credential.Algorithm}' is not supported by the current host OS or runtime.");
            }

            byte[] signatureBytes = SignPayload(credential.Algorithm, credential.PrivateKeyPem, payload);
            entries.Add(new PluginSignatureEntry(
                credential.KeyId.Trim(),
                credential.Algorithm,
                Convert.ToBase64String(signatureBytes)));
        }

        return new PluginSignatureEnvelope(
            pluginId.Trim(),
            version.Trim(),
            normalizedSha256,
            effectiveSignedAtUtc,
            entries,
            normalizedCatalogUrl,
            PluginSignatureEnvelope.CurrentSchemaVersion);
    }

    /// <summary>
    /// Verifies a <see cref="PluginSignatureEnvelope"/> against <paramref name="payloadSha256Hex"/>,
    /// <paramref name="trustedKeys"/>, and <paramref name="policy"/> with strict anti-downgrade enforcement.
    /// </summary>
    /// <param name="payloadSha256Hex">The computed 64-character SHA-256 hex digest of the <c>.saplugin</c> package.</param>
    /// <param name="envelope">The signature envelope to verify.</param>
    /// <param name="trustedKeys">The set of trusted publisher keys configured on the host.</param>
    /// <param name="policy">The signature verification policy (<see cref="PluginSignaturePolicy"/>).</param>
    /// <returns>A <see cref="PluginSignatureVerificationResult"/> detailing verification success, fallback status, or failure reason.</returns>
    public PluginSignatureVerificationResult VerifyEnvelope(
        string payloadSha256Hex,
        PluginSignatureEnvelope envelope,
        IReadOnlyCollection<PluginTrustedKey> trustedKeys,
        PluginSignaturePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(trustedKeys);

        if (envelope.SchemaVersion != PluginSignatureEnvelope.CurrentSchemaVersion)
        {
            return Failed($"Unsupported signature envelope schema version {envelope.SchemaVersion}. Expected schema version {PluginSignatureEnvelope.CurrentSchemaVersion}.");
        }

        if (string.IsNullOrWhiteSpace(envelope.PluginId) || string.IsNullOrWhiteSpace(envelope.Version))
        {
            return Failed("Signature envelope is missing required pluginId or version metadata.");
        }

        string? normalizedExpectedDigest = NormalizeSha256Hex(payloadSha256Hex);
        string? normalizedEnvelopeDigest = NormalizeSha256Hex(envelope.Sha256);
        if (normalizedExpectedDigest is null || normalizedEnvelopeDigest is null)
        {
            return Failed("Signature envelope or package SHA-256 digest is missing or malformed.");
        }

        if (!FixedTimeEqualsUtf8(normalizedExpectedDigest, normalizedEnvelopeDigest))
        {
            return Failed("Package SHA-256 digest does not match the signed envelope digest.");
        }

        if (envelope.Signatures is null || envelope.Signatures.Count == 0)
        {
            return Failed("Signature envelope contains no signatures.");
        }

        Dictionary<string, PluginTrustedKey> trustedKeyLookup = BuildTrustedKeyLookup(trustedKeys);
        byte[] canonicalPayload = BuildCanonicalSigningPayload(
            envelope.SchemaVersion,
            envelope.PluginId,
            envelope.Version,
            envelope.CatalogUrl,
            normalizedEnvelopeDigest,
            envelope.SignedAtUtc);

        List<PluginSignatureEntry> pqcEntries = [];
        List<PluginSignatureEntry> supportedPqcEntries = [];
        List<PluginSignatureEntry> classicalEntries = [];

        foreach (PluginSignatureEntry entry in envelope.Signatures)
        {
            if (entry is null)
            {
                continue;
            }

            if (PluginSignatureAlgorithms.IsPqcOrHybrid(entry.Algorithm))
            {
                pqcEntries.Add(entry);
                if (this.IsAlgorithmSupportedOnHost(entry.Algorithm))
                {
                    supportedPqcEntries.Add(entry);
                }
            }
            else if (PluginSignatureAlgorithms.IsClassical(entry.Algorithm))
            {
                classicalEntries.Add(entry);
            }
        }

        // Strict anti-downgrade guard: when ANY PQC/hybrid signature in the envelope is supported by the host,
        // verification must succeed on a supported PQC/hybrid signature or fail closed immediately.
        if (supportedPqcEntries.Count > 0)
        {
            string? lastPqcFailure = null;
            foreach (PluginSignatureEntry entry in supportedPqcEntries)
            {
                if (this.TryVerifyEntry(entry, canonicalPayload, trustedKeyLookup, out PluginTrustedKey? matchedKey, out string? entryFailure))
                {
                    return new PluginSignatureVerificationResult(
                        IsValid: true,
                        UsedClassicalFallback: false,
                        VerifiedKeyId: matchedKey!.KeyId,
                        VerifiedAlgorithm: entry.Algorithm);
                }

                lastPqcFailure = entryFailure;
            }

            return Failed($"All host-supported post-quantum signatures failed verification; classical fallback is forbidden to prevent downgrade attacks. ({lastPqcFailure ?? "Verification failed."})");
        }

        if (policy == PluginSignaturePolicy.RequirePqc)
        {
            return pqcEntries.Count > 0
                ? Failed("PluginSignaturePolicy.RequirePqc is active, and the host runtime lacks native support for the envelope's post-quantum algorithms.")
                : Failed("PluginSignaturePolicy.RequirePqc is active, and the signature envelope contains no post-quantum or hybrid signatures.");
        }

        if (classicalEntries.Count == 0)
        {
            return pqcEntries.Count > 0
                ? Failed("No host-supported post-quantum or classical fallback signature was available in the envelope.")
                : Failed("Signature envelope contains no recognized signature algorithms.");
        }

        string? lastClassicalFailure = null;
        foreach (PluginSignatureEntry entry in classicalEntries)
        {
            if (this.TryVerifyEntry(entry, canonicalPayload, trustedKeyLookup, out PluginTrustedKey? matchedKey, out string? entryFailure))
            {
                string warning = pqcEntries.Count > 0
                    ? $"Verified using classical fallback algorithm '{entry.Algorithm}' because the host runtime lacks native support for the envelope's post-quantum signature algorithms."
                    : $"Verified using classical signature algorithm '{entry.Algorithm}' without a post-quantum signature.";

                return new PluginSignatureVerificationResult(
                    IsValid: true,
                    UsedClassicalFallback: true,
                    VerifiedKeyId: matchedKey!.KeyId,
                    VerifiedAlgorithm: entry.Algorithm,
                    WarningMessage: warning);
            }

            lastClassicalFailure = entryFailure;
        }

        return Failed(lastClassicalFailure ?? "No valid signature matched an active trusted publisher key.");
    }

    /// <summary>
    /// Creates a failed <see cref="PluginSignatureVerificationResult"/>.
    /// </summary>
    /// <param name="reason">The diagnostic failure reason.</param>
    /// <returns>An invalid <see cref="PluginSignatureVerificationResult"/>.</returns>
    private static PluginSignatureVerificationResult Failed(string reason) =>
        new(IsValid: false, UsedClassicalFallback: false, FailureReason: reason);

    /// <summary>
    /// Validates and normalizes a 64-character SHA-256 hex digest string to lowercase invariant.
    /// </summary>
    /// <param name="sha256Hex">The raw hex string.</param>
    /// <returns>The normalized lowercase 64-character hex string, or <see langword="null"/> if malformed.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "SHA-256 digests in plugin envelopes and manifests are canonically lowercase hex.")]
    private static string? NormalizeSha256Hex(string? sha256Hex)
    {
        if (string.IsNullOrWhiteSpace(sha256Hex))
        {
            return null;
        }

        string trimmed = sha256Hex.Trim();
        if (trimmed.Length != _sha256HexLength)
        {
            return null;
        }

        foreach (char c in trimmed)
        {
            if (!Uri.IsHexDigit(c))
            {
                return null;
            }
        }

        return trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Performs a fixed-time comparison over two equal-length ASCII/UTF-8 strings.
    /// </summary>
    /// <param name="left">The first string.</param>
    /// <param name="right">The second string.</param>
    /// <returns><see langword="true"/> if byte representations match; otherwise, <see langword="false"/>.</returns>
    private static bool FixedTimeEqualsUtf8(string left, string right)
    {
        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    /// <summary>
    /// Builds a lookup table of trusted keys indexed by <see cref="PluginTrustedKey.KeyId"/>.
    /// </summary>
    /// <param name="trustedKeys">The configured trusted keys.</param>
    /// <returns>A dictionary keyed by exact ordinal <c>KeyId</c>.</returns>
    private static Dictionary<string, PluginTrustedKey> BuildTrustedKeyLookup(IReadOnlyCollection<PluginTrustedKey> trustedKeys)
    {
        Dictionary<string, PluginTrustedKey> lookup = new(trustedKeys.Count, StringComparer.Ordinal);
        foreach (PluginTrustedKey key in trustedKeys)
        {
            if (key is null || string.IsNullOrWhiteSpace(key.KeyId))
            {
                continue;
            }

            string trimmedKeyId = key.KeyId.Trim();
            if (lookup.TryGetValue(trimmedKeyId, out PluginTrustedKey? existing) && existing.IsRevoked)
            {
                // Preserve revoked state if duplicate keyId records exist.
                continue;
            }

            lookup[trimmedKeyId] = key;
        }

        return lookup;
    }

    /// <summary>
    /// Generates a Composite ML-DSA key pair using the specified <see cref="CompositeMLDsaAlgorithm"/>.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm constant.</param>
    /// <param name="compositeAlgorithm">The .NET BCL composite ML-DSA algorithm descriptor.</param>
    /// <returns>The generated <see cref="PluginSigningKeyPair"/>.</returns>
    private static PluginSigningKeyPair GenerateCompositeMlDsaKeyPair(
        string algorithm,
#pragma warning disable SYSLIB5006
        CompositeMLDsaAlgorithm compositeAlgorithm)
    {
        if (!CompositeMLDsa.IsSupported || !CompositeMLDsa.IsAlgorithmSupported(compositeAlgorithm))
        {
            throw new PlatformNotSupportedException($"Algorithm '{algorithm}' is not supported by the current host OS or runtime.");
        }

        using CompositeMLDsa key = CompositeMLDsa.GenerateKey(compositeAlgorithm);
        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
        string privatePem = key.ExportPkcs8PrivateKeyPem();
#pragma warning restore SYSLIB5006

        return new PluginSigningKeyPair(
            ComputeKeyId(spkiDer),
            algorithm,
            publicPem,
            privatePem);
    }

    /// <summary>
    /// Generates an ML-DSA key pair using the specified <see cref="MLDsaAlgorithm"/>.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm constant.</param>
    /// <param name="mlDsaAlgorithm">The .NET BCL ML-DSA algorithm descriptor.</param>
    /// <returns>The generated <see cref="PluginSigningKeyPair"/>.</returns>
    private static PluginSigningKeyPair GenerateMlDsaKeyPair(
        string algorithm,
        MLDsaAlgorithm mlDsaAlgorithm)
    {
        if (!MLDsa.IsSupported)
        {
            throw new PlatformNotSupportedException($"Algorithm '{algorithm}' is not supported by the current host OS or runtime.");
        }

#pragma warning disable SYSLIB5006
        using MLDsa key = MLDsa.GenerateKey(mlDsaAlgorithm);
        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
        string privatePem = key.ExportPkcs8PrivateKeyPem();
#pragma warning restore SYSLIB5006

        return new PluginSigningKeyPair(
            ComputeKeyId(spkiDer),
            algorithm,
            publicPem,
            privatePem);
    }

    /// <summary>
    /// Generates a classical ECDSA key pair using the specified NIST curve.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm constant.</param>
    /// <param name="curve">The elliptic curve.</param>
    /// <returns>The generated <see cref="PluginSigningKeyPair"/>.</returns>
    private static PluginSigningKeyPair GenerateEcdsaKeyPair(
        string algorithm,
        ECCurve curve)
    {
        using ECDsa key = ECDsa.Create(curve);
        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
        string privatePem = key.ExportPkcs8PrivateKeyPem();

        return new PluginSigningKeyPair(
            ComputeKeyId(spkiDer),
            algorithm,
            publicPem,
            privatePem);
    }

    /// <summary>
    /// Generates a classical RSA key pair for RSA-PSS signing.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm constant.</param>
    /// <param name="keySizeInBits">The RSA modulus size in bits.</param>
    /// <returns>The generated <see cref="PluginSigningKeyPair"/>.</returns>
    private static PluginSigningKeyPair GenerateRsaKeyPair(
        string algorithm,
        int keySizeInBits)
    {
        using RSA key = RSA.Create(keySizeInBits);
        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
        string privatePem = key.ExportPkcs8PrivateKeyPem();

        return new PluginSigningKeyPair(
            ComputeKeyId(spkiDer),
            algorithm,
            publicPem,
            privatePem);
    }

    /// <summary>
    /// Determines whether <paramref name="algorithm"/> is supported on the host according to <see cref="IPqcRuntimeCapabilities"/>.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm identifier.</param>
    /// <returns><see langword="true"/> if supported; otherwise, <see langword="false"/>.</returns>
    public bool IsAlgorithmSupportedOnHost(string? algorithm) =>
        algorithm switch
        {
            PluginSignatureAlgorithms.CompositeMlDsa65Es384 or PluginSignatureAlgorithms.CompositeMlDsa87Es384 =>
                this._capabilities.CompositeMlDsaSupported,
            PluginSignatureAlgorithms.MlDsa65 or PluginSignatureAlgorithms.MlDsa87 =>
                this._capabilities.MlDsaSupported,
            PluginSignatureAlgorithms.Es384
                or PluginSignatureAlgorithms.Es256
                or PluginSignatureAlgorithms.Ps384
                or PluginSignatureAlgorithms.Ps256 => true,
            _ => false,
        };

    /// <summary>
    /// Reads the <c>AlgorithmIdentifier</c> OID from a DER-encoded PKCS#8 PrivateKeyInfo or SPKI SubjectPublicKeyInfo structure.
    /// </summary>
    /// <param name="derBytes">The DER-encoded key structure.</param>
    /// <param name="isPkcs8PrivateKey"><see langword="true"/> for PKCS#8 PrivateKeyInfo; <see langword="false"/> for SPKI.</param>
    /// <returns>The algorithm OID string, or <see langword="null"/> if parsing fails.</returns>
    private static string? TryReadAlgorithmOid(ReadOnlySpan<byte> derBytes, bool isPkcs8PrivateKey)
    {
        try
        {
            AsnReader reader = new(derBytes.ToArray(), AsnEncodingRules.DER);
            AsnReader outer = reader.ReadSequence();
            if (isPkcs8PrivateKey)
            {
                _ = outer.ReadInteger();
            }

            AsnReader algorithmIdentifier = outer.ReadSequence();
            return algorithmIdentifier.ReadObjectIdentifier();
        }
        catch (AsnContentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Maps standardized FIPS 204 ML-DSA OIDs to canonical <see cref="PluginSignatureAlgorithms"/> names.
    /// </summary>
    /// <param name="oid">The ASN.1 object identifier string.</param>
    /// <param name="algorithm">Receives the mapped canonical algorithm name when recognized.</param>
    /// <returns><see langword="true"/> if recognized; otherwise, <see langword="false"/>.</returns>
    private static bool TryMapMlDsaOid(string? oid, out string? algorithm)
    {
        algorithm = oid switch
        {
            "2.16.840.1.101.3.4.3.18" => PluginSignatureAlgorithms.MlDsa65,
            "2.16.840.1.101.3.4.3.19" => PluginSignatureAlgorithms.MlDsa87,
            _ => null,
        };

        return algorithm is not null;
    }

    /// <summary>
    /// Inspects an ECDSA private key PEM and exports its SPKI metadata.
    /// </summary>
    /// <param name="privateKeyPem">The private key PEM.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectEcdsaPrivateKey(string privateKeyPem)
    {
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        string algorithm = key.KeySize switch
        {
            384 => PluginSignatureAlgorithms.Es384,
            256 => PluginSignatureAlgorithms.Es256,
            _ => throw new CryptographicException($"Unsupported ECDSA key size {key.KeySize} bits. Expected 256 or 384."),
        };

        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
        return new PluginSigningKeyMetadata(ComputeKeyId(spkiDer), algorithm, publicPem);
    }

    /// <summary>
    /// Inspects an RSA private key PEM and exports its SPKI metadata.
    /// </summary>
    /// <param name="privateKeyPem">The private key PEM.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectRsaPrivateKey(string privateKeyPem)
    {
        using RSA key = RSA.Create();
        key.ImportFromPem(privateKeyPem);
        string algorithm = key.KeySize switch
        {
            >= 3072 => PluginSignatureAlgorithms.Ps384,
            >= 2048 => PluginSignatureAlgorithms.Ps256,
            _ => throw new CryptographicException($"Unsupported RSA key size {key.KeySize} bits. Expected at least 2048."),
        };

        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
        return new PluginSigningKeyMetadata(ComputeKeyId(spkiDer), algorithm, publicPem);
    }

    /// <summary>
    /// Inspects an ML-DSA private key PEM and exports its SPKI metadata.
    /// </summary>
    /// <param name="privateKeyPem">The private key PEM.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectMlDsaPrivateKey(string privateKeyPem)
    {
#pragma warning disable SYSLIB5006
        using MLDsa key = MLDsa.ImportFromPem(privateKeyPem);
        string algorithm = MapMlDsaAlgorithm(key.Algorithm);
        byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
        string publicPem = key.ExportSubjectPublicKeyInfoPem();
#pragma warning restore SYSLIB5006
        return new PluginSigningKeyMetadata(ComputeKeyId(spkiDer), algorithm, publicPem);
    }

    /// <summary>
    /// Inspects a post-quantum or composite ML-DSA private key PEM when its OID is not classical.
    /// </summary>
    /// <param name="privateKeyPem">The PKCS#8 private key PEM.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectPqcPrivateKey(string privateKeyPem)
    {
        if (MLDsa.IsSupported)
        {
            try
            {
                return InspectMlDsaPrivateKey(privateKeyPem);
            }
            catch (CryptographicException)
            {
                // Fall through to Composite ML-DSA inspection.
            }
        }

#pragma warning disable SYSLIB5006
        if (CompositeMLDsa.IsSupported)
        {
            using CompositeMLDsa key = CompositeMLDsa.ImportFromPem(privateKeyPem);
            string algorithm = MapCompositeMlDsaAlgorithm(key.Algorithm);
            byte[] spkiDer = key.ExportSubjectPublicKeyInfo();
            string publicPem = key.ExportSubjectPublicKeyInfoPem();
            return new PluginSigningKeyMetadata(ComputeKeyId(spkiDer), algorithm, publicPem);
        }
#pragma warning restore SYSLIB5006

        throw new PlatformNotSupportedException("Private key uses a post-quantum or composite algorithm that is not supported by the current host OS or runtime.");
    }

    /// <summary>
    /// Inspects an ECDSA SPKI public key PEM.
    /// </summary>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="keyId">The precomputed SPKI SHA-256 key identifier.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectEcdsaPublicKey(string publicKeyPem, string keyId)
    {
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        string algorithm = key.KeySize switch
        {
            384 => PluginSignatureAlgorithms.Es384,
            256 => PluginSignatureAlgorithms.Es256,
            _ => throw new CryptographicException($"Unsupported ECDSA key size {key.KeySize} bits. Expected 256 or 384."),
        };

        return new PluginSigningKeyMetadata(keyId, algorithm, publicKeyPem);
    }

    /// <summary>
    /// Inspects an RSA SPKI public key PEM.
    /// </summary>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="keyId">The precomputed SPKI SHA-256 key identifier.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectRsaPublicKey(string publicKeyPem, string keyId)
    {
        using RSA key = RSA.Create();
        key.ImportFromPem(publicKeyPem);
        string algorithm = key.KeySize switch
        {
            >= 3072 => PluginSignatureAlgorithms.Ps384,
            >= 2048 => PluginSignatureAlgorithms.Ps256,
            _ => throw new CryptographicException($"Unsupported RSA key size {key.KeySize} bits. Expected at least 2048."),
        };

        return new PluginSigningKeyMetadata(keyId, algorithm, publicKeyPem);
    }

    /// <summary>
    /// Inspects a post-quantum or composite ML-DSA SPKI public key PEM.
    /// </summary>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="keyId">The precomputed SPKI SHA-256 key identifier.</param>
    /// <returns>The inspected <see cref="PluginSigningKeyMetadata"/>.</returns>
    private static PluginSigningKeyMetadata InspectPqcPublicKey(string publicKeyPem, string keyId)
    {
        if (MLDsa.IsSupported)
        {
            try
            {
#pragma warning disable SYSLIB5006
                using MLDsa mlDsa = MLDsa.ImportFromPem(publicKeyPem);
                return new PluginSigningKeyMetadata(keyId, MapMlDsaAlgorithm(mlDsa.Algorithm), publicKeyPem);
#pragma warning restore SYSLIB5006
            }
            catch (CryptographicException)
            {
                // Fall through to Composite ML-DSA inspection.
            }
        }

#pragma warning disable SYSLIB5006
        if (CompositeMLDsa.IsSupported)
        {
            using CompositeMLDsa composite = CompositeMLDsa.ImportFromPem(publicKeyPem);
            return new PluginSigningKeyMetadata(keyId, MapCompositeMlDsaAlgorithm(composite.Algorithm), publicKeyPem);
        }
#pragma warning restore SYSLIB5006

        throw new PlatformNotSupportedException("Public key uses a post-quantum or composite algorithm that is not supported by the current host OS or runtime.");
    }

    /// <summary>
    /// Maps an <see cref="MLDsaAlgorithm"/> to its canonical <see cref="PluginSignatureAlgorithms"/> identifier.
    /// </summary>
    /// <param name="algorithm">The .NET BCL ML-DSA algorithm.</param>
    /// <returns>The canonical algorithm identifier.</returns>
    private static string MapMlDsaAlgorithm(MLDsaAlgorithm algorithm) => algorithm == MLDsaAlgorithm.MLDsa65
            ? PluginSignatureAlgorithms.MlDsa65
            : algorithm == MLDsaAlgorithm.MLDsa87
            ? PluginSignatureAlgorithms.MlDsa87
            : throw new CryptographicException($"Unsupported ML-DSA algorithm '{algorithm}'.");

    /// <summary>
    /// Maps a <see cref="CompositeMLDsaAlgorithm"/> to its canonical <see cref="PluginSignatureAlgorithms"/> identifier.
    /// </summary>
    /// <param name="algorithm">The .NET BCL Composite ML-DSA algorithm.</param>
    /// <returns>The canonical algorithm identifier.</returns>
    private static string MapCompositeMlDsaAlgorithm(
#pragma warning disable SYSLIB5006
        CompositeMLDsaAlgorithm algorithm) => algorithm == CompositeMLDsaAlgorithm.MLDsa65WithECDsaP384
            ? PluginSignatureAlgorithms.CompositeMlDsa65Es384
            : algorithm == CompositeMLDsaAlgorithm.MLDsa87WithECDsaP384
            ? PluginSignatureAlgorithms.CompositeMlDsa87Es384
            : throw new CryptographicException($"Unsupported Composite ML-DSA algorithm '{algorithm}'.");
#pragma warning restore SYSLIB5006

    /// <summary>
    /// Signs <paramref name="payload"/> using the private PEM key for <paramref name="algorithm"/>.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm name.</param>
    /// <param name="privateKeyPem">The PKCS#8 private key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <returns>The raw signature bytes.</returns>
    private static byte[] SignPayload(
        string algorithm,
        string privateKeyPem,
        byte[] payload) => algorithm switch
        {
            PluginSignatureAlgorithms.CompositeMlDsa65Es384 => SignCompositeMlDsa(
#pragma warning disable SYSLIB5006
                CompositeMLDsaAlgorithm.MLDsa65WithECDsaP384,
#pragma warning restore SYSLIB5006
                privateKeyPem,
                payload),
            PluginSignatureAlgorithms.CompositeMlDsa87Es384 => SignCompositeMlDsa(
#pragma warning disable SYSLIB5006
                CompositeMLDsaAlgorithm.MLDsa87WithECDsaP384,
#pragma warning restore SYSLIB5006
                privateKeyPem,
                payload),
            PluginSignatureAlgorithms.MlDsa65 => SignMlDsa(MLDsaAlgorithm.MLDsa65, privateKeyPem, payload),
            PluginSignatureAlgorithms.MlDsa87 => SignMlDsa(MLDsaAlgorithm.MLDsa87, privateKeyPem, payload),
            PluginSignatureAlgorithms.Es384 => SignEcdsa(privateKeyPem, payload, 384, HashAlgorithmName.SHA384),
            PluginSignatureAlgorithms.Es256 => SignEcdsa(privateKeyPem, payload, 256, HashAlgorithmName.SHA256),
            PluginSignatureAlgorithms.Ps384 => SignRsaPss(privateKeyPem, payload, 3072, HashAlgorithmName.SHA384),
            PluginSignatureAlgorithms.Ps256 => SignRsaPss(privateKeyPem, payload, 2048, HashAlgorithmName.SHA256),
            _ => throw new ArgumentException($"Unsupported plugin signing algorithm '{algorithm}'.", nameof(algorithm)),
        };

    /// <summary>
    /// Signs <paramref name="payload"/> with a Composite ML-DSA private key.
    /// </summary>
    /// <param name="expectedAlgorithm">The expected composite algorithm.</param>
    /// <param name="privateKeyPem">The PKCS#8 private key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <returns>The signature bytes.</returns>
    private static byte[] SignCompositeMlDsa(
#pragma warning disable SYSLIB5006
        CompositeMLDsaAlgorithm expectedAlgorithm,
        string privateKeyPem,
        byte[] payload)
    {
        using CompositeMLDsa key = CompositeMLDsa.ImportFromPem(privateKeyPem);
        return key.Algorithm != expectedAlgorithm
            ? throw new CryptographicException($"Private key algorithm '{key.Algorithm}' does not match expected '{expectedAlgorithm}'.")
            : key.SignData(payload);
    }
#pragma warning restore SYSLIB5006

    /// <summary>
    /// Signs <paramref name="payload"/> with an ML-DSA private key.
    /// </summary>
    /// <param name="expectedAlgorithm">The expected ML-DSA algorithm.</param>
    /// <param name="privateKeyPem">The PKCS#8 private key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <returns>The signature bytes.</returns>
    private static byte[] SignMlDsa(
        MLDsaAlgorithm expectedAlgorithm,
        string privateKeyPem,
        byte[] payload)
    {
#pragma warning disable SYSLIB5006
        using MLDsa key = MLDsa.ImportFromPem(privateKeyPem);
#pragma warning restore SYSLIB5006
        return key.Algorithm != expectedAlgorithm
            ? throw new CryptographicException($"Private key algorithm '{key.Algorithm}' does not match expected '{expectedAlgorithm}'.")
            : key.SignData(payload);
    }

    /// <summary>
    /// Signs <paramref name="payload"/> with an ECDSA private key.
    /// </summary>
    /// <param name="privateKeyPem">The PKCS#8 private key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="expectedKeySize">The expected curve bit length.</param>
    /// <param name="hashAlgorithm">The digest algorithm.</param>
    /// <returns>The IEEE P1363 signature bytes.</returns>
    private static byte[] SignEcdsa(
        string privateKeyPem,
        byte[] payload,
        int expectedKeySize,
        HashAlgorithmName hashAlgorithm)
    {
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        return key.KeySize != expectedKeySize
            ? throw new CryptographicException($"ECDSA key size {key.KeySize} does not match expected {expectedKeySize} bits.")
            : key.SignData(payload, hashAlgorithm, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>
    /// Signs <paramref name="payload"/> with an RSA-PSS private key.
    /// </summary>
    /// <param name="privateKeyPem">The PKCS#8 private key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="minKeySize">The minimum RSA modulus size in bits.</param>
    /// <param name="hashAlgorithm">The digest algorithm.</param>
    /// <returns>The RSA-PSS signature bytes.</returns>
    private static byte[] SignRsaPss(
        string privateKeyPem,
        byte[] payload,
        int minKeySize,
        HashAlgorithmName hashAlgorithm)
    {
        using RSA key = RSA.Create();
        key.ImportFromPem(privateKeyPem);
        return key.KeySize < minKeySize
            ? throw new CryptographicException($"RSA key size {key.KeySize} is below the required {minKeySize} bits.")
            : key.SignData(payload, hashAlgorithm, RSASignaturePadding.Pss);
    }

    /// <summary>
    /// Attempts to verify a single <see cref="PluginSignatureEntry"/> against trusted keys and canonical payload bytes.
    /// </summary>
    /// <param name="entry">The signature entry to verify.</param>
    /// <param name="canonicalPayload">The canonical signing payload bytes.</param>
    /// <param name="trustedKeys">The lookup of trusted publisher keys.</param>
    /// <param name="matchedKey">Receives the matching trusted key when verification succeeds.</param>
    /// <param name="failureReason">Receives the diagnostic reason when verification fails.</param>
    /// <returns><see langword="true"/> if verified; otherwise, <see langword="false"/>.</returns>
    private bool TryVerifyEntry(
        PluginSignatureEntry entry,
        byte[] canonicalPayload,
        Dictionary<string, PluginTrustedKey> trustedKeys,
        out PluginTrustedKey? matchedKey,
        out string? failureReason)
    {
        matchedKey = null;

        if (string.IsNullOrWhiteSpace(entry.KeyId))
        {
            failureReason = "Signature entry is missing keyId.";
            return false;
        }

        if (!trustedKeys.TryGetValue(entry.KeyId.Trim(), out PluginTrustedKey? trustedKey))
        {
            failureReason = $"Signing key '{entry.KeyId}' is not in the trusted publisher key store.";
            return false;
        }

        if (trustedKey.IsRevoked)
        {
            failureReason = $"Signing key '{trustedKey.KeyId}' has been revoked.";
            return false;
        }

        if (!string.Equals(trustedKey.Algorithm, entry.Algorithm, StringComparison.Ordinal))
        {
            failureReason = $"Signature algorithm '{entry.Algorithm}' does not match trusted key algorithm '{trustedKey.Algorithm}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(trustedKey.PublicKeyPem))
        {
            failureReason = $"Trusted key '{trustedKey.KeyId}' has an empty public key PEM.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(entry.Signature))
        {
            failureReason = $"Signature entry for key '{trustedKey.KeyId}' is empty.";
            return false;
        }

        byte[] signatureBytes;
        try
        {
            signatureBytes = Convert.FromBase64String(entry.Signature);
        }
        catch (FormatException)
        {
            failureReason = $"Signature entry for key '{trustedKey.KeyId}' is not valid Base64.";
            return false;
        }

        try
        {
            bool verified = this.VerifyRawSignature(
                entry.Algorithm,
                trustedKey.PublicKeyPem,
                canonicalPayload,
                signatureBytes);

            if (!verified)
            {
                failureReason = $"Cryptographic signature check failed for key '{trustedKey.KeyId}' ({entry.Algorithm}).";
                return false;
            }

            matchedKey = trustedKey;
            failureReason = null;
            return true;
        }
        catch (CryptographicException)
        {
            failureReason = $"Public key PEM or signature payload is invalid for key '{trustedKey.KeyId}' ({entry.Algorithm}).";
            return false;
        }
        catch (PlatformNotSupportedException)
        {
            failureReason = $"Algorithm '{entry.Algorithm}' is unsupported on this host runtime.";
            return false;
        }
        catch (ArgumentException)
        {
            failureReason = $"Signature or key format is invalid for key '{trustedKey.KeyId}' ({entry.Algorithm}).";
            return false;
        }
    }

    /// <summary>
    /// Verifies raw signature bytes against a public key PEM and canonical payload bytes.
    /// </summary>
    /// <param name="algorithm">The canonical algorithm name.</param>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="signatureBytes">The decoded signature bytes.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    private bool VerifyRawSignature(
        string algorithm,
        string publicKeyPem,
        byte[] payload,
        byte[] signatureBytes) => algorithm switch
        {
            PluginSignatureAlgorithms.CompositeMlDsa65Es384 => this.VerifyCompositeMlDsa(
#pragma warning disable SYSLIB5006
                CompositeMLDsaAlgorithm.MLDsa65WithECDsaP384,
#pragma warning restore SYSLIB5006
                publicKeyPem,
                payload,
                signatureBytes),
            PluginSignatureAlgorithms.CompositeMlDsa87Es384 => this.VerifyCompositeMlDsa(
#pragma warning disable SYSLIB5006
                CompositeMLDsaAlgorithm.MLDsa87WithECDsaP384,
#pragma warning restore SYSLIB5006
                publicKeyPem,
                payload,
                signatureBytes),
            PluginSignatureAlgorithms.MlDsa65 => this.VerifyMlDsa(MLDsaAlgorithm.MLDsa65, publicKeyPem, payload, signatureBytes),
            PluginSignatureAlgorithms.MlDsa87 => this.VerifyMlDsa(MLDsaAlgorithm.MLDsa87, publicKeyPem, payload, signatureBytes),
            PluginSignatureAlgorithms.Es384 => VerifyEcdsa(publicKeyPem, payload, signatureBytes, 384, HashAlgorithmName.SHA384),
            PluginSignatureAlgorithms.Es256 => VerifyEcdsa(publicKeyPem, payload, signatureBytes, 256, HashAlgorithmName.SHA256),
            PluginSignatureAlgorithms.Ps384 => VerifyRsaPss(publicKeyPem, payload, signatureBytes, 3072, HashAlgorithmName.SHA384),
            PluginSignatureAlgorithms.Ps256 => VerifyRsaPss(publicKeyPem, payload, signatureBytes, 2048, HashAlgorithmName.SHA256),
            _ => false,
        };

    /// <summary>
    /// Verifies a Composite ML-DSA signature.
    /// </summary>
    /// <param name="expectedAlgorithm">The expected composite algorithm.</param>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="signatureBytes">The signature bytes.</param>
    /// <returns><see langword="true"/> if verified; otherwise, <see langword="false"/>.</returns>
    private bool VerifyCompositeMlDsa(
#pragma warning disable SYSLIB5006
        CompositeMLDsaAlgorithm expectedAlgorithm,
        string publicKeyPem,
        byte[] payload,
        byte[] signatureBytes)
    {
        if (!this._capabilities.CompositeMlDsaSupported || !CompositeMLDsa.IsSupported || !CompositeMLDsa.IsAlgorithmSupported(expectedAlgorithm))
        {
            return false;
        }

        using CompositeMLDsa key = CompositeMLDsa.ImportFromPem(publicKeyPem);
        return key.Algorithm == expectedAlgorithm && key.VerifyData(payload, signatureBytes);
    }
#pragma warning restore SYSLIB5006

    /// <summary>
    /// Verifies an ML-DSA signature.
    /// </summary>
    /// <param name="expectedAlgorithm">The expected ML-DSA algorithm.</param>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="signatureBytes">The signature bytes.</param>
    /// <returns><see langword="true"/> if verified; otherwise, <see langword="false"/>.</returns>
    private bool VerifyMlDsa(
        MLDsaAlgorithm expectedAlgorithm,
        string publicKeyPem,
        byte[] payload,
        byte[] signatureBytes)
    {
        if (!this._capabilities.MlDsaSupported || !MLDsa.IsSupported)
        {
            return false;
        }

#pragma warning disable SYSLIB5006
        using MLDsa key = MLDsa.ImportFromPem(publicKeyPem);
#pragma warning restore SYSLIB5006
        return key.Algorithm == expectedAlgorithm && key.VerifyData(payload, signatureBytes);
    }

    /// <summary>
    /// Verifies an ECDSA signature.
    /// </summary>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="signatureBytes">The IEEE P1363 signature bytes.</param>
    /// <param name="expectedKeySize">The expected curve bit size.</param>
    /// <param name="hashAlgorithm">The digest algorithm.</param>
    /// <returns><see langword="true"/> if verified; otherwise, <see langword="false"/>.</returns>
    private static bool VerifyEcdsa(
        string publicKeyPem,
        byte[] payload,
        byte[] signatureBytes,
        int expectedKeySize,
        HashAlgorithmName hashAlgorithm)
    {
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        return key.KeySize == expectedKeySize
            && key.VerifyData(payload, signatureBytes, hashAlgorithm, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>
    /// Verifies an RSA-PSS signature.
    /// </summary>
    /// <param name="publicKeyPem">The SPKI public key PEM.</param>
    /// <param name="payload">The canonical payload bytes.</param>
    /// <param name="signatureBytes">The RSA-PSS signature bytes.</param>
    /// <param name="minKeySize">The minimum RSA modulus bit size.</param>
    /// <param name="hashAlgorithm">The digest algorithm.</param>
    /// <returns><see langword="true"/> if verified; otherwise, <see langword="false"/>.</returns>
    private static bool VerifyRsaPss(
        string publicKeyPem,
        byte[] payload,
        byte[] signatureBytes,
        int minKeySize,
        HashAlgorithmName hashAlgorithm)
    {
        using RSA key = RSA.Create();
        key.ImportFromPem(publicKeyPem);
        return key.KeySize >= minKeySize
            && key.VerifyData(payload, signatureBytes, hashAlgorithm, RSASignaturePadding.Pss);
    }
}
