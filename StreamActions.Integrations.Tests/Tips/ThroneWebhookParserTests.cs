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
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Tips.Throne;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class ThroneWebhookParserTests
{
    private const string _testSeedHex = "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60";

    private const string _testPublicKeyHex = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";

    private static readonly BigInteger _fieldPrime = (BigInteger.One << 255) - 19;

    private static readonly BigInteger _groupOrder =
        (BigInteger.One << 252) + BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);

    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void ThroneWebhookParser_IsDecoratedWithExpectedDocParserAttribute()
    {
        object[] attributes = typeof(ThroneWebhookParser).GetCustomAttributes(typeof(DocParserAttribute), inherit: false);

        DocParserAttribute attribute = attributes.Should().ContainSingle().Which.Should().BeOfType<DocParserAttribute>().Subject;
        _ = attribute.FriendlyName.Should().Be("Throne Webhooks");
        _ = attribute.IssueId.Should().Be(293);
        _ = attribute.Uri.Should().Be("https://help.throne.com/en/articles/15935990-how-do-i-set-up-webhook-integration");
        _ = attribute.Parser.Should().Be("throne/ThroneParser");
    }

    #endregion DocParserAttribute

    #region TryParsePublicKeyHex

    [Fact]
    [Trait("Member", "TryParsePublicKeyHex")]
    public void TryParsePublicKeyHex_WithOfficialSpkiBase64PemAndRawHex_ReturnsCanonicalRawHex()
    {
        string pem = $"-----BEGIN PUBLIC KEY-----\n{ThroneWebhookParser.OfficialPublicKeySpkiBase64}\n-----END PUBLIC KEY-----";

        _ = ThroneWebhookParser.TryParsePublicKeyHex(ThroneWebhookParser.OfficialPublicKeySpkiBase64, out string? fromBase64).Should().BeTrue();
        _ = ThroneWebhookParser.TryParsePublicKeyHex(pem, out string? fromPem).Should().BeTrue();
        _ = ThroneWebhookParser.TryParsePublicKeyHex(ThroneWebhookParser.OfficialPublicKeyHex.ToUpperInvariant(), out string? fromHex).Should().BeTrue();

        _ = fromBase64.Should().Be(ThroneWebhookParser.OfficialPublicKeyHex);
        _ = fromPem.Should().Be(ThroneWebhookParser.OfficialPublicKeyHex);
        _ = fromHex.Should().Be(ThroneWebhookParser.OfficialPublicKeyHex);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-key")]
    [InlineData("-----BEGIN PUBLIC KEY-----\nAAAA")]
    [InlineData("MCowBQYDK2VwAyEA")]
    [Trait("Member", "TryParsePublicKeyHex")]
    public void TryParsePublicKeyHex_WithInvalidKeyInput_ReturnsFalse(string input)
    {
        bool parsed = ThroneWebhookParser.TryParsePublicKeyHex(input, out string? result);

        _ = parsed.Should().BeFalse();
        _ = result.Should().BeNull();
    }

    #endregion TryParsePublicKeyHex

    #region ParseAndVerify

    [Theory]
    [InlineData("gift_purchased", "core.stream.wishlist_gift", "USD", 4999L, "49.99")]
    [InlineData("contribution_purchased", "core.stream.wishlist_contribution", "EUR", 1550L, "15.50")]
    [InlineData("gift_crowdfunded", "core.stream.wishlist_gift", "JPY", 3500L, "3500")]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithValidTimestampedEd25519Signature_ConvertsMinorUnitsAndPreservesEventId(
        string eventType,
        string expectedNormalized,
        string currency,
        long minorUnits,
        string expectedDecimal)
    {
        DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        string timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string json = $$"""
            {
              "event_id": "thr-evt-42",
              "event": "{{eventType}}",
              "data": {
                "buyer_name": "Gifter",
                "message": "Enjoy!",
                "item_name": "Studio Microphone",
                "item_thumbnail_url": "https://cdn.throne.example/mic.png",
                "is_surprise_gift": false,
                "is_anonymous": false,
                "price": {{minorUnits}},
                "currency": "{{currency}}"
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signatureHex = SignTimestamped(timestamp, rawBody);

        ThroneWebhookParseResult result = ThroneWebhookParser.ParseAndVerify(
            rawBody,
            signatureHex,
            timestamp,
            timeProvider,
            _testPublicKeyHex);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Event!.EventId.Should().Be("thr-evt-42");
        _ = result.Event.NormalizedEventType.Should().Be(expectedNormalized);
        _ = result.Event.AmountMinorUnits.Should().Be(minorUnits);
        _ = result.Event.Amount.Should().Be(decimal.Parse(expectedDecimal, CultureInfo.InvariantCulture));
        _ = result.Event.Currency.Should().Be(currency);
        _ = result.Event.ItemName.Should().Be("Studio Microphone");
        _ = result.Event.ItemThumbnailUrl.Should().Be(new Uri("https://cdn.throne.example/mic.png"));
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenSurpriseGiftTrue_MasksItemNameAndOmitsThumbnailUrl()
    {
        DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        string timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string json = """
            {
              "event_id": "thr-surprise-1",
              "event": "gift_purchased",
              "data": {
                "buyer_name": "Secret Admirer",
                "item_name": "Spoiler GPU",
                "item_thumbnail_url": "https://cdn.throne.example/secret-gpu.png",
                "is_surprise_gift": true,
                "amount": 12000,
                "currency": "USD"
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signatureHex = SignTimestamped(timestamp, rawBody);

        ThroneWebhookParseResult result = ThroneWebhookParser.ParseAndVerify(
            rawBody,
            signatureHex,
            timestamp,
            timeProvider,
            _testPublicKeyHex);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Event!.IsSurpriseGift.Should().BeTrue();
        _ = result.Event.ItemName.Should().Be(ThroneWebhookParser.SurpriseGiftMask);
        _ = result.Event.ItemThumbnailUrl.Should().BeNull();
    }

    [Theory]
    [InlineData(-360)]
    [InlineData(360)]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenTimestampOutsideFiveMinuteReplayWindow_ReturnsExpiredTimestamp(int offsetSeconds)
    {
        DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        string staleTimestamp = now.AddSeconds(offsetSeconds).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        byte[] rawBody = Encoding.UTF8.GetBytes("""{"event_id":"1","event":"gift_purchased","data":{"price":100}}""");
        string signatureHex = SignTimestamped(staleTimestamp, rawBody);

        ThroneWebhookParseResult result = ThroneWebhookParser.ParseAndVerify(
            rawBody,
            signatureHex,
            staleTimestamp,
            timeProvider,
            _testPublicKeyHex);

        _ = result.IsValid.Should().BeFalse();
        _ = result.Status.Should().Be(ThroneWebhookParseResult.ThroneWebhookParseStatuses.ExpiredTimestamp);
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenBodyOrSignatureTampered_ReturnsInvalidSignature()
    {
        DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        string timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        byte[] rawBody = Encoding.UTF8.GetBytes("""{"event_id":"1","event":"gift_purchased","data":{"price":100}}""");
        string signatureHex = SignTimestamped(timestamp, rawBody);

        byte[] tamperedBody = Encoding.UTF8.GetBytes("""{"event_id":"1","event":"gift_purchased","data":{"price":999}}""");

        ThroneWebhookParseResult tamperedResult = ThroneWebhookParser.ParseAndVerify(
            tamperedBody,
            signatureHex,
            timestamp,
            timeProvider,
            _testPublicKeyHex);
        ThroneWebhookParseResult badKeyResult = ThroneWebhookParser.ParseAndVerify(
            rawBody,
            signatureHex,
            timestamp,
            timeProvider,
            ThroneWebhookParser.OfficialPublicKeyHex);

        _ = tamperedResult.Status.Should().Be(ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature);
        _ = badKeyResult.Status.Should().Be(ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature);
    }

    #endregion ParseAndVerify

    private static string SignTimestamped(string timestamp, byte[] rawBody)
    {
        byte[] message = [.. Encoding.UTF8.GetBytes(timestamp + "."), .. rawBody];
        byte[] seed = Convert.FromHexString(_testSeedHex);
        return Convert.ToHexStringLower(SignForTest(seed, message));
    }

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
