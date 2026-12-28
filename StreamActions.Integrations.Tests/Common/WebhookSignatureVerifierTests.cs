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

using Microsoft.Extensions.Time.Testing;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Common;

public sealed class WebhookSignatureVerifierTests
{
    private const string _testSecret = "whsec_test_signing_secret";
    private static readonly byte[] _testBody = Encoding.UTF8.GetBytes("{\"event\":\"tip\",\"amount\":12.50}");
    private static readonly byte[] _tamperedBody = Encoding.UTF8.GetBytes("{\"event\":\"tip\",\"amount\":999.99}");

    #region VerifyHmacSha256Hex

    [Fact]
    [Trait("Member", "VerifyHmacSha256Hex")]
    public void VerifyHmacSha256Hex_WhenSignatureMatchesWithoutPrefix_ReturnsTrue()
    {
        string signature = ComputeHmacSha256Hex(_testBody, _testSecret);

        bool result = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, _testSecret, signature);

        _ = result.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "VerifyHmacSha256Hex")]
    public void VerifyHmacSha256Hex_WhenSignatureMatchesWithPrefix_ReturnsTrue()
    {
        string signature = "sha256=" + ComputeHmacSha256Hex(_testBody, _testSecret);

        bool result = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, _testSecret, signature, prefix: "sha256=");

        _ = result.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "VerifyHmacSha256Hex")]
    public void VerifyHmacSha256Hex_WhenRequiredPrefixIsMissing_ReturnsFalse()
    {
        string signature = ComputeHmacSha256Hex(_testBody, _testSecret);

        bool result = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, _testSecret, signature, prefix: "sha256=");

        _ = result.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "VerifyHmacSha256Hex")]
    public void VerifyHmacSha256Hex_WhenSignatureUsesUppercaseHex_ReturnsFalse()
    {
        string signature = ComputeHmacSha256Hex(_testBody, _testSecret).ToUpperInvariant();

        bool result = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, _testSecret, signature);

        _ = result.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "VerifyHmacSha256Hex")]
    public void VerifyHmacSha256Hex_WhenBodySecretOrLengthDiffers_ReturnsFalse()
    {
        string signature = ComputeHmacSha256Hex(_testBody, _testSecret);

        _ = WebhookSignatureVerifier.VerifyHmacSha256Hex(_tamperedBody, _testSecret, signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, "wrong_secret", signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, _testSecret, signature[..^2]).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, string.Empty, signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Hex(_testBody, _testSecret, " ").Should().BeFalse();
    }

    #endregion

    #region VerifyHmacSha256Base64

    [Fact]
    [Trait("Member", "VerifyHmacSha256Base64")]
    public void VerifyHmacSha256Base64_WhenSignatureMatches_ReturnsTrue()
    {
        string signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_testSecret), _testBody));

        bool result = WebhookSignatureVerifier.VerifyHmacSha256Base64(_testBody, _testSecret, signature);

        _ = result.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "VerifyHmacSha256Base64")]
    public void VerifyHmacSha256Base64_WhenBodySecretOrLengthDiffers_ReturnsFalse()
    {
        string signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_testSecret), _testBody));

        _ = WebhookSignatureVerifier.VerifyHmacSha256Base64(_tamperedBody, _testSecret, signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Base64(_testBody, "wrong_secret", signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Base64(_testBody, _testSecret, signature + "=").Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacSha256Base64(_testBody, _testSecret, null).Should().BeFalse();
    }

    #endregion

    #region VerifyTimestampedHmacSha256Base64

    [Fact]
    [Trait("Member", "VerifyTimestampedHmacSha256Base64")]
    public void VerifyTimestampedHmacSha256Base64_WhenPayloadMatches_ReturnsTrue()
    {
        const string timestamp = "1735689600";
        byte[] signedPayload = [.. Encoding.UTF8.GetBytes(timestamp + "."), .. _testBody];
        string signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_testSecret), signedPayload));

        bool result = WebhookSignatureVerifier.VerifyTimestampedHmacSha256Base64(_testBody, _testSecret, timestamp, signature);

        _ = result.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "VerifyTimestampedHmacSha256Base64")]
    public void VerifyTimestampedHmacSha256Base64_WhenTimestampBodyOrSecretDiffers_ReturnsFalse()
    {
        const string timestamp = "1735689600";
        byte[] signedPayload = [.. Encoding.UTF8.GetBytes(timestamp + "."), .. _testBody];
        string signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_testSecret), signedPayload));

        _ = WebhookSignatureVerifier.VerifyTimestampedHmacSha256Base64(_testBody, _testSecret, "1735689601", signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyTimestampedHmacSha256Base64(_tamperedBody, _testSecret, timestamp, signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyTimestampedHmacSha256Base64(_testBody, "wrong_secret", timestamp, signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyTimestampedHmacSha256Base64(_testBody, _testSecret, string.Empty, signature).Should().BeFalse();
    }

    #endregion

    #region VerifyHmacMd5Hex

    [Fact]
    [Trait("Member", "VerifyHmacMd5Hex")]
    public void VerifyHmacMd5Hex_WhenSignatureMatches_ReturnsTrue()
    {
        string signature = ComputeHmacMd5Hex(_testBody, _testSecret);

        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex(_testBody, _testSecret, signature).Should().BeTrue();
        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex(_testBody, _testSecret, "md5=" + signature, prefix: "md5=").Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "VerifyHmacMd5Hex")]
    public void VerifyHmacMd5Hex_WhenCasingBodySecretOrLengthDiffers_ReturnsFalse()
    {
        string signature = ComputeHmacMd5Hex(_testBody, _testSecret);

        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex(_testBody, _testSecret, signature.ToUpperInvariant()).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex(_tamperedBody, _testSecret, signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex(_testBody, "wrong_secret", signature).Should().BeFalse();
        _ = WebhookSignatureVerifier.VerifyHmacMd5Hex(_testBody, _testSecret, signature[..^1]).Should().BeFalse();
    }

    #endregion

    #region VerifyStaticToken

    [Theory]
    [InlineData("token-123", "token-123", true)]
    [InlineData("token-123", "token-124", false)]
    [InlineData("token-123", "TOKEN-123", false)]
    [InlineData("token-123", "token-12", false)]
    [InlineData("token-123", "", false)]
    [InlineData("", "token-123", false)]
    [InlineData(null, "token-123", false)]
    [InlineData("token-123", "   ", false)]
    [Trait("Member", "VerifyStaticToken")]
    public void VerifyStaticToken_EvaluatesExactConstantTimeMatch(string? expected, string? provided, bool shouldMatch)
    {
        bool result = WebhookSignatureVerifier.VerifyStaticToken(expected, provided);

        _ = result.Should().Be(shouldMatch);
    }

    #endregion

    #region TryParseTimestamp

    [Fact]
    [Trait("Member", "TryParseTimestamp")]
    public void TryParseTimestamp_WhenUnixSecondsAreValid_ReturnsUtcTimestamp()
    {
        bool parsed = WebhookSignatureVerifier.TryParseTimestamp("1735689600", out DateTimeOffset timestamp);

        _ = parsed.Should().BeTrue();
        _ = timestamp.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1735689600));
    }

    [Fact]
    [Trait("Member", "TryParseTimestamp")]
    public void TryParseTimestamp_WhenIso8601IncludesOffset_ConvertsToUtc()
    {
        bool parsed = WebhookSignatureVerifier.TryParseTimestamp("2025-01-01T02:00:00+02:00", out DateTimeOffset timestamp);

        _ = parsed.Should().BeTrue();
        _ = timestamp.Should().Be(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-timestamp")]
    [InlineData("999999999999999")]
    [Trait("Member", "TryParseTimestamp")]
    public void TryParseTimestamp_WhenInputIsInvalidOrOutOfRange_ReturnsFalse(string? rawTimestamp)
    {
        bool parsed = WebhookSignatureVerifier.TryParseTimestamp(rawTimestamp, out _);

        _ = parsed.Should().BeFalse();
    }

    #endregion

    #region ValidateReplayTimestamp

    [Theory]
    [InlineData(-300, true)]
    [InlineData(0, true)]
    [InlineData(300, true)]
    [InlineData(-301, false)]
    [InlineData(301, false)]
    [Trait("Member", "ValidateReplayTimestamp")]
    public void ValidateReplayTimestamp_WithDefaultFiveMinuteWindow_EnforcesBounds(int offsetSeconds, bool expectedValid)
    {
        DateTimeOffset now = new(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        DateTimeOffset candidate = now.AddSeconds(offsetSeconds);

        bool result = WebhookSignatureVerifier.ValidateReplayTimestamp(candidate, timeProvider);

        _ = result.Should().Be(expectedValid);
    }

    [Fact]
    [Trait("Member", "ValidateReplayTimestamp")]
    public void ValidateReplayTimestamp_WithRawStringFormats_ParsesAndValidatesAgainstFakeTimeProvider()
    {
        DateTimeOffset now = new(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);

        string validUnix = now.AddMinutes(-4).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string staleUnix = now.AddMinutes(-6).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string validIso = now.AddMinutes(4).ToString("O", CultureInfo.InvariantCulture);
        string futureIso = now.AddMinutes(6).ToString("O", CultureInfo.InvariantCulture);

        _ = WebhookSignatureVerifier.ValidateReplayTimestamp(validUnix, timeProvider).Should().BeTrue();
        _ = WebhookSignatureVerifier.ValidateReplayTimestamp(staleUnix, timeProvider).Should().BeFalse();
        _ = WebhookSignatureVerifier.ValidateReplayTimestamp(validIso, timeProvider).Should().BeTrue();
        _ = WebhookSignatureVerifier.ValidateReplayTimestamp(futureIso, timeProvider).Should().BeFalse();
        _ = WebhookSignatureVerifier.ValidateReplayTimestamp("invalid", timeProvider).Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "ValidateReplayTimestamp")]
    public void ValidateReplayTimestamp_WhenMaxSkewIsNegative_ThrowsArgumentOutOfRangeException()
    {
        FakeTimeProvider timeProvider = new(DateTimeOffset.UnixEpoch);

        Action action = () => WebhookSignatureVerifier.ValidateReplayTimestamp(
            DateTimeOffset.UnixEpoch,
            timeProvider,
            TimeSpan.FromSeconds(-1));

        _ = action.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("maxSkew");
    }

    [Fact]
    [Trait("Member", "ValidateReplayTimestamp")]
    public void ValidateReplayTimestamp_WhenTimeProviderIsNull_ThrowsArgumentNullException()
    {
        Action action = () => WebhookSignatureVerifier.ValidateReplayTimestamp(DateTimeOffset.UnixEpoch, null!);

        _ = action.Should().Throw<ArgumentNullException>()
            .WithParameterName("timeProvider");
    }

    #endregion

    private static string ComputeHmacSha256Hex(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Test helper computes expected HMAC-MD5 digest for Patreon webhook verifier tests.")]
    private static string ComputeHmacMd5Hex(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACMD5.HashData(Encoding.UTF8.GetBytes(secret), body));
}
