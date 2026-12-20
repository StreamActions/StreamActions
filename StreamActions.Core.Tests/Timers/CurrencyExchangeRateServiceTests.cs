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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Timers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Xunit;

namespace StreamActions.Core.Tests.Timers;

/// <summary>
/// Offline unit and Kestrel integration tests for <see cref="CurrencyExchangeRateService"/>.
/// </summary>
public sealed class CurrencyExchangeRateServiceTests
{
    #region ConvertAsync

    /// <summary>
    /// Verifies that converting between matching currencies (case-insensitive) returns the raw amount
    /// with exchange rate <c>1m</c> and makes zero HTTP or persistence store calls.
    /// </summary>
    [Fact]
    [Trait("Member", "ConvertAsync")]
    public async Task ConvertAsyncSameCurrencyCaseInsensitiveReturnsRawAmountWithZeroHttpOrDbCalls()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CountingHttpClient httpClient = new(static _ => throw new InvalidOperationException("HTTP should not be called."));
        InMemoryExchangeRateStore store = new();
        CurrencyExchangeRateService service = new(httpClient, cache: null, store: store);

        CurrencyConversionResult result = await service.ConvertAsync(25.50m, "usd", "USD", ct);

        _ = result.ConvertedAmount.Should().Be(25.50m);
        _ = result.ExchangeRate.Should().Be(1m);
        _ = result.SourceCurrency.Should().Be("USD");
        _ = result.TargetCurrency.Should().Be("USD");
        _ = result.UsedFallbackCache.Should().BeFalse();
        _ = httpClient.CallCount.Should().Be(0);
        _ = store.ReadCount.Should().Be(0);
        _ = store.WriteCount.Should().Be(0);
    }

    /// <summary>
    /// Verifies that <see cref="CurrencyExchangeRateService"/> fetches rates from an ephemeral Kestrel endpoint,
    /// caches them in <see cref="HybridCache"/> across repeated calls, persists them to <see cref="ICurrencyExchangeRateStore"/>,
    /// and falls back to persisted rates when HTTP fails on a cold cache.
    /// </summary>
    [Fact]
    [Trait("Member", "ConvertAsync")]
    public async Task ConvertAsyncKestrelFeedHybridCacheAndFallbackStoreWorksOffline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        int serverRequestCount = 0;
        bool failEndpoint = false;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/latest", (HttpContext ctx) =>
        {
            _ = Interlocked.Increment(ref serverRequestCount);
            if (failEndpoint)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            string from = (ctx.Request.Query["from"].FirstOrDefault() ?? "EUR").ToUpperInvariant();
            return Results.Json(new
            {
                amount = 1.0m,
                @base = from,
                date = "2026-12-19",
                rates = new Dictionary<string, decimal>
                {
                    ["USD"] = 1.20m,
                    ["GBP"] = 0.85m,
                },
            });
        });

        await app.StartAsync(ct);
        string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

        InMemoryExchangeRateStore store = new();
        ServiceCollection sc = new();
        _ = sc.AddHybridCache();
        await using ServiceProvider sp1 = sc.BuildServiceProvider();
        HybridCache cache1 = sp1.GetRequiredService<HybridCache>();

        IOptions<CurrencyExchangeRateOptions> options = Options.Create(new CurrencyExchangeRateOptions
        {
            BaseEndpointUrl = $"{baseUrl}/latest?from={{base}}",
            ProviderName = "KestrelMock",
            CacheTtl = TimeSpan.FromHours(12),
        });

        using HttpClient rawHttp = new();
        KestrelForwardingSafeHttpClient safeHttp = new(rawHttp);

        CurrencyExchangeRateService service = new(safeHttp, cache1, store, options, fakeTime);

        // First call fetches over Kestrel, caches in HybridCache, and persists to store.
        CurrencyConversionResult first = await service.ConvertAsync(10m, "eur", "usd", ct);
        _ = first.ConvertedAmount.Should().Be(12.0m);
        _ = first.ExchangeRate.Should().Be(1.20m);
        _ = first.UsedFallbackCache.Should().BeFalse();
        _ = serverRequestCount.Should().Be(1);
        _ = store.WriteCount.Should().Be(1);

        // Second call hits HybridCache without hitting Kestrel again.
        CurrencyConversionResult cached = await service.ConvertAsync(5m, "EUR", "GBP", ct);
        _ = cached.ConvertedAmount.Should().Be(4.25m);
        _ = serverRequestCount.Should().Be(1);

        // Simulate cold HybridCache + failing HTTP endpoint -> falls back to persisted store entry.
        failEndpoint = true;
        ServiceCollection sc2 = new();
        _ = sc2.AddHybridCache();
        await using ServiceProvider sp2 = sc2.BuildServiceProvider();
        HybridCache coldCache = sp2.GetRequiredService<HybridCache>();

        CurrencyExchangeRateService fallbackService = new(safeHttp, coldCache, store, options, fakeTime);
        CurrencyConversionResult fallback = await fallbackService.ConvertAsync(10m, "EUR", "USD", ct);
        _ = fallback.ConvertedAmount.Should().Be(12.0m);
        _ = fallback.UsedFallbackCache.Should().BeTrue();
        _ = serverRequestCount.Should().Be(2);
    }

    /// <summary>
    /// Verifies invariant-culture numeric parsing under non-US cultures (for example <c>de-DE</c> where comma is decimal separator).
    /// </summary>
    [Fact]
    [Trait("Member", "ConvertAsync")]
    public async Task ConvertAsyncNonUsCurrentCultureParsesInvariantJsonDecimalsCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            CountingHttpClient httpClient = new(_ => new SafeExternalHttpResponse(
                200,
                "{\"amount\":1.0,\"base\":\"JPY\",\"rates\":{\"USD\":\"0.0067\"}}",
                new Dictionary<string, IReadOnlyList<string>>(),
                new Uri("https://rates.example.invalid/latest?from=JPY")));

            CurrencyExchangeRateService service = new(httpClient);
            CurrencyConversionResult result = await service.ConvertAsync(1000m, "jpy", "usd", ct);

            _ = result.ExchangeRate.Should().Be(0.0067m);
            _ = result.ConvertedAmount.Should().Be(6.7m);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    #endregion

    private sealed class CountingHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpResponse> handler)
        : ISafeExternalHttpClient
    {
        public int CallCount { get; private set; }

        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            return ValueTask.FromResult(handler(request));
        }
    }

    private sealed class KestrelForwardingSafeHttpClient(HttpClient client) : ISafeExternalHttpClient
    {
        public async ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            using HttpRequestMessage msg = new(request.Method ?? HttpMethod.Get, new Uri(request.Url));
            using HttpResponseMessage response = await client.SendAsync(msg, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new SafeExternalHttpResponse(
                (int)response.StatusCode,
                body,
                new Dictionary<string, IReadOnlyList<string>>(),
                new Uri(request.Url));
        }
    }

    private sealed class InMemoryExchangeRateStore : ICurrencyExchangeRateStore
    {
        private readonly ConcurrentDictionary<string, CurrencyExchangeRateCacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

        public int ReadCount { get; private set; }

        public int WriteCount { get; private set; }

        public ValueTask<CurrencyExchangeRateCacheEntry?> GetByBaseCurrencyAsync(
            string baseCurrency,
            CancellationToken cancellationToken = default)
        {
            this.ReadCount++;
            _ = this._entries.TryGetValue(baseCurrency.Trim().ToUpperInvariant(), out CurrencyExchangeRateCacheEntry? entry);
            return ValueTask.FromResult(entry);
        }

        public ValueTask UpsertAsync(
            CurrencyExchangeRateCacheEntry entry,
            CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            this._entries[entry.BaseCurrency.Trim().ToUpperInvariant()] = entry;
            return ValueTask.CompletedTask;
        }
    }
}
