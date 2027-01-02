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

using System.Globalization;

namespace StreamActions.Integrations.Tests.Common;

public sealed class CurrencyAmountHelperTests
{
    #region NormalizeCurrencyCode

    [Theory]
    [InlineData(null, "USD")]
    [InlineData("", "USD")]
    [InlineData("   ", "USD")]
    [InlineData(" eur ", "EUR")]
    [InlineData("jpy", "JPY")]
    [Trait("Member", "NormalizeCurrencyCode")]
    public void NormalizeCurrencyCode_ReturnsUppercaseIsoCodeOrDefault(string? input, string expected)
    {
        string result = CurrencyAmountHelper.NormalizeCurrencyCode(input);

        _ = result.Should().Be(expected);
    }

    #endregion

    #region GetMinorUnitDigits

    [Theory]
    [InlineData("JPY", 0)]
    [InlineData("krw", 0)]
    [InlineData("CLP", 0)]
    [InlineData("KWD", 3)]
    [InlineData("bhd", 3)]
    [InlineData("OMR", 3)]
    [InlineData("USD", 2)]
    [InlineData("EUR", 2)]
    [InlineData("GBP", 2)]
    [Trait("Member", "GetMinorUnitDigits")]
    public void GetMinorUnitDigits_ReturnsIsoExponent(string currencyCode, int expectedDigits)
    {
        int result = CurrencyAmountHelper.GetMinorUnitDigits(currencyCode);

        _ = result.Should().Be(expectedDigits);
    }

    #endregion

    #region FromMinorUnits

    [Theory]
    [InlineData(1250, "USD", 12.50)]
    [InlineData(1500, "JPY", 1500)]
    [InlineData(12345, "KWD", 12.345)]
    [InlineData(-500, "EUR", -5.00)]
    [Trait("Member", "FromMinorUnits")]
    public void FromMinorUnits_ScalesAccordingToCurrencyExponent(long minorUnits, string currencyCode, decimal expected)
    {
        decimal result = CurrencyAmountHelper.FromMinorUnits(minorUnits, currencyCode);

        _ = result.Should().Be(expected);
    }

    #endregion

    #region FormatAmount

    [Fact]
    [Trait("Member", "FormatAmount")]
    public void FormatAmount_WhenCurrencyMatchesCulture_UsesCultureCurrencyFormat()
    {
        CultureInfo enUs = CultureInfo.GetCultureInfo("en-US");
        CultureInfo deDe = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo jaJp = CultureInfo.GetCultureInfo("ja-JP");

        _ = CurrencyAmountHelper.FormatAmount(12.50m, "USD", enUs).Should().Be(12.50m.ToString("C2", enUs));
        _ = CurrencyAmountHelper.FormatAmount(12.50m, "EUR", deDe).Should().Be(12.50m.ToString("C2", deDe));
        _ = CurrencyAmountHelper.FormatAmount(1500m, "JPY", jaJp).Should().Be(1500m.ToString("C0", jaJp));
    }

    [Fact]
    [Trait("Member", "FormatAmount")]
    public void FormatAmount_WhenCurrencyDiffersFromCulture_UsesCultureNumberSeparatorsAndIsoCode()
    {
        CultureInfo enUs = CultureInfo.GetCultureInfo("en-US");
        CultureInfo deDe = CultureInfo.GetCultureInfo("de-DE");

        _ = CurrencyAmountHelper.FormatAmount(1500m, "JPY", enUs).Should().Be("1,500 JPY");
        _ = CurrencyAmountHelper.FormatAmount(12.50m, "USD", deDe).Should().Be("12,50 USD");
        _ = CurrencyAmountHelper.FormatAmount(12.345m, "KWD", enUs).Should().Be("12.345 KWD");
    }

    [Fact]
    [Trait("Member", "FormatAmount")]
    public void FormatAmount_WhenCultureIsNull_ThrowsArgumentNullException()
    {
        Action action = () => CurrencyAmountHelper.FormatAmount(10m, "USD", null!);

        _ = action.Should().Throw<ArgumentNullException>()
            .WithParameterName("culture");
    }

    #endregion
}
