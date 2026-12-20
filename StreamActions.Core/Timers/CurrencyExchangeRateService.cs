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

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Entities.Configuration;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Timers;

/// <summary>
/// Default <see cref="ICurrencyExchangeRateService"/> fetching daily reference rates via <see cref="ISafeExternalHttpClient"/>,
/// caching results in <see cref="HybridCache"/>, persisting snapshots to <see cref="ICurrencyExchangeRateStore"/>,
/// and falling back to persisted snapshots when HTTP requests fail.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="CurrencyExchangeRateService"/> class.
/// </para>
/// </remarks>
/// <param name="httpClient">Optional safe external HTTP client.</param>
/// <param name="cache">Optional <see cref="HybridCache"/> instance.</param>
/// <param name="store">Optional persisted exchange rate fallback store.</param>
/// <param name="options">Optional configuration options.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger.</param>
[method: ActivatorUtilitiesConstructor]
public sealed partial class CurrencyExchangeRateService(
    ISafeExternalHttpClient? httpClient = null,
    HybridCache? cache = null,
    ICurrencyExchangeRateStore? store = null,
    IOptions<CurrencyExchangeRateOptions>? options = null,
    TimeProvider? timeProvider = null,
    ILogger<CurrencyExchangeRateService>? logger = null) : ICurrencyExchangeRateService
{
    /// <summary>
    /// Shared JSON serializer options for reading and writing persisted rate maps.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Optional SSRF-hardened external HTTP client used to fetch reference exchange rates.
    /// </summary>
    private readonly ISafeExternalHttpClient? _httpClient = httpClient;

    /// <summary>
    /// Optional <see cref="HybridCache"/> storing live exchange rate tables.
    /// </summary>
    private readonly HybridCache? _cache = cache;

    /// <summary>
    /// Optional persistence store used for offline fallback exchange rates.
    /// </summary>
    private readonly ICurrencyExchangeRateStore? _store = store;

    /// <summary>
    /// Configured options controlling upstream URL template, provider name, and TTL.
    /// </summary>
    private readonly CurrencyExchangeRateOptions _options = options?.Value ?? new CurrencyExchangeRateOptions();

    /// <summary>
    /// Time provider driving persistence timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger for exchange rate fetch and fallback diagnostics.
    /// </summary>
    private readonly ILogger<CurrencyExchangeRateService> _logger = logger ?? NullLogger<CurrencyExchangeRateService>.Instance;

    /// <inheritdoc />
    public async ValueTask<CurrencyConversionResult> ConvertAsync(
        decimal amount,
        string sourceCurrency,
        string targetCurrency,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceCurrency);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetCurrency);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedSource = sourceCurrency.Trim().ToUpperInvariant();
        string normalizedTarget = targetCurrency.Trim().ToUpperInvariant();

        if (string.Equals(normalizedSource, normalizedTarget, StringComparison.Ordinal))
        {
            return new CurrencyConversionResult(
                OriginalAmount: amount,
                SourceCurrency: normalizedSource,
                ConvertedAmount: amount,
                TargetCurrency: normalizedTarget,
                ExchangeRate: 1m,
                UsedFallbackCache: false);
        }

        (IReadOnlyDictionary<string, decimal> rates, bool usedFallback) = await this
            .GetRatesWithFallbackInfoAsync(normalizedSource, cancellationToken)
            .ConfigureAwait(false);

        return rates.TryGetValue(normalizedTarget, out decimal rate) && rate > 0m
            ? new CurrencyConversionResult(
                OriginalAmount: amount,
                SourceCurrency: normalizedSource,
                ConvertedAmount: amount * rate,
                TargetCurrency: normalizedTarget,
                ExchangeRate: rate,
                UsedFallbackCache: usedFallback)
            : throw new InvalidOperationException(
            $"Exchange rate from '{normalizedSource}' to '{normalizedTarget}' is unavailable.");
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, decimal>> GetRatesAsync(
        string baseCurrency,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCurrency);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedBase = baseCurrency.Trim().ToUpperInvariant();
        (IReadOnlyDictionary<string, decimal> rates, _) = await this
            .GetRatesWithFallbackInfoAsync(normalizedBase, cancellationToken)
            .ConfigureAwait(false);
        return rates;
    }

    /// <summary>
    /// Resolves exchange rates for <paramref name="normalizedBase"/> using <see cref="HybridCache"/>, live HTTP fetch,
    /// and persisted fallback store on HTTP failure.
    /// </summary>
    /// <param name="normalizedBase">The uppercase normalized base currency code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved rate dictionary and a flag indicating whether the persisted fallback was used.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any HTTP, timeout, or JSON error triggers persisted database fallback lookup.")]
    private async ValueTask<(IReadOnlyDictionary<string, decimal> Rates, bool UsedFallback)> GetRatesWithFallbackInfoAsync(
        string normalizedBase,
        CancellationToken cancellationToken)
    {
        try
        {
            Dictionary<string, decimal> liveRates;
            if (this._cache is not null)
            {
                TimeSpan ttl = this._options.CacheTtl > TimeSpan.Zero
                    ? this._options.CacheTtl
                    : TimeSpan.FromHours(12);
                HybridCacheEntryOptions entryOptions = new()
                {
                    Expiration = ttl,
                    LocalCacheExpiration = ttl,
                };

                string cacheKey = $"countdown-fx:rates:{normalizedBase}";
                liveRates = await this._cache
                    .GetOrCreateAsync(
                        cacheKey,
                        ct => this.FetchAndPersistRatesAsync(normalizedBase, ct),
                        entryOptions,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                liveRates = await this.FetchAndPersistRatesAsync(normalizedBase, cancellationToken).ConfigureAwait(false);
            }

            return (liveRates, false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogLiveFetchFailed(this._logger, normalizedBase, ex);

            if (this._store is not null)
            {
                CurrencyExchangeRateCacheEntry? cached = await this._store
                    .GetByBaseCurrencyAsync(normalizedBase, cancellationToken)
                    .ConfigureAwait(false);
                if (cached is not null)
                {
                    Dictionary<string, decimal>? fallbackRates = DeserializeRates(cached.RatesJson, normalizedBase);
                    if (fallbackRates is not null && fallbackRates.Count > 0)
                    {
                        return (fallbackRates, true);
                    }
                }
            }

            throw new InvalidOperationException(
                $"Unable to fetch or retrieve fallback exchange rates for base currency '{normalizedBase}'.",
                ex);
        }
    }

    /// <summary>
    /// Fetches reference exchange rates over HTTP, parses them invariantly, and persists them to <see cref="_store"/>.
    /// </summary>
    /// <param name="normalizedBase">The uppercase normalized base currency code.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed currency rate map.</returns>
    private async ValueTask<Dictionary<string, decimal>> FetchAndPersistRatesAsync(
        string normalizedBase,
        CancellationToken cancellationToken)
    {
        if (this._httpClient is null)
        {
            throw new InvalidOperationException("No ISafeExternalHttpClient is registered for exchange rate retrieval.");
        }

        string urlTemplate = string.IsNullOrWhiteSpace(this._options.BaseEndpointUrl)
            ? CurrencyExchangeRateOptions.DefaultBaseEndpointUrl
            : this._options.BaseEndpointUrl.Trim();

        string requestUrl = urlTemplate.Contains("{base}", StringComparison.OrdinalIgnoreCase)
            ? urlTemplate.Replace("{base}", Uri.EscapeDataString(normalizedBase), StringComparison.OrdinalIgnoreCase)
            : $"{urlTemplate}{(urlTemplate.Contains('?', StringComparison.Ordinal) ? "&" : "?")}from={Uri.EscapeDataString(normalizedBase)}";

        SafeExternalHttpResponse response = await this._httpClient
            .SendAsync(
                new SafeExternalHttpRequest(
                    Url: requestUrl,
                    Method: HttpMethod.Get,
                    Timeout: this._options.RequestTimeout > TimeSpan.Zero ? this._options.RequestTimeout : TimeSpan.FromSeconds(5)),
                cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Exchange rate endpoint returned HTTP status {response.StatusCode} for '{normalizedBase}'.");
        }

        Dictionary<string, decimal> rates = ParseFrankfurterPayload(response.Body, normalizedBase);
        if (rates.Count == 0)
        {
            throw new InvalidOperationException(
                $"Exchange rate payload for '{normalizedBase}' contained no valid rates.");
        }

        if (this._store is not null)
        {
            CurrencyExchangeRateCacheEntry entry = new()
            {
                BaseCurrency = normalizedBase,
                RatesJson = JsonSerializer.Serialize(rates, _jsonOptions),
                FetchedAtUtc = this._timeProvider.GetUtcNow(),
                ProviderName = string.IsNullOrWhiteSpace(this._options.ProviderName) ? "Frankfurter" : this._options.ProviderName.Trim(),
            };
            await this._store.UpsertAsync(entry, cancellationToken).ConfigureAwait(false);
        }

        return rates;
    }

    /// <summary>
    /// Parses a Frankfurter/ECB JSON payload into an uppercase currency-to-rate dictionary using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <param name="jsonBody">The JSON payload body.</param>
    /// <param name="normalizedBase">The uppercase normalized base currency code.</param>
    /// <returns>The parsed currency rate dictionary.</returns>
    private static Dictionary<string, decimal> ParseFrankfurterPayload(string jsonBody, string normalizedBase)
    {
        if (string.IsNullOrWhiteSpace(jsonBody))
        {
            return [];
        }

        using JsonDocument doc = JsonDocument.Parse(jsonBody);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("rates", out JsonElement ratesElement)
            || ratesElement.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        Dictionary<string, decimal> rates = new(StringComparer.OrdinalIgnoreCase)
        {
            [normalizedBase] = 1m,
        };

        foreach (JsonProperty property in ratesElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name))
            {
                continue;
            }

            if (TryReadDecimal(property.Value, out decimal rate) && rate > 0m)
            {
                rates[property.Name.Trim().ToUpperInvariant()] = rate;
            }
        }

        return rates;
    }

    /// <summary>
    /// Deserializes a persisted <see cref="CurrencyExchangeRateCacheEntry.RatesJson"/> payload.
    /// </summary>
    /// <param name="ratesJson">The persisted JSON string.</param>
    /// <param name="normalizedBase">The uppercase normalized base currency code.</param>
    /// <returns>A dictionary of currency rates, or <see langword="null"/> if invalid.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Corrupted cache JSON should be treated as a cache miss rather than crashing callers.")]
    private static Dictionary<string, decimal>? DeserializeRates(string ratesJson, string normalizedBase)
    {
        if (string.IsNullOrWhiteSpace(ratesJson))
        {
            return null;
        }

        try
        {
            Dictionary<string, decimal>? raw = JsonSerializer.Deserialize<Dictionary<string, decimal>>(ratesJson, _jsonOptions);
            if (raw is null || raw.Count == 0)
            {
                return null;
            }

            Dictionary<string, decimal> normalized = new(StringComparer.OrdinalIgnoreCase)
            {
                [normalizedBase] = 1m,
            };
            foreach (KeyValuePair<string, decimal> kvp in raw)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value > 0m)
                {
                    normalized[kvp.Key.Trim().ToUpperInvariant()] = kvp.Value;
                }
            }

            return normalized;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Extracts a <see cref="decimal"/> value from a JSON number or invariant-culture string token.
    /// </summary>
    /// <param name="element">The JSON element to parse.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the parsed decimal.</param>
    /// <returns><see langword="true"/> if parsing succeeded; otherwise, <see langword="false"/>.</returns>
    private static bool TryReadDecimal(JsonElement element, out decimal value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetDecimal(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            string? text = element.GetString();
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        value = 0m;
        return false;
    }

    /// <summary>
    /// Logs a warning when fetching live currency exchange rates fails and persisted fallback is attempted.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Live currency exchange rate fetch failed for base currency {BaseCurrency}; attempting persisted fallback.")]
    private static partial void LogLiveFetchFailed(ILogger logger, string baseCurrency, Exception exception);
}
