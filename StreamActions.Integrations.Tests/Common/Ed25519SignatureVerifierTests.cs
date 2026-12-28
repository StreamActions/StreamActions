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

using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Common;

public sealed class Ed25519SignatureVerifierTests
{
    private static readonly BigInteger _fieldPrime = (BigInteger.One << 255) - 19;

    private static readonly BigInteger _groupOrder =
        (BigInteger.One << 252) + BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);

    public static TheoryData<string, string, string, string> Rfc8032Vectors => new()
    {
        {
            "TEST 1 (empty message)",
            "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a",
            string.Empty,
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b"
        },
        {
            "TEST 2 (1-byte 0x72)",
            "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c",
            "72",
            "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00"
        },
        {
            "TEST 3 (2-byte 0xaf82)",
            "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025",
            "af82",
            "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a"
        },
        {
            "TEST SHA(abc)",
            "ec172b93ad5e563bf4932c70e1245034c35467ef2efd4d64ebf819683467e2bf",
            "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f",
            "dc2a4459e7369633a52b1bf277839a00201009a3efbf3ecb69bea2186c26b58909351fc9ac90b3ecfdfbc7c66431e0303dca179c138ac17ad9bef1177331a704"
        }
    };

    #region Verify

    [Theory]
    [MemberData(nameof(Rfc8032Vectors))]
    [Trait("Member", "Verify")]
    public void Verify_WithRfc8032OfficialTestVectors_ReturnsTrue(
        string vectorName,
        string publicKeyHex,
        string messageHex,
        string signatureHex)
    {
        byte[] publicKey = Convert.FromHexString(publicKeyHex);
        byte[] message = Convert.FromHexString(messageHex);
        byte[] signature = Convert.FromHexString(signatureHex);

        bool result = Ed25519SignatureVerifier.Verify(publicKey, message, signature);

        _ = result.Should().BeTrue(vectorName);
    }

    [Fact]
    [Trait("Member", "Verify")]
    public void Verify_WhenMessagePublicKeyOrSignatureIsTampered_ReturnsFalse()
    {
        byte[] publicKey = Convert.FromHexString("fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025");
        byte[] message = Convert.FromHexString("af82");
        byte[] signature = Convert.FromHexString("6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a");

        byte[] tamperedMessage = [.. message];
        tamperedMessage[0] ^= 0x01;

        byte[] tamperedKey = [.. publicKey];
        tamperedKey[0] ^= 0x01;

        byte[] tamperedSignature = [.. signature];
        tamperedSignature[0] ^= 0x01;

        _ = Ed25519SignatureVerifier.Verify(publicKey, tamperedMessage, signature).Should().BeFalse();
        _ = Ed25519SignatureVerifier.Verify(tamperedKey, message, signature).Should().BeFalse();
        _ = Ed25519SignatureVerifier.Verify(publicKey, message, tamperedSignature).Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "Verify")]
    public void Verify_WhenSignatureScalarSIsMalleableAtOrAboveGroupOrder_ReturnsFalse()
    {
        byte[] publicKey = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] signature = Convert.FromHexString("e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");

        BigInteger originalS = new(signature.AsSpan(32), isUnsigned: true, isBigEndian: false);
        BigInteger malleableS = originalS + _groupOrder;

        byte[] malleableSignature = [.. signature];
        malleableSignature.AsSpan(32).Clear();
        _ = malleableS.TryWriteBytes(malleableSignature.AsSpan(32), out _, isUnsigned: true, isBigEndian: false);

        _ = Ed25519SignatureVerifier.Verify(publicKey, [], malleableSignature).Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "Verify")]
    public void Verify_WhenLengthsOrPointEncodingsAreNonCanonical_ReturnsFalse()
    {
        byte[] validPublicKey = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] validSignature = Convert.FromHexString("e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");

        byte[] nonCanonicalKey = new byte[32];
        _ = _fieldPrime.TryWriteBytes(nonCanonicalKey, out _, isUnsigned: true, isBigEndian: false);

        byte[] negativeZeroKey = new byte[32];
        negativeZeroKey[0] = 0x01;
        negativeZeroKey[31] = 0x80;

        _ = Ed25519SignatureVerifier.Verify(validPublicKey.AsSpan(0, 31), [], validSignature).Should().BeFalse();
        _ = Ed25519SignatureVerifier.Verify(validPublicKey, [], validSignature.AsSpan(0, 63)).Should().BeFalse();
        _ = Ed25519SignatureVerifier.Verify(nonCanonicalKey, [], validSignature).Should().BeFalse();
        _ = Ed25519SignatureVerifier.Verify(negativeZeroKey, [], validSignature).Should().BeFalse();
    }

    #endregion

    #region VerifyTimestampedHex

    [Fact]
    [Trait("Member", "VerifyTimestampedHex")]
    public void VerifyTimestampedHex_WithRfc8032SeedSignedPayload_VerifiesAndRejectsTampering()
    {
        byte[] rfcTest1Seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        const string expectedPublicKeyHex = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";
        const string timestamp = "1735689600";
        byte[] rawBody = Encoding.UTF8.GetBytes("{\"type\":1}");
        byte[] message = [.. Encoding.UTF8.GetBytes(timestamp + "."), .. rawBody];

        byte[] signatureBytes = SignForTest(rfcTest1Seed, message);
        string signatureHex = Convert.ToHexStringLower(signatureBytes);

        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(expectedPublicKeyHex, timestamp, rawBody, signatureHex).Should().BeTrue();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(expectedPublicKeyHex, "1735689601", rawBody, signatureHex).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(expectedPublicKeyHex, timestamp, Encoding.UTF8.GetBytes("{\"type\":2}"), signatureHex).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex("zz" + expectedPublicKeyHex[2..], timestamp, rawBody, signatureHex).Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(expectedPublicKeyHex, timestamp, rawBody, "not-hex").Should().BeFalse();
        _ = Ed25519SignatureVerifier.VerifyTimestampedHex(expectedPublicKeyHex, timestamp, rawBody, null).Should().BeFalse();
    }

    #endregion

    private static byte[] SignForTest(byte[] seed, byte[] message)
    {
        BigInteger curveD = Mod(BigInteger.Multiply(-121665, BigInteger.ModPow(121666, _fieldPrime - 2, _fieldPrime)));
        BigInteger twoD = Mod(BigInteger.Multiply(2, curveD));
        BigInteger sqrtMinusOne = BigInteger.ModPow(2, (_fieldPrime - 1) / 4, _fieldPrime);
        BigInteger recoverExponent = (_fieldPrime - 5) / 8;

        BigInteger baseY = Mod(BigInteger.Multiply(4, BigInteger.ModPow(5, _fieldPrime - 2, _fieldPrime)));
        BigInteger baseX = RecoverX(baseY, 0, curveD, sqrtMinusOne, recoverExponent);
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) basePoint = (baseX, baseY, BigInteger.One, Mod(baseX * baseY));

        byte[] h = SHA512.HashData(seed);
        byte[] scalarBytes = [.. h[..32]];
        scalarBytes[0] &= 248;
        scalarBytes[31] &= 63;
        scalarBytes[31] |= 64;

        BigInteger secretScalar = new(scalarBytes, isUnsigned: true, isBigEndian: false);
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) publicPoint = ScalarMultiply(basePoint, secretScalar, twoD);
        byte[] publicKey = EncodePoint(publicPoint);

        byte[] rHashInput = [.. h[32..], .. message];
        BigInteger r = new BigInteger(SHA512.HashData(rHashInput), isUnsigned: true, isBigEndian: false) % _groupOrder;
        byte[] rEncoded = EncodePoint(ScalarMultiply(basePoint, r, twoD));

        byte[] kHashInput = [.. rEncoded, .. publicKey, .. message];
        BigInteger k = new BigInteger(SHA512.HashData(kHashInput), isUnsigned: true, isBigEndian: false) % _groupOrder;
        BigInteger s = (r + (k * secretScalar)) % _groupOrder;

        byte[] signature = new byte[64];
        rEncoded.CopyTo(signature.AsSpan(0, 32));
        _ = s.TryWriteBytes(signature.AsSpan(32), out _, isUnsigned: true, isBigEndian: false);
        return signature;
    }

    private static BigInteger RecoverX(BigInteger y, int sign, BigInteger curveD, BigInteger sqrtMinusOne, BigInteger recoverExponent)
    {
        BigInteger y2 = Mod(y * y);
        BigInteger u = Mod(y2 - 1);
        BigInteger v = Mod((curveD * y2) + 1);
        BigInteger v3 = Mod(Mod(v * v) * v);
        BigInteger v7 = Mod(Mod(v3 * v3) * v);
        BigInteger x = Mod(Mod(u * v3) * BigInteger.ModPow(Mod(u * v7), recoverExponent, _fieldPrime));
        if (Mod(v * x * x) != u)
        {
            x = Mod(x * sqrtMinusOne);
        }

        if ((x.IsEven ? 0 : 1) != sign)
        {
            x = _fieldPrime - x;
        }

        return x;
    }

    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) PointAdd(
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) p1,
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) p2,
        BigInteger twoD)
    {
        BigInteger a = Mod((p1.Y - p1.X) * (p2.Y - p2.X));
        BigInteger b = Mod((p1.Y + p1.X) * (p2.Y + p2.X));
        BigInteger c = Mod(p1.T * twoD * p2.T);
        BigInteger d = Mod(p1.Z * 2 * p2.Z);
        BigInteger e = Mod(b - a);
        BigInteger f = Mod(d - c);
        BigInteger g = Mod(d + c);
        BigInteger h = Mod(b + a);
        return (Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) ScalarMultiply(
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) point,
        BigInteger scalar,
        BigInteger twoD)
    {
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) acc = (BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) addend = point;
        BigInteger remaining = scalar;

        while (remaining > BigInteger.Zero)
        {
            if (!remaining.IsEven)
            {
                acc = PointAdd(acc, addend, twoD);
            }

            addend = PointAdd(addend, addend, twoD);
            remaining >>= 1;
        }

        return acc;
    }

    private static byte[] EncodePoint((BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) point)
    {
        BigInteger zInv = BigInteger.ModPow(point.Z, _fieldPrime - 2, _fieldPrime);
        BigInteger x = Mod(point.X * zInv);
        BigInteger y = Mod(point.Y * zInv);
        byte[] output = new byte[32];
        _ = y.TryWriteBytes(output, out _, isUnsigned: true, isBigEndian: false);
        if (!x.IsEven)
        {
            output[31] |= 0x80;
        }

        return output;
    }

    private static BigInteger Mod(BigInteger value)
    {
        BigInteger remainder = value % _fieldPrime;
        return remainder.Sign < 0 ? remainder + _fieldPrime : remainder;
    }
}
