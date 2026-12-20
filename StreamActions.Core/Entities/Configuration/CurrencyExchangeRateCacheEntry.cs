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

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Represents a persisted fallback cache entry storing foreign exchange rates relative to a base currency.
/// </summary>
public sealed class CurrencyExchangeRateCacheEntry
{
    /// <summary>
    /// Gets or sets the normalized uppercase ISO base currency code (primary key, max 16 characters).
    /// </summary>
    public string BaseCurrency { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized JSON map of target currency codes to decimal exchange rates.
    /// </summary>
    public string RatesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the UTC timestamp when these exchange rates were fetched.
    /// </summary>
    public DateTimeOffset FetchedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the upstream rate provider name (max 64 characters).
    /// </summary>
    public string ProviderName { get; set; } = string.Empty;
}
