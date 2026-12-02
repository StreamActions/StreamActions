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
using StreamActions.Core.Moderation;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="UnicodeHomoglyphNormalizer"/>.
/// </summary>
public sealed class UnicodeHomoglyphNormalizerTests
{
    #region Normalize

    [Fact]
    [Trait("Member", "Normalize")]
    public void NormalizePureAsciiReturnsOriginalStringReference()
    {
        const string input = "Hello chat! Check out https://example.com/path?a=1&b=2";

        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().BeSameAs(input);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [Trait("Member", "Normalize")]
    public void NormalizeNullOrEmptyReturnsEmptyString(string? input, string expected)
    {
        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "Normalize")]
    public void NormalizeZeroWidthAndInvisibleFormatCharsStripsAll()
    {
        string input = "b\u200Ba\u200Cn\u200Dn\u200Ee\u200Fd\u2060_\uFEFFw\u00ADo\u034Fr\u180Ed";

        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().Be("banned_word");
    }

    [Theory]
    [InlineData("\u0430\u0435\u043E\u0440\u0441\u0445\u0443\u0456\u0455\u0458\u043A\u043C\u043D\u0442\u0432", "aeopcxyisjkmhtb")]
    [InlineData("\u0410\u0412\u0415\u041A\u041C\u041D\u041E\u0420\u0421\u0422\u0425", "ABEKMHOPCTX")]
    [InlineData("\u03B1\u03B5\u03BF\u03C1\u03BD\u03C4\u03BA\u03B9\u03C9", "aeopvtkiw")]
    [InlineData("\u0391\u0392\u0395\u0396\u0397\u0399\u039A\u039C\u039D\u039F\u03A1\u03A4\u03A5\u03A7", "ABEZHIKMNOPTYX")]
    [Trait("Member", "Normalize")]
    public void NormalizeCyrillicAndGreekLookalikesMapsToAscii(string input, string expected)
    {
        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().Be(expected);
    }

    [Theory]
    [InlineData("\uFF48\uFF54\uFF54\uFF50\uFF53\uFF1A\uFF0F\uFF0F\uFF45\uFF58\uFF41\uFF4D\uFF50\uFF4C\uFF45\uFF0E\uFF43\uFF4F\uFF4D", "https://example.com")]
    [InlineData("\U0001D41A\U0001D41B\U0001D41C \U0001D44E\U0001D44F\U0001D450 \U0001D4B6\U0001D4B7\U0001D4B8 \U0001D552\U0001D553\U0001D554 \U0001D5BA\U0001D5BB\U0001D5BC", "abc abc abc abc abc")]
    [InlineData("\u24D0\u24D1\u24D2 \u24B6\u24B7\u24B8 \u2460\u2461\u2462\u24EA \U0001F150\U0001F151\U0001F152", "abc ABC 1230 ABC")]
    [Trait("Member", "Normalize")]
    public void NormalizeFullWidthMathAndEnclosedAlphanumericsMapsToAscii(string input, string expected)
    {
        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().Be(expected);
    }

    [Theory]
    [InlineData("caf\u00E9", "cafe")]
    [InlineData("e\u0301l\u0301i\u0302t\u0303e\u0308", "elite")]
    [InlineData("s\u0336\u0301p\u0337\u0308a\u0338\u0300m\u0302", "spam")]
    [InlineData("\u0131\u0142\u00F8\u00DF", "iloss")]
    [Trait("Member", "Normalize")]
    public void NormalizeAccentedCombiningMarksAndLatinExtendedMapsToAscii(string input, string expected)
    {
        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "Normalize")]
    public void NormalizeMixedUrlAndWordObfuscationUnmasksObfuscatedUrl()
    {
        string obfuscated = "\uFF48\uFF54\uFF54\uFF50\uFF53://\uFF42\u0430\u0501\u200B\u0441\u043E\u043C\u3002\u03BF\uFF52\u0261/fr\u0435\u0435-\U0001D41B\u24DE\u03C4s";

        string result = UnicodeHomoglyphNormalizer.Normalize(obfuscated);

        _ = result.Should().Be("https://badcom.org/free-bots");
    }

    [Fact]
    [Trait("Member", "Normalize")]
    public void NormalizeLargeInputExceedingStackBufferUsesArrayPoolAndNormalizesCorrectly()
    {
        string segment = "\u0430\u200B\uFF42\u03BF";
        string input = string.Concat(Enumerable.Repeat(segment, 300));
        string expected = string.Concat(Enumerable.Repeat("abo", 300));

        string result = UnicodeHomoglyphNormalizer.Normalize(input);

        _ = result.Should().Be(expected);
    }

    #endregion
}
