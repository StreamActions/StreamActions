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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Timers;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="ICurrencyExchangeRateStore"/>.
/// </summary>
public sealed class CurrencyExchangeRateStore : ICurrencyExchangeRateStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="CurrencyExchangeRateStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public CurrencyExchangeRateStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc />
    public async ValueTask<CurrencyExchangeRateCacheEntry?> GetByBaseCurrencyAsync(
        string baseCurrency,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(baseCurrency))
        {
            return null;
        }

        string normalized = baseCurrency.Trim().ToUpperInvariant();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.CurrencyExchangeRateCacheEntries
                .FirstOrDefaultAsync(x => x.BaseCurrency == normalized, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask UpsertAsync(
        CurrencyExchangeRateCacheEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.BaseCurrency);

        string normalized = entry.BaseCurrency.Trim().ToUpperInvariant();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            CurrencyExchangeRateCacheEntry? existing = await db.CurrencyExchangeRateCacheEntries
                .AsTracking()
                .FirstOrDefaultAsync(x => x.BaseCurrency == normalized, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                _ = db.CurrencyExchangeRateCacheEntries.Add(new CurrencyExchangeRateCacheEntry
                {
                    BaseCurrency = normalized,
                    RatesJson = entry.RatesJson,
                    FetchedAtUtc = entry.FetchedAtUtc,
                    ProviderName = entry.ProviderName,
                });
            }
            else
            {
                existing.RatesJson = entry.RatesJson;
                existing.FetchedAtUtc = entry.FetchedAtUtc;
                existing.ProviderName = entry.ProviderName;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
