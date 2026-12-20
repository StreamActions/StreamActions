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

using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Core.Timers;

/// <summary>
/// Persistence store for cached currency exchange rate snapshots used as an offline fallback.
/// </summary>
public interface ICurrencyExchangeRateStore
{
    /// <summary>
    /// Retrieves the persisted exchange rate snapshot for <paramref name="baseCurrency"/>.
    /// </summary>
    /// <param name="baseCurrency">The base ISO currency code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The cached <see cref="CurrencyExchangeRateCacheEntry"/> if found; otherwise, <see langword="null"/>.</returns>
    ValueTask<CurrencyExchangeRateCacheEntry?> GetByBaseCurrencyAsync(
        string baseCurrency,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a persisted exchange rate snapshot for a base currency.
    /// </summary>
    /// <param name="entry">The exchange rate cache entry to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous save operation.</returns>
    ValueTask UpsertAsync(
        CurrencyExchangeRateCacheEntry entry,
        CancellationToken cancellationToken = default);
}
