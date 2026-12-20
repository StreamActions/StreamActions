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

namespace StreamActions.Core.Timers;

/// <summary>
/// Provides foreign exchange rate lookups and currency conversions backed by <c>HybridCache</c> and persisted fallback storage.
/// </summary>
public interface ICurrencyExchangeRateService
{
    /// <summary>
    /// Converts <paramref name="amount"/> from <paramref name="sourceCurrency"/> to <paramref name="targetCurrency"/>.
    /// </summary>
    /// <param name="amount">The monetary amount in <paramref name="sourceCurrency"/>.</param>
    /// <param name="sourceCurrency">The source ISO currency code.</param>
    /// <param name="targetCurrency">The target ISO currency code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CurrencyConversionResult"/> containing the converted amount and applied rate.</returns>
    ValueTask<CurrencyConversionResult> ConvertAsync(
        decimal amount,
        string sourceCurrency,
        string targetCurrency,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the exchange rate table keyed by uppercase target currency code relative to <paramref name="baseCurrency"/>.
    /// </summary>
    /// <param name="baseCurrency">The base ISO currency code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only dictionary of target currency codes to decimal rates.</returns>
    ValueTask<IReadOnlyDictionary<string, decimal>> GetRatesAsync(
        string baseCurrency,
        CancellationToken cancellationToken = default);
}
