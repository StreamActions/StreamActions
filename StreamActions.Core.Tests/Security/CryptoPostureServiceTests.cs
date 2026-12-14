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
using StreamActions.Core.Security;
using Xunit;

namespace StreamActions.Core.Tests.Security;

/// <summary>
/// Unit tests for <see cref="CryptoPostureService"/> and dynamic root key fingerprint evaluation.
/// </summary>
public sealed class CryptoPostureServiceTests
{
    #region GetPosture

    /// <summary>
    /// Verifies that <see cref="CryptoPostureService.GetPosture"/> reads <see cref="CryptoPostureOptions.RootKeyFingerprintProvider"/>
    /// dynamically for root-key-backed modes and returns <see langword="null"/> for legacy X.509 certificate and unprotected modes.
    /// </summary>
    [Fact]
    [Trait("Member", "GetPosture")]
    public void GetPostureReadsLiveFingerprintForRootKeyModesAndNullForLegacyOrUnprotected()
    {
        string currentFingerprint = new('a', 64);
        StubPqcCapabilities capabilities = new();
        CryptoPostureOptions options = new()
        {
            KeyRingProtectionMode = DataProtectionKeyProtectionMode.Aes256GcmRootKey,
            RootKeyFingerprintProvider = () => currentFingerprint,
        };

        CryptoPostureService service = new(capabilities, options);

        CryptoPostureReport initial = service.GetPosture();
        _ = initial.RootKeyFingerprint.Should().Be(currentFingerprint);

        currentFingerprint = new('b', 64);
        CryptoPostureReport rotated = service.GetPosture();
        _ = rotated.RootKeyFingerprint.Should().Be(currentFingerprint);

        options.KeyRingProtectionMode = DataProtectionKeyProtectionMode.WindowsDpapi;
        CryptoPostureReport dpapi = service.GetPosture();
        _ = dpapi.RootKeyFingerprint.Should().Be(currentFingerprint);

        options.KeyRingProtectionMode = DataProtectionKeyProtectionMode.LegacyX509Certificate;
        CryptoPostureReport legacy = service.GetPosture();
        _ = legacy.RootKeyFingerprint.Should().BeNull();

        options.KeyRingProtectionMode = DataProtectionKeyProtectionMode.Unprotected;
        CryptoPostureReport unprotected = service.GetPosture();
        _ = unprotected.RootKeyFingerprint.Should().BeNull();
    }

    #endregion

    /// <summary>
    /// Stub <see cref="IPqcRuntimeCapabilities"/> implementation for unit tests.
    /// </summary>
    private sealed class StubPqcCapabilities : IPqcRuntimeCapabilities
    {
        /// <inheritdoc />
        public bool MlKemSupported => true;

        /// <inheritdoc />
        public bool MlDsaSupported => true;

        /// <inheritdoc />
        public bool CompositeMlDsaSupported => false;

        /// <inheritdoc />
        public bool SlhDsaSupported => false;
    }
}
