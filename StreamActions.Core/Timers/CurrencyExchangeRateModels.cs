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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Timers;

/// <summary>
/// Configuration options for <see cref="CurrencyExchangeRateService"/>.
/// </summary>
public sealed class CurrencyExchangeRateOptions
{
    /// <summary>
    /// Configuration section name for currency exchange rate options.
    /// </summary>
    public const string SectionName = "CountdownTimers:CurrencyExchange";

    /// <summary>
    /// Default Frankfurter/ECB reference exchange rate URL template containing a <c>{base}</c> currency placeholder.
    /// </summary>
    public const string DefaultBaseEndpointUrl = "https://api.frankfurter.app/latest?from={base}";

    /// <summary>
    /// Gets or sets the HTTP endpoint URL template used to fetch exchange rates for a base currency.
    /// Supports a <c>{base}</c> placeholder replaced with the uppercase ISO currency code.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "URL template contains a {base} currency placeholder prior to substitution.")]
    public string BaseEndpointUrl { get; set; } = DefaultBaseEndpointUrl;

    /// <summary>
    /// Gets or sets the provider name persisted alongside cached exchange rate snapshots.
    /// </summary>
    public string ProviderName { get; set; } = "Frankfurter";

    /// <summary>
    /// Gets or sets the <c>HybridCache</c> time-to-live duration for fetched exchange rate tables.
    /// </summary>
    public TimeSpan CacheTtl { get; set; } = TimeSpan.FromHours(12);

    /// <summary>
    /// Gets or sets the outbound HTTP request timeout.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Represents the result of converting a monetary amount from one currency to another.
/// </summary>
/// <param name="OriginalAmount">The original input amount.</param>
/// <param name="SourceCurrency">The normalized uppercase source ISO currency code.</param>
/// <param name="ConvertedAmount">The converted amount in <paramref name="TargetCurrency"/>.</param>
/// <param name="TargetCurrency">The normalized uppercase target ISO currency code.</param>
/// <param name="ExchangeRate">The exchange rate multiplier applied (<c>1</c> when currencies match).</param>
/// <param name="UsedFallbackCache">Whether the rate was served from the persisted database fallback cache after an HTTP failure.</param>
public sealed record CurrencyConversionResult(
    decimal OriginalAmount,
    string SourceCurrency,
    decimal ConvertedAmount,
    string TargetCurrency,
    decimal ExchangeRate,
    bool UsedFallbackCache);
