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
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Common;

/// <summary>
/// Pure-managed RFC 8032 section 5.1.7 Ed25519 signature verifier using only built-in .NET cryptography and big-integer primitives.
/// </summary>
public static class Ed25519SignatureVerifier
{
    /// <summary>
    /// The required Ed25519 public key length in bytes.
    /// </summary>
    public const int PublicKeyLength = 32;

    /// <summary>
    /// The required Ed25519 signature length in bytes.
    /// </summary>
    public const int SignatureLength = 64;

    /// <summary>
    /// The prime field modulus <c>p = 2^255 - 19</c>.
    /// </summary>
    private static readonly BigInteger _fieldPrime = (BigInteger.One << 255) - 19;

    /// <summary>
    /// The prime-order subgroup order <c>L = 2^252 + 27742317777372353535851937790883648493</c>.
    /// </summary>
    private static readonly BigInteger _groupOrder =
        (BigInteger.One << 252) + BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);

    /// <summary>
    /// The twisted Edwards curve constant <c>d = -121665 / 121666 mod p</c>.
    /// </summary>
    private static readonly BigInteger _curveD =
        Mod(BigInteger.Multiply(-121665, ModInverse(121666)));

    /// <summary>
    /// Twice the curve constant <c>d</c> modulo <see cref="_fieldPrime"/>.
    /// </summary>
    private static readonly BigInteger _twoCurveD = Mod(BigInteger.Multiply(2, _curveD));

    /// <summary>
    /// The principal square root of <c>-1</c> modulo <see cref="_fieldPrime"/>, computed as <c>2^((p - 1) / 4) mod p</c>.
    /// </summary>
    private static readonly BigInteger _sqrtMinusOne =
        BigInteger.ModPow(2, (_fieldPrime - 1) / 4, _fieldPrime);

    /// <summary>
    /// The exponent <c>(p - 5) / 8</c> used when recovering an <c>x</c>-coordinate from a compressed point.
    /// </summary>
    private static readonly BigInteger _recoverExponent = (_fieldPrime - 5) / 8;

    /// <summary>
    /// The Ed25519 neutral element <c>(0 : 1 : 1 : 0)</c> in extended twisted Edwards coordinates.
    /// </summary>
    private static readonly EdwardsPoint _neutralPoint = new(BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);

    /// <summary>
    /// The Ed25519 base point <c>B</c> with <c>B_y = 4 / 5 mod p</c> and even <c>B_x</c>.
    /// </summary>
    private static readonly EdwardsPoint _basePoint = CreateBasePoint();

    /// <summary>
    /// Verifies an Ed25519 signature over <paramref name="message"/> according to RFC 8032 section 5.1.7.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Enforces a 32-byte public key, 64-byte signature, canonical scalar <c>S &lt; L</c> to reject malleable signatures,
    /// canonical <c>y &lt; p</c> decoding, on-curve validation for both <c>A</c> and <c>R</c>, and constant-time comparison of the
    /// final encoded curve points.
    /// </para>
    /// </remarks>
    /// <param name="publicKey">The 32-byte compressed Ed25519 public key.</param>
    /// <param name="message">The message bytes covered by the signature.</param>
    /// <param name="signature">The 64-byte Ed25519 signature (<c>R || S</c>).</param>
    /// <returns><see langword="true"/> when the signature is valid and canonical; otherwise <see langword="false"/>.</returns>
    public static bool Verify(
        ReadOnlySpan<byte> publicKey,
        ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeyLength || signature.Length != SignatureLength)
        {
            return false;
        }

        ReadOnlySpan<byte> rBytes = signature[..32];
        ReadOnlySpan<byte> sBytes = signature[32..];

        BigInteger scalarS = new(sBytes, isUnsigned: true, isBigEndian: false);
        if (scalarS >= _groupOrder)
        {
            return false;
        }

        if (!TryDecodePoint(publicKey, out EdwardsPoint publicKeyPoint))
        {
            return false;
        }

        if (!TryDecodePoint(rBytes, out EdwardsPoint rPoint))
        {
            return false;
        }

        int hashInputLength = 32 + 32 + message.Length;
        byte[] hashInput = ArrayPool<byte>.Shared.Rent(hashInputLength);
        Span<byte> digest = stackalloc byte[64];

        try
        {
            rBytes.CopyTo(hashInput.AsSpan(0, 32));
            publicKey.CopyTo(hashInput.AsSpan(32, 32));
            message.CopyTo(hashInput.AsSpan(64, message.Length));

            _ = SHA512.HashData(hashInput.AsSpan(0, hashInputLength), digest);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(hashInput, clearArray: true);
        }

        BigInteger scalarK = new BigInteger(digest, isUnsigned: true, isBigEndian: false) % _groupOrder;
        EdwardsPoint leftSide = ScalarMultiply(_basePoint, scalarS);
        EdwardsPoint rightSide = PointAdd(rPoint, ScalarMultiply(publicKeyPoint, scalarK));

        Span<byte> leftEncoded = stackalloc byte[PublicKeyLength];
        Span<byte> rightEncoded = stackalloc byte[PublicKeyLength];
        EncodePoint(leftSide, leftEncoded);
        EncodePoint(rightSide, rightEncoded);

        return CryptographicOperations.FixedTimeEquals(leftEncoded, rightEncoded);
    }

    /// <summary>
    /// Verifies a hex-encoded Ed25519 signature over UTF-8 <c>"{timestamp}.{rawBody}"</c>.
    /// </summary>
    /// <param name="publicKeyHex">The 64-character hexadecimal Ed25519 public key.</param>
    /// <param name="timestamp">The timestamp string prepended before <c>'.'</c> and <paramref name="rawBody"/>.</param>
    /// <param name="rawBody">The raw request body bytes.</param>
    /// <param name="signatureHex">The 128-character hexadecimal Ed25519 signature.</param>
    /// <returns><see langword="true"/> when inputs are well-formed hex and the signature verifies; otherwise <see langword="false"/>.</returns>
    public static bool VerifyTimestampedHex(
        string? publicKeyHex,
        string? timestamp,
        ReadOnlySpan<byte> rawBody,
        string? signatureHex)
    {
        if (string.IsNullOrWhiteSpace(publicKeyHex)
            || string.IsNullOrWhiteSpace(timestamp)
            || string.IsNullOrWhiteSpace(signatureHex))
        {
            return false;
        }

        if (publicKeyHex.Length != PublicKeyLength * 2 || signatureHex.Length != SignatureLength * 2)
        {
            return false;
        }

        if (!IsHexString(publicKeyHex.AsSpan()) || !IsHexString(signatureHex.AsSpan()))
        {
            return false;
        }

        byte[] publicKeyBytes = Convert.FromHexString(publicKeyHex);
        byte[] signatureBytes = Convert.FromHexString(signatureHex);
        int timestampByteCount = Encoding.UTF8.GetByteCount(timestamp);
        int messageLength = timestampByteCount + 1 + rawBody.Length;
        byte[] messageBuffer = ArrayPool<byte>.Shared.Rent(messageLength);

        try
        {
            int written = Encoding.UTF8.GetBytes(timestamp.AsSpan(), messageBuffer.AsSpan(0, timestampByteCount));
            messageBuffer[written] = (byte)'.';
            rawBody.CopyTo(messageBuffer.AsSpan(written + 1));

            return Verify(publicKeyBytes, messageBuffer.AsSpan(0, messageLength), signatureBytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(messageBuffer, clearArray: true);
        }
    }

    /// <summary>
    /// Represents a curve point in extended twisted Edwards coordinates <c>(X : Y : Z : T)</c>.
    /// </summary>
    /// <param name="X">The projective X coordinate.</param>
    /// <param name="Y">The projective Y coordinate.</param>
    /// <param name="Z">The projective Z coordinate.</param>
    /// <param name="T">The extended T coordinate satisfying <c>X * Y = T * Z (mod p)</c>.</param>
    private readonly record struct EdwardsPoint(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    /// <summary>
    /// Constructs the RFC 8032 Ed25519 base point <c>B</c>.
    /// </summary>
    /// <returns>The base point in extended twisted Edwards coordinates.</returns>
    private static EdwardsPoint CreateBasePoint()
    {
        BigInteger baseY = Mod(BigInteger.Multiply(4, ModInverse(5)));
        return !TryRecoverX(baseY, xSign: 0, out BigInteger baseX)
            ? throw new InvalidOperationException("Failed to derive the Ed25519 base point.")
            : new(baseX, baseY, BigInteger.One, Mod(BigInteger.Multiply(baseX, baseY)));
    }

    /// <summary>
    /// Decodes a canonical 32-byte compressed Ed25519 point and verifies it lies on the curve.
    /// </summary>
    /// <param name="encoded">The 32-byte compressed curve point.</param>
    /// <param name="point">When this method returns <see langword="true"/>, contains the decoded extended point.</param>
    /// <returns><see langword="true"/> when the encoding is canonical and lies on the curve; otherwise <see langword="false"/>.</returns>
    private static bool TryDecodePoint(ReadOnlySpan<byte> encoded, out EdwardsPoint point)
    {
        if (encoded.Length != PublicKeyLength)
        {
            point = default;
            return false;
        }

        Span<byte> yBytes = stackalloc byte[PublicKeyLength];
        encoded.CopyTo(yBytes);
        int xSign = (yBytes[31] >> 7) & 1;
        yBytes[31] &= 0x7F;

        BigInteger y = new(yBytes, isUnsigned: true, isBigEndian: false);
        if (y >= _fieldPrime)
        {
            point = default;
            return false;
        }

        if (!TryRecoverX(y, xSign, out BigInteger x))
        {
            point = default;
            return false;
        }

        point = new(x, y, BigInteger.One, Mod(BigInteger.Multiply(x, y)));
        return true;
    }

    /// <summary>
    /// Recovers the curve <c>x</c>-coordinate from a canonical <c>y</c>-coordinate and sign bit per RFC 8032 section 5.1.3.
    /// </summary>
    /// <param name="y">The canonical field element <c>y</c>.</param>
    /// <param name="xSign">The expected least-significant bit of <c>x</c> (0 or 1).</param>
    /// <param name="x">When this method returns <see langword="true"/>, contains the recovered <c>x</c>-coordinate.</param>
    /// <returns><see langword="true"/> when a valid on-curve <c>x</c> exists with a canonical sign; otherwise <see langword="false"/>.</returns>
    private static bool TryRecoverX(BigInteger y, int xSign, out BigInteger x)
    {
        BigInteger ySquared = Mod(BigInteger.Multiply(y, y));
        BigInteger u = Mod(ySquared - BigInteger.One);
        BigInteger v = Mod(BigInteger.Multiply(_curveD, ySquared) + BigInteger.One);

        if (v.IsZero)
        {
            x = BigInteger.Zero;
            return false;
        }

        BigInteger vCubed = Mod(BigInteger.Multiply(Mod(BigInteger.Multiply(v, v)), v));
        BigInteger vSeventh = Mod(BigInteger.Multiply(Mod(BigInteger.Multiply(vCubed, vCubed)), v));
        BigInteger uvCubed = Mod(BigInteger.Multiply(u, vCubed));
        BigInteger uvSeventh = Mod(BigInteger.Multiply(u, vSeventh));

        BigInteger candidateX = Mod(BigInteger.Multiply(uvCubed, BigInteger.ModPow(uvSeventh, _recoverExponent, _fieldPrime)));
        BigInteger check = Mod(BigInteger.Multiply(v, BigInteger.Multiply(candidateX, candidateX)));

        if (check != u)
        {
            if (check == Mod(-u))
            {
                candidateX = Mod(BigInteger.Multiply(candidateX, _sqrtMinusOne));
            }
            else
            {
                x = BigInteger.Zero;
                return false;
            }
        }

        if (candidateX.IsZero && xSign == 1)
        {
            x = BigInteger.Zero;
            return false;
        }

        int currentSign = candidateX.IsEven ? 0 : 1;
        x = currentSign != xSign ? _fieldPrime - candidateX : candidateX;
        return true;
    }

    /// <summary>
    /// Encodes an extended twisted Edwards point into its 32-byte RFC 8032 compressed representation.
    /// </summary>
    /// <param name="point">The point to encode.</param>
    /// <param name="destination">A 32-byte output span.</param>
    private static void EncodePoint(EdwardsPoint point, Span<byte> destination)
    {
        BigInteger zInverse = ModInverse(point.Z);
        BigInteger x = Mod(BigInteger.Multiply(point.X, zInverse));
        BigInteger y = Mod(BigInteger.Multiply(point.Y, zInverse));

        destination.Clear();
        _ = y.TryWriteBytes(destination, out _, isUnsigned: true, isBigEndian: false);
        if (!x.IsEven)
        {
            destination[31] |= 0x80;
        }
    }

    /// <summary>
    /// Adds two extended twisted Edwards points using the complete unified formula from RFC 8032 section 5.1.4.
    /// </summary>
    /// <param name="first">The first point.</param>
    /// <param name="second">The second point.</param>
    /// <returns>The sum <c>first + second</c>.</returns>
    private static EdwardsPoint PointAdd(EdwardsPoint first, EdwardsPoint second)
    {
        BigInteger a = Mod(BigInteger.Multiply(first.Y - first.X, second.Y - second.X));
        BigInteger b = Mod(BigInteger.Multiply(first.Y + first.X, second.Y + second.X));
        BigInteger c = Mod(BigInteger.Multiply(BigInteger.Multiply(first.T, _twoCurveD), second.T));
        BigInteger d = Mod(BigInteger.Multiply(BigInteger.Multiply(first.Z, 2), second.Z));
        BigInteger e = Mod(b - a);
        BigInteger f = Mod(d - c);
        BigInteger g = Mod(d + c);
        BigInteger h = Mod(b + a);

        return new(
            Mod(BigInteger.Multiply(e, f)),
            Mod(BigInteger.Multiply(g, h)),
            Mod(BigInteger.Multiply(f, g)),
            Mod(BigInteger.Multiply(e, h)));
    }

    /// <summary>
    /// Computes <c>[scalar]point</c> using double-and-add over the bits of a non-negative scalar.
    /// </summary>
    /// <param name="point">The curve point to multiply.</param>
    /// <param name="scalar">The non-negative scalar multiplier.</param>
    /// <returns>The resulting curve point.</returns>
    private static EdwardsPoint ScalarMultiply(EdwardsPoint point, BigInteger scalar)
    {
        EdwardsPoint accumulator = _neutralPoint;
        EdwardsPoint addend = point;
        BigInteger remaining = scalar;

        while (remaining > BigInteger.Zero)
        {
            if (!remaining.IsEven)
            {
                accumulator = PointAdd(accumulator, addend);
            }

            addend = PointAdd(addend, addend);
            remaining >>= 1;
        }

        return accumulator;
    }

    /// <summary>
    /// Reduces <paramref name="value"/> into the canonical range <c>[0, p - 1]</c>.
    /// </summary>
    /// <param name="value">The integer value to reduce.</param>
    /// <returns>The canonical representative modulo <see cref="_fieldPrime"/>.</returns>
    private static BigInteger Mod(BigInteger value)
    {
        BigInteger remainder = value % _fieldPrime;
        return remainder.Sign < 0 ? remainder + _fieldPrime : remainder;
    }

    /// <summary>
    /// Computes the multiplicative inverse of a nonzero field element modulo <see cref="_fieldPrime"/>.
    /// </summary>
    /// <param name="value">The field element to invert.</param>
    /// <returns>The multiplicative inverse modulo <see cref="_fieldPrime"/>.</returns>
    private static BigInteger ModInverse(BigInteger value) =>
        BigInteger.ModPow(Mod(value), _fieldPrime - 2, _fieldPrime);

    /// <summary>
    /// Determines whether every character in <paramref name="span"/> is an ASCII hexadecimal digit.
    /// </summary>
    /// <param name="span">The character span to validate.</param>
    /// <returns><see langword="true"/> if every character is in <c>[0-9a-fA-F]</c>; otherwise <see langword="false"/>.</returns>
    private static bool IsHexString(ReadOnlySpan<char> span)
    {
        foreach (char character in span)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
