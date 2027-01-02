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

namespace StreamActions.Integrations.Common;

/// <summary>
/// Provides ISO-4217 currency code normalization, minor-unit conversion, and culture-aware amount formatting.
/// </summary>
public static class CurrencyAmountHelper
{
    /// <summary>
    /// The fallback ISO-4217 currency code applied when input is null or whitespace.
    /// </summary>
    public const string DefaultCurrencyCode = "USD";

    /// <summary>
    /// Normalizes an ISO-4217 currency code by trimming whitespace and converting to uppercase invariant form.
    /// </summary>
    /// <param name="currencyCode">The raw currency code, or <see langword="null"/> to fall back to <see cref="DefaultCurrencyCode"/>.</param>
    /// <returns>The normalized uppercase currency code, or <see cref="DefaultCurrencyCode"/> when input is blank.</returns>
    public static string NormalizeCurrencyCode(string? currencyCode) =>
        string.IsNullOrWhiteSpace(currencyCode)
            ? DefaultCurrencyCode
            : currencyCode.Trim().ToUpperInvariant();

    /// <summary>
    /// Returns the ISO-4217 minor-unit decimal digit count for <paramref name="currencyCode"/>.
    /// </summary>
    /// <param name="currencyCode">The ISO-4217 currency code.</param>
    /// <returns><c>0</c> for zero-decimal currencies, <c>3</c> for three-decimal currencies, and <c>2</c> otherwise.</returns>
    public static int GetMinorUnitDigits(string? currencyCode)
    {
        string normalized = NormalizeCurrencyCode(currencyCode);
        return normalized switch
        {
            "BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KRW" or "KMF" or "PYG" or "RWF" or "UGX" or "UYI" or "VND" or "VUV" or "XAF" or "XOF" or "XPF" => 0,
            "BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" => 3,
            _ => 2
        };
    }

    /// <summary>
    /// Converts an integer amount expressed in minor currency units (for example, cents or yen) into a <see cref="decimal"/>.
    /// </summary>
    /// <param name="minorUnits">The integer amount in minor currency units.</param>
    /// <param name="currencyCode">The ISO-4217 currency code controlling decimal scaling.</param>
    /// <returns>The scaled decimal amount.</returns>
    public static decimal FromMinorUnits(long minorUnits, string? currencyCode)
    {
        int digits = GetMinorUnitDigits(currencyCode);
        decimal divisor = digits switch
        {
            0 => 1m,
            3 => 1000m,
            _ => 100m
        };

        return minorUnits / divisor;
    }

    /// <summary>
    /// Formats a monetary amount using the supplied <paramref name="culture"/> without mislabeling foreign currencies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <paramref name="culture"/> represents a specific region whose ISO currency symbol matches <paramref name="currencyCode"/>,
    /// standard currency formatting (<c>"C"</c>) is used with the ISO minor-unit digit count. Otherwise, the number is formatted
    /// with the culture's grouping and decimal separators followed by the normalized ISO-4217 currency code.
    /// </para>
    /// </remarks>
    /// <param name="amount">The monetary amount to format.</param>
    /// <param name="currencyCode">The ISO-4217 currency code.</param>
    /// <param name="culture">The target display culture.</param>
    /// <returns>The formatted currency string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="culture"/> is <see langword="null"/>.</exception>
    public static string FormatAmount(decimal amount, string? currencyCode, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        string normalizedCode = NormalizeCurrencyCode(currencyCode);
        int digits = GetMinorUnitDigits(normalizedCode);

        if (MatchesCultureCurrency(culture, normalizedCode))
        {
            string format = string.Concat("C", digits.ToString(CultureInfo.InvariantCulture));
            return amount.ToString(format, culture);
        }

        string numberFormat = string.Concat("N", digits.ToString(CultureInfo.InvariantCulture));
        return string.Concat(amount.ToString(numberFormat, culture), " ", normalizedCode);
    }

    /// <summary>
    /// Checks whether a specific culture's regional ISO currency symbol matches <paramref name="normalizedCode"/>.
    /// </summary>
    /// <param name="culture">The culture to inspect.</param>
    /// <param name="normalizedCode">The normalized uppercase ISO-4217 code.</param>
    /// <returns><see langword="true"/> when the culture is specific and its region uses the same currency; otherwise <see langword="false"/>.</returns>
    private static bool MatchesCultureCurrency(CultureInfo culture, string normalizedCode)
    {
        if (culture.IsNeutralCulture || string.IsNullOrEmpty(culture.Name))
        {
            return false;
        }

        try
        {
            RegionInfo region = new(culture.Name);
            return string.Equals(region.ISOCurrencySymbol, normalizedCode, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
