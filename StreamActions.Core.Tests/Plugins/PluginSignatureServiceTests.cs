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

using FluentAssertions;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Plugins;

public sealed class PluginSignatureServiceTests
{
    private static readonly string _sampleDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("sample-plugin-archive-bytes")));

    #region NativePqcAlgorithms

    [Theory]
    [Trait("Member", "VerifyEnvelope")]
    [InlineData(PluginSignatureAlgorithms.MlDsa65)]
    [InlineData(PluginSignatureAlgorithms.MlDsa87)]
    public void NativeMlDsaSignAndVerifySucceedsAndRejectsTamperedPayload(string algorithm)
    {
        Assert.SkipWhen(!MLDsa.IsSupported, "Native ML-DSA (FIPS 204) is not supported on this OS runtime.");

        PluginSignatureService service = new();
        PluginSigningKeyPair keyPair = service.GenerateKeyPair(algorithm);
        PluginTrustedKey trustedKey = new(keyPair.KeyId, "streamactions.official", algorithm, keyPair.PublicKeyPem);

        PluginSignatureEnvelope envelope = service.CreateSignedEnvelope(
            "com.example.plugin",
            "1.2.3",
            _sampleDigest,
            [new PluginSigningCredential(keyPair.KeyId, algorithm, keyPair.PrivateKeyPem)],
            catalogUrl: "https://plugins.example.com/index.json");

        PluginSignatureVerificationResult validResult = service.VerifyEnvelope(
            _sampleDigest,
            envelope,
            [trustedKey],
            PluginSignaturePolicy.RequirePqc);

        _ = validResult.IsValid.Should().BeTrue();
        _ = validResult.UsedClassicalFallback.Should().BeFalse();
        _ = validResult.VerifiedKeyId.Should().Be(keyPair.KeyId);
        _ = validResult.VerifiedAlgorithm.Should().Be(algorithm);

        string tamperedDigest = Convert.ToHexStringLower(SHA256.HashData("tampered"u8));
        PluginSignatureVerificationResult tamperedPayloadResult = service.VerifyEnvelope(
            tamperedDigest,
            envelope,
            [trustedKey],
            PluginSignaturePolicy.RequirePqc);
        _ = tamperedPayloadResult.IsValid.Should().BeFalse();

        PluginSignatureEnvelope tamperedVersionEnvelope = envelope with { Version = "9.9.9" };
        PluginSignatureVerificationResult tamperedMetaResult = service.VerifyEnvelope(
            _sampleDigest,
            tamperedVersionEnvelope,
            [trustedKey],
            PluginSignaturePolicy.RequirePqc);
        _ = tamperedMetaResult.IsValid.Should().BeFalse();
    }

    [Theory]
    [Trait("Member", "VerifyEnvelope")]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa65Es384)]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa87Es384)]
    public void NativeCompositeMlDsaSignAndVerifySucceedsAndRejectsTamperedPayload(string algorithm)
    {
#pragma warning disable SYSLIB5006
        CompositeMLDsaAlgorithm compositeAlg = algorithm == PluginSignatureAlgorithms.CompositeMlDsa65Es384
            ? CompositeMLDsaAlgorithm.MLDsa65WithECDsaP384
            : CompositeMLDsaAlgorithm.MLDsa87WithECDsaP384;
        bool supported = CompositeMLDsa.IsSupported && CompositeMLDsa.IsAlgorithmSupported(compositeAlg);
#pragma warning restore SYSLIB5006
        Assert.SkipWhen(!supported, $"Native {algorithm} is not supported on this OS runtime.");

        PluginSignatureService service = new();
        PluginSigningKeyPair keyPair = service.GenerateKeyPair(algorithm);
        PluginTrustedKey trustedKey = new(keyPair.KeyId, "streamactions.official", algorithm, keyPair.PublicKeyPem);

        PluginSignatureEnvelope envelope = service.CreateSignedEnvelope(
            "com.example.composite",
            "2.0.0",
            _sampleDigest,
            [new PluginSigningCredential(keyPair.KeyId, algorithm, keyPair.PrivateKeyPem)]);

        PluginSignatureVerificationResult validResult = service.VerifyEnvelope(
            _sampleDigest,
            envelope,
            [trustedKey],
            PluginSignaturePolicy.RequirePqc);

        _ = validResult.IsValid.Should().BeTrue();
        _ = validResult.UsedClassicalFallback.Should().BeFalse();
        _ = validResult.VerifiedKeyId.Should().Be(keyPair.KeyId);
        _ = validResult.VerifiedAlgorithm.Should().Be(algorithm);

        PluginSignatureEnvelope tamperedCatalogEnvelope = envelope with { CatalogUrl = "https://evil.example.com/index.json" };
        PluginSignatureVerificationResult tamperedMetaResult = service.VerifyEnvelope(
            _sampleDigest,
            tamperedCatalogEnvelope,
            [trustedKey],
            PluginSignaturePolicy.RequirePqc);

        _ = tamperedMetaResult.IsValid.Should().BeFalse();
    }

    #endregion NativePqcAlgorithms

    #region AntiDowngradeAndFallbackMatrix

    [Theory]
    [Trait("Member", "VerifyEnvelope")]
    [InlineData(PluginSignatureAlgorithms.Es384)]
    [InlineData(PluginSignatureAlgorithms.Es256)]
    [InlineData(PluginSignatureAlgorithms.Ps384)]
    [InlineData(PluginSignatureAlgorithms.Ps256)]
    public void ClassicalAlgorithmsSignVerifyAndComputeDeterministicKeyId(string algorithm)
    {
        PluginSignatureService service = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));
        PluginSigningKeyPair keyPair = service.GenerateKeyPair(algorithm);

        _ = keyPair.KeyId.Should().HaveLength(64);
        _ = PluginSignatureService.ComputeKeyIdFromPem(keyPair.PublicKeyPem).Should().Be(keyPair.KeyId);

        PluginTrustedKey trustedKey = new(keyPair.KeyId, "publisher.a", algorithm, keyPair.PublicKeyPem);
        PluginSignatureEnvelope envelope = service.CreateSignedEnvelope(
            "com.example.classical",
            "1.0.0",
            _sampleDigest,
            [new PluginSigningCredential(keyPair.KeyId, algorithm, keyPair.PrivateKeyPem)]);

        PluginSignatureVerificationResult result = service.VerifyEnvelope(
            _sampleDigest,
            envelope,
            [trustedKey],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = result.IsValid.Should().BeTrue();
        _ = result.UsedClassicalFallback.Should().BeTrue();
        _ = result.VerifiedKeyId.Should().Be(keyPair.KeyId);
        _ = result.VerifiedAlgorithm.Should().Be(algorithm);
        _ = result.WarningMessage.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [Trait("Member", "VerifyEnvelope")]
    [InlineData(PluginSignatureAlgorithms.MlDsa65)]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa65Es384)]
    public void VerifyEnvelopeEnforcesStrictAntiDowngradeWhenHostSupportsPqc(string pqcAlgorithm)
    {
        PluginSignatureService classicalSigner = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));
        PluginSigningKeyPair es384Key = classicalSigner.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
        PluginSignatureEnvelope classicalEnvelope = classicalSigner.CreateSignedEnvelope(
            "com.example.downgrade",
            "1.0.0",
            _sampleDigest,
            [new PluginSigningCredential(es384Key.KeyId, PluginSignatureAlgorithms.Es384, es384Key.PrivateKeyPem)]);

        string untrustedPqcKeyId = Convert.ToHexStringLower(SHA256.HashData("pqc-untrusted-key"u8));
        PluginSignatureEntry forgedPqcEntry = new(
            untrustedPqcKeyId,
            pqcAlgorithm,
            Convert.ToBase64String("forged-pqc-signature-bytes"u8));

        PluginSignatureEnvelope hybridEnvelope = classicalEnvelope with
        {
            Signatures = [forgedPqcEntry, .. classicalEnvelope.Signatures],
        };

        PluginTrustedKey trustedEs384 = new(es384Key.KeyId, "publisher.a", PluginSignatureAlgorithms.Es384, es384Key.PublicKeyPem);

        // Host reports native PQC support: MUST FAIL CLOSED and never fall back to ES384.
        PluginSignatureService pqcCapableVerifier = new(new StubPqcCapabilities(mlDsaSupported: true, compositeMlDsaSupported: true));
        PluginSignatureVerificationResult result = pqcCapableVerifier.VerifyEnvelope(
            _sampleDigest,
            hybridEnvelope,
            [trustedEs384],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = result.IsValid.Should().BeFalse();
        _ = result.UsedClassicalFallback.Should().BeFalse();
        _ = result.FailureReason.Should().Contain("downgrade");
    }

    [Fact]
    [Trait("Member", "VerifyEnvelope")]
    public void VerifyEnvelopeAllowsControlledFallbackOnNonPqcHostWhenPreferPqcWithFallback()
    {
        PluginSignatureService signer = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));
        PluginSigningKeyPair es384Key = signer.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
        PluginSignatureEnvelope classicalEnvelope = signer.CreateSignedEnvelope(
            "com.example.fallback",
            "1.0.0",
            _sampleDigest,
            [new PluginSigningCredential(es384Key.KeyId, PluginSignatureAlgorithms.Es384, es384Key.PrivateKeyPem)]);

        PluginSignatureEnvelope coSignedEnvelope = classicalEnvelope with
        {
            Signatures =
            [
                new PluginSignatureEntry("pqc-key-1", PluginSignatureAlgorithms.CompositeMlDsa65Es384, Convert.ToBase64String("opaque-pqc-sig"u8)),
                .. classicalEnvelope.Signatures,
            ],
        };

        PluginTrustedKey trustedEs384 = new(es384Key.KeyId, "publisher.a", PluginSignatureAlgorithms.Es384, es384Key.PublicKeyPem);
        PluginSignatureService nonPqcVerifier = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));

        PluginSignatureVerificationResult result = nonPqcVerifier.VerifyEnvelope(
            _sampleDigest,
            coSignedEnvelope,
            [trustedEs384],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = result.IsValid.Should().BeTrue();
        _ = result.UsedClassicalFallback.Should().BeTrue();
        _ = result.VerifiedKeyId.Should().Be(es384Key.KeyId);
        _ = result.VerifiedAlgorithm.Should().Be(PluginSignatureAlgorithms.Es384);
        _ = result.WarningMessage.Should().Contain("classical fallback");
    }

    [Fact]
    [Trait("Member", "VerifyEnvelope")]
    public void VerifyEnvelopeRejectsClassicalOnlyAndNonPqcHostWhenRequirePqc()
    {
        PluginSignatureService signer = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));
        PluginSigningKeyPair es384Key = signer.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
        PluginSignatureEnvelope classicalOnlyEnvelope = signer.CreateSignedEnvelope(
            "com.example.requirepqc",
            "1.0.0",
            _sampleDigest,
            [new PluginSigningCredential(es384Key.KeyId, PluginSignatureAlgorithms.Es384, es384Key.PrivateKeyPem)]);

        PluginTrustedKey trustedEs384 = new(es384Key.KeyId, "publisher.a", PluginSignatureAlgorithms.Es384, es384Key.PublicKeyPem);

        PluginSignatureVerificationResult classicalOnlyResult = signer.VerifyEnvelope(
            _sampleDigest,
            classicalOnlyEnvelope,
            [trustedEs384],
            PluginSignaturePolicy.RequirePqc);

        _ = classicalOnlyResult.IsValid.Should().BeFalse();
        _ = classicalOnlyResult.FailureReason.Should().Contain("RequirePqc");

        PluginSignatureEnvelope coSignedEnvelope = classicalOnlyEnvelope with
        {
            Signatures =
            [
                new PluginSignatureEntry("pqc-key-1", PluginSignatureAlgorithms.MlDsa65, Convert.ToBase64String("opaque-pqc-sig"u8)),
                .. classicalOnlyEnvelope.Signatures,
            ],
        };

        PluginSignatureVerificationResult nonPqcHostResult = signer.VerifyEnvelope(
            _sampleDigest,
            coSignedEnvelope,
            [trustedEs384],
            PluginSignaturePolicy.RequirePqc);

        _ = nonPqcHostResult.IsValid.Should().BeFalse();
        _ = nonPqcHostResult.FailureReason.Should().Contain("RequirePqc");
    }

    #endregion AntiDowngradeAndFallbackMatrix

    #region KeyRotationAndEnvelopeGuards

    [Fact]
    [Trait("Member", "VerifyEnvelope")]
    public void VerifyEnvelopeHandlesKeyRotationRevocationUnknownKeysAndSchemaChecks()
    {
        PluginSignatureService service = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));
        PluginSigningKeyPair oldKey = service.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
        PluginSigningKeyPair newKey = service.GenerateKeyPair(PluginSignatureAlgorithms.Es384);

        PluginSignatureEnvelope multiSignedEnvelope = service.CreateSignedEnvelope(
            "com.example.rotation",
            "1.4.0",
            _sampleDigest,
            [
                new PluginSigningCredential(oldKey.KeyId, PluginSignatureAlgorithms.Es384, oldKey.PrivateKeyPem),
                new PluginSigningCredential(newKey.KeyId, PluginSignatureAlgorithms.Es384, newKey.PrivateKeyPem),
            ]);

        PluginTrustedKey revokedOldKey = new(oldKey.KeyId, "publisher.a", PluginSignatureAlgorithms.Es384, oldKey.PublicKeyPem, IsRevoked: true);
        PluginTrustedKey activeNewKey = new(newKey.KeyId, "publisher.a", PluginSignatureAlgorithms.Es384, newKey.PublicKeyPem, IsRevoked: false);

        // Overlapping keys during rotation: old revoked, new active -> succeeds with newKey.
        PluginSignatureVerificationResult rotatedResult = service.VerifyEnvelope(
            _sampleDigest,
            multiSignedEnvelope,
            [revokedOldKey, activeNewKey],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = rotatedResult.IsValid.Should().BeTrue();
        _ = rotatedResult.VerifiedKeyId.Should().Be(newKey.KeyId);

        // Only revoked key trusted -> rejected.
        PluginSignatureEnvelope oldOnlyEnvelope = service.CreateSignedEnvelope(
            "com.example.rotation",
            "1.4.0",
            _sampleDigest,
            [new PluginSigningCredential(oldKey.KeyId, PluginSignatureAlgorithms.Es384, oldKey.PrivateKeyPem)]);

        PluginSignatureVerificationResult revokedResult = service.VerifyEnvelope(
            _sampleDigest,
            oldOnlyEnvelope,
            [revokedOldKey],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = revokedResult.IsValid.Should().BeFalse();
        _ = revokedResult.FailureReason.Should().Contain("revoked");

        // Unknown key -> rejected.
        PluginSignatureVerificationResult unknownKeyResult = service.VerifyEnvelope(
            _sampleDigest,
            oldOnlyEnvelope,
            [activeNewKey],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = unknownKeyResult.IsValid.Should().BeFalse();
        _ = unknownKeyResult.FailureReason.Should().Contain("not in the trusted");

        // SchemaVersion != 2 -> rejected.
        PluginSignatureVerificationResult badSchemaResult = service.VerifyEnvelope(
            _sampleDigest,
            multiSignedEnvelope with { SchemaVersion = 1 },
            [activeNewKey],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = badSchemaResult.IsValid.Should().BeFalse();
        _ = badSchemaResult.FailureReason.Should().Contain("schema version");

        // Empty signatures -> rejected.
        PluginSignatureVerificationResult emptySigsResult = service.VerifyEnvelope(
            _sampleDigest,
            multiSignedEnvelope with { Signatures = [] },
            [activeNewKey],
            PluginSignaturePolicy.PreferPqcWithFallback);

        _ = emptySigsResult.IsValid.Should().BeFalse();
    }

    [Theory]
    [Trait("Member", "IsSupportedAlgorithmName")]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa65Es384, true, true, false)]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa87Es384, true, true, false)]
    [InlineData(PluginSignatureAlgorithms.MlDsa65, true, true, false)]
    [InlineData(PluginSignatureAlgorithms.MlDsa87, true, true, false)]
    [InlineData(PluginSignatureAlgorithms.Es384, true, false, true)]
    [InlineData(PluginSignatureAlgorithms.Es256, true, false, true)]
    [InlineData(PluginSignatureAlgorithms.Ps384, true, false, true)]
    [InlineData(PluginSignatureAlgorithms.Ps256, true, false, true)]
    [InlineData("RS256", false, false, false)]
    [InlineData(null, false, false, false)]
    public void AlgorithmClassificationHelpersClassifyAccurately(
        string? algorithm,
        bool expectedSupported,
        bool expectedPqcOrHybrid,
        bool expectedClassical)
    {
        _ = PluginSignatureAlgorithms.IsSupportedAlgorithmName(algorithm).Should().Be(expectedSupported);
        _ = PluginSignatureAlgorithms.IsPqcOrHybrid(algorithm).Should().Be(expectedPqcOrHybrid);
        _ = PluginSignatureAlgorithms.IsClassical(algorithm).Should().Be(expectedClassical);
    }

    #endregion KeyRotationAndEnvelopeGuards

    /// <summary>
    /// Deterministic <see cref="IPqcRuntimeCapabilities"/> stub for cross-OS policy and anti-downgrade tests.
    /// </summary>
    /// <param name="mlDsaSupported">Simulated ML-DSA support flag.</param>
    /// <param name="compositeMlDsaSupported">Simulated Composite ML-DSA support flag.</param>
    private sealed class StubPqcCapabilities(bool mlDsaSupported, bool compositeMlDsaSupported) : IPqcRuntimeCapabilities
    {
        /// <inheritdoc/>
        public bool MlKemSupported => false;

        /// <inheritdoc/>
        public bool MlDsaSupported => mlDsaSupported;

        /// <inheritdoc/>
        public bool CompositeMlDsaSupported => compositeMlDsaSupported;

        /// <inheritdoc/>
        public bool SlhDsaSupported => false;
    }
}
