/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Common;

/// <summary>
/// Provides constant-time webhook signature verification, static token comparison, and replay timestamp validation.
/// </summary>
public static class WebhookSignatureVerifier
{
    /// <summary>
    /// The minimum supported Unix timestamp in seconds for <see cref="DateTimeOffset.FromUnixTimeSeconds(long)"/>.
    /// </summary>
    private const long _minUnixTimeSeconds = -62135596800L;

    /// <summary>
    /// The maximum supported Unix timestamp in seconds for <see cref="DateTimeOffset.FromUnixTimeSeconds(long)"/>.
    /// </summary>
    private const long _maxUnixTimeSeconds = 253402300799L;

    /// <summary>
    /// Gets the default replay-protection skew window of 5 minutes in either direction.
    /// </summary>
    public static readonly TimeSpan DefaultReplayWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Verifies a lowercase hexadecimal HMAC-SHA256 signature over raw UTF-8 body bytes in constant time.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <param name="providedSignature">The signature supplied in the webhook header.</param>
    /// <param name="prefix">An optional exact prefix required before the hex digest, such as <c>"sha256="</c>.</param>
    /// <returns><see langword="true"/> when the signature matches; otherwise <see langword="false"/>.</returns>
    public static bool VerifyHmacSha256Hex(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? providedSignature,
        string? prefix = null)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(providedSignature))
        {
            return false;
        }

        byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
        byte[] digest = HMACSHA256.HashData(keyBytes, rawBody);
        return VerifyLowerHexDigest(digest, providedSignature, prefix);
    }

    /// <summary>
    /// Verifies a Base64-encoded HMAC-SHA256 signature over raw UTF-8 body bytes in constant time.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <param name="providedSignature">The Base64 signature supplied in the webhook header.</param>
    /// <returns><see langword="true"/> when the signature matches; otherwise <see langword="false"/>.</returns>
    public static bool VerifyHmacSha256Base64(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? providedSignature)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(providedSignature))
        {
            return false;
        }

        byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
        byte[] digest = HMACSHA256.HashData(keyBytes, rawBody);
        string expected = Convert.ToBase64String(digest);
        return FixedTimeEqualsUtf8(expected.AsSpan(), providedSignature.AsSpan());
    }

    /// <summary>
    /// Verifies a Base64-encoded HMAC-SHA256 signature computed over UTF-8 <c>"{timestamp}.{rawBody}"</c> in constant time.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <param name="timestamp">The timestamp header value included in the signed payload.</param>
    /// <param name="providedSignature">The Base64 signature supplied in the webhook header.</param>
    /// <returns><see langword="true"/> when the signature matches; otherwise <see langword="false"/>.</returns>
    public static bool VerifyTimestampedHmacSha256Base64(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? timestamp,
        string? providedSignature)
    {
        if (string.IsNullOrEmpty(secret)
            || string.IsNullOrWhiteSpace(timestamp)
            || string.IsNullOrWhiteSpace(providedSignature))
        {
            return false;
        }

        int timestampByteCount = Encoding.UTF8.GetByteCount(timestamp);
        int payloadLength = timestampByteCount + 1 + rawBody.Length;
        byte[] payloadBuffer = ArrayPool<byte>.Shared.Rent(payloadLength);

        try
        {
            int written = Encoding.UTF8.GetBytes(timestamp.AsSpan(), payloadBuffer.AsSpan(0, timestampByteCount));
            payloadBuffer[written] = (byte)'.';
            rawBody.CopyTo(payloadBuffer.AsSpan(written + 1));

            byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
            byte[] digest = HMACSHA256.HashData(keyBytes, payloadBuffer.AsSpan(0, payloadLength));
            string expected = Convert.ToBase64String(digest);
            return FixedTimeEqualsUtf8(expected.AsSpan(), providedSignature.AsSpan());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payloadBuffer, clearArray: true);
        }
    }

    /// <summary>
    /// Verifies a lowercase hexadecimal HMAC-MD5 signature over raw UTF-8 body bytes in constant time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// HMAC-MD5 is retained exclusively for external Patreon webhook signature compatibility.
    /// </para>
    /// </remarks>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The shared signing secret.</param>
    /// <param name="providedSignature">The signature supplied in the webhook header.</param>
    /// <param name="prefix">An optional exact prefix required before the hex digest.</param>
    /// <returns><see langword="true"/> when the signature matches; otherwise <see langword="false"/>.</returns>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "External Patreon webhooks require HMAC-MD5 lowercase hexadecimal signatures for compatibility.")]
    public static bool VerifyHmacMd5Hex(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? providedSignature,
        string? prefix = null)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(providedSignature))
        {
            return false;
        }

        byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
        byte[] digest = HMACMD5.HashData(keyBytes, rawBody);
        return VerifyLowerHexDigest(digest, providedSignature, prefix);
    }

    /// <summary>
    /// Compares an expected static verification token against a provided token in constant time using UTF-8 encoding.
    /// </summary>
    /// <param name="expectedToken">The configured expected verification token.</param>
    /// <param name="providedToken">The verification token received in the webhook payload or header.</param>
    /// <returns><see langword="true"/> when both tokens are non-whitespace and identical; otherwise <see langword="false"/>.</returns>
    public static bool VerifyStaticToken(string? expectedToken, string? providedToken) => !string.IsNullOrWhiteSpace(expectedToken) && !string.IsNullOrWhiteSpace(providedToken) && FixedTimeEqualsUtf8(expectedToken.AsSpan(), providedToken.AsSpan());

    /// <summary>
    /// Attempts to parse a webhook timestamp formatted as either Unix seconds or an ISO-8601 string.
    /// </summary>
    /// <param name="rawTimestamp">The raw timestamp text.</param>
    /// <param name="timestamp">When this method returns <see langword="true"/>, contains the parsed UTC timestamp.</param>
    /// <returns><see langword="true"/> if parsing succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryParseTimestamp(string? rawTimestamp, out DateTimeOffset timestamp)
    {
        if (string.IsNullOrWhiteSpace(rawTimestamp))
        {
            timestamp = default;
            return false;
        }

        if (long.TryParse(rawTimestamp, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            if (unixSeconds is < _minUnixTimeSeconds or > _maxUnixTimeSeconds)
            {
                timestamp = default;
                return false;
            }

            timestamp = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            return true;
        }

        return DateTimeOffset.TryParse(
            rawTimestamp,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);
    }

    /// <summary>
    /// Validates that <paramref name="timestamp"/> falls within the allowed skew window around <paramref name="timeProvider"/>.
    /// </summary>
    /// <param name="timestamp">The timestamp extracted from the webhook request.</param>
    /// <param name="timeProvider">The clock used to evaluate current UTC time.</param>
    /// <param name="maxSkew">The maximum allowed absolute clock skew. Defaults to <see cref="DefaultReplayWindow"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="timestamp"/> is within the allowed window; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxSkew"/> is negative.</exception>
    public static bool ValidateReplayTimestamp(
        DateTimeOffset timestamp,
        TimeProvider timeProvider,
        TimeSpan? maxSkew = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        TimeSpan window = maxSkew ?? DefaultReplayWindow;
        if (window < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSkew), maxSkew, "Replay skew window must not be negative.");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset earliest = now - DateTimeOffset.MinValue < window ? DateTimeOffset.MinValue : now - window;
        DateTimeOffset latest = DateTimeOffset.MaxValue - now < window ? DateTimeOffset.MaxValue : now + window;
        return timestamp >= earliest && timestamp <= latest;
    }

    /// <summary>
    /// Parses a Unix-seconds or ISO-8601 timestamp string and validates it against the replay window.
    /// </summary>
    /// <param name="rawTimestamp">The raw timestamp text from the webhook request.</param>
    /// <param name="timeProvider">The clock used to evaluate current UTC time.</param>
    /// <param name="maxSkew">The maximum allowed absolute clock skew. Defaults to <see cref="DefaultReplayWindow"/>.</param>
    /// <returns><see langword="true"/> when the timestamp parses cleanly and falls within the allowed window; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxSkew"/> is negative.</exception>
    public static bool ValidateReplayTimestamp(
        string? rawTimestamp,
        TimeProvider timeProvider,
        TimeSpan? maxSkew = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        return TryParseTimestamp(rawTimestamp, out DateTimeOffset timestamp) && ValidateReplayTimestamp(timestamp, timeProvider, maxSkew);
    }

    /// <summary>
    /// Compares a computed digest encoded as lowercase hex against a provided signature with an optional exact prefix.
    /// </summary>
    /// <param name="digest">The computed raw HMAC digest bytes.</param>
    /// <param name="providedSignature">The signature supplied by the caller.</param>
    /// <param name="prefix">An optional exact prefix expected before the lowercase hex digest.</param>
    /// <returns><see langword="true"/> when the prefix and lowercase hex digest match exactly; otherwise <see langword="false"/>.</returns>
    private static bool VerifyLowerHexDigest(byte[] digest, string providedSignature, string? prefix)
    {
        ReadOnlySpan<char> candidate = providedSignature.AsSpan();
        if (!string.IsNullOrEmpty(prefix))
        {
            if (!candidate.StartsWith(prefix.AsSpan(), StringComparison.Ordinal))
            {
                return false;
            }

            candidate = candidate[prefix.Length..];
        }

        string expected = Convert.ToHexStringLower(digest);
        return FixedTimeEqualsUtf8(expected.AsSpan(), candidate);
    }

    /// <summary>
    /// Compares two character spans in UTF-8 byte form using <see cref="CryptographicOperations.FixedTimeEquals"/>.
    /// </summary>
    /// <param name="expected">The expected text value.</param>
    /// <param name="actual">The caller-supplied text value.</param>
    /// <returns><see langword="true"/> when both UTF-8 encodings have equal length and content; otherwise <see langword="false"/>.</returns>
    private static bool FixedTimeEqualsUtf8(ReadOnlySpan<char> expected, ReadOnlySpan<char> actual)
    {
        int expectedByteCount = Encoding.UTF8.GetByteCount(expected);
        int actualByteCount = Encoding.UTF8.GetByteCount(actual);
        byte[] expectedBytes = ArrayPool<byte>.Shared.Rent(expectedByteCount);
        byte[] actualBytes = ArrayPool<byte>.Shared.Rent(actualByteCount);

        try
        {
            int expectedWritten = Encoding.UTF8.GetBytes(expected, expectedBytes.AsSpan(0, expectedByteCount));
            int actualWritten = Encoding.UTF8.GetBytes(actual, actualBytes.AsSpan(0, actualByteCount));
            return CryptographicOperations.FixedTimeEquals(
                expectedBytes.AsSpan(0, expectedWritten),
                actualBytes.AsSpan(0, actualWritten));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(expectedBytes, clearArray: true);
            ArrayPool<byte>.Shared.Return(actualBytes, clearArray: true);
        }
    }
}
