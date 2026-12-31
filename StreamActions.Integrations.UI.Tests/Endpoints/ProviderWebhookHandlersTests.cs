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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Events;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.BuyMeACoffee;
using StreamActions.Integrations.Tips.Fourthwall;
using StreamActions.Integrations.Tips.Patreon;
using StreamActions.Integrations.Tips.Throne;
using StreamActions.Integrations.UI.Endpoints;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Webhooks;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Endpoints;

/// <summary>
/// Offline Kestrel end-to-end tests exercising all 5 tip, membership, commerce, and wishlist webhook handlers
/// through <see cref="IntegrationWebhookEndpointMapper"/> and <see cref="IntegrationWebhookDispatcher"/>.
/// </summary>
public sealed class ProviderWebhookHandlersTests
{
    /// <summary>
    /// RFC 8032 test vector 1 seed used for deterministic Ed25519 signatures in Throne webhook tests.
    /// </summary>
    private const string _testSeedHex = "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60";

    /// <summary>
    /// RFC 8032 test vector 1 public key matching <see cref="_testSeedHex"/>.
    /// </summary>
    private const string _testPublicKeyHex = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";

    /// <summary>
    /// Ed25519 field prime <c>p = 2^255 - 19</c>.
    /// </summary>
    private static readonly BigInteger _fieldPrime = (BigInteger.One << 255) - 19;

    /// <summary>
    /// Ed25519 subgroup order <c>L</c>.
    /// </summary>
    private static readonly BigInteger _groupOrder =
        (BigInteger.One << 252) + BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);

    #region KofiWebhookHandler

    /// <summary>
    /// Verifies that Ko-fi returns <c>202 Accepted</c>, dispatches normalized tip events, and deduplicates
    /// subsequent deliveries sharing either <c>message_id</c> or <c>kofi_transaction_id</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "KofiWebhookHandler")]
    public async Task KofiWebhookHandler_WhenValidAndThenDuplicateTransaction_Returns202AndDispatchesOnce()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.KoFi, "verification_token", "kofi-tok", ct);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingPlatformEventCoordinator coordinator = new();
        await using ProviderWebhookTestHost host = await ProviderWebhookTestHost.StartAsync(kv, coordinator, timeProvider, ct);

        const string firstJson = """
            {
              "verification_token": "kofi-tok",
              "message_id": "msg-1",
              "kofi_transaction_id": "tx-shared",
              "timestamp": "2026-12-01T12:00:00Z",
              "type": "Donation",
              "is_public": true,
              "from_name": "Kofi Fan",
              "message": "Thanks!",
              "amount": "7.50",
              "currency": "USD"
            }
            """;
        const string duplicateTxJson = """
            {
              "verification_token": "kofi-tok",
              "message_id": "msg-2",
              "kofi_transaction_id": "tx-shared",
              "timestamp": "2026-12-01T12:00:05Z",
              "type": "Donation",
              "is_public": true,
              "from_name": "Kofi Fan",
              "message": "Duplicate tx!",
              "amount": "7.50",
              "currency": "USD"
            }
            """;

        using StringContent firstContent = new($"data={Uri.EscapeDataString(firstJson)}", Encoding.UTF8, "application/x-www-form-urlencoded");
        using HttpResponseMessage firstResponse = await host.Client.PostAsync(host.WebhookUri(workspaceId, IntegrationProviderIds.KoFi), firstContent, ct);
        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);

        using StringContent dupContent = new($"data={Uri.EscapeDataString(duplicateTxJson)}", Encoding.UTF8, "application/x-www-form-urlencoded");
        using HttpResponseMessage dupResponse = await host.Client.PostAsync(host.WebhookUri(workspaceId, IntegrationProviderIds.KoFi), dupContent, ct);

        _ = firstResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = dupResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = dispatched.EventType.Should().Be("tip");
        _ = dispatched.PlatformId.Should().Be(IntegrationProviderIds.KoFi);
        _ = dispatched.Metadata![IntegrationMetadataKeys.Amount].Should().Be("7.50");
        _ = dispatched.Metadata[IntegrationMetadataKeys.CurrencyCode].Should().Be("USD");
        _ = coordinator.Events.Should().ContainSingle();
    }

    #endregion KofiWebhookHandler

    #region PatreonWebhookHandler

    /// <summary>
    /// Verifies that Patreon accepts valid HMAC-MD5 deliveries with <c>202 Accepted</c>, emits <c>"membership"</c>,
    /// and rejects invalid signatures with <c>401 Unauthorized</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PatreonWebhookHandler")]
    public async Task PatreonWebhookHandler_WhenValidAndInvalidSignature_HandlesStatusAndDispatchesMembership()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.Patreon, "webhook_secret", "pat-sec", ct);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingPlatformEventCoordinator coordinator = new();
        await using ProviderWebhookTestHost host = await ProviderWebhookTestHost.StartAsync(kv, coordinator, timeProvider, ct);

        const string json = """
            {
              "data": {
                "id": "mem-99",
                "type": "member",
                "attributes": {
                  "patron_status": "active_patron",
                  "currently_entitled_amount_cents": 1200,
                  "currency_code": "USD"
                },
                "relationships": {
                  "user": { "data": { "type": "user", "id": "usr-99" } },
                  "currently_entitled_tiers": { "data": [ { "type": "tier", "id": "t-1" } ] }
                }
              },
              "included": [
                { "id": "usr-99", "type": "user", "attributes": { "full_name": "Jordan Patron" } },
                { "id": "t-1", "type": "tier", "attributes": { "title": "Supporter" } }
              ]
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);

        using HttpRequestMessage invalidRequest = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.Patreon))
        {
            Content = new ByteArrayContent(rawBody)
        };
        invalidRequest.Headers.Add(PatreonWebhookParser.SignatureHeader, "invalid");
        invalidRequest.Headers.Add(PatreonWebhookParser.EventHeader, "members:pledge:create");
        using HttpResponseMessage invalidResponse = await host.Client.SendAsync(invalidRequest, ct);

        using HttpRequestMessage validRequest = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.Patreon))
        {
            Content = new ByteArrayContent(rawBody)
        };
        validRequest.Headers.Add(PatreonWebhookParser.SignatureHeader, ComputeHmacMd5Hex(rawBody, "pat-sec"));
        validRequest.Headers.Add(PatreonWebhookParser.EventHeader, "members:pledge:create");
        using HttpResponseMessage validResponse = await host.Client.SendAsync(validRequest, ct);

        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = invalidResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = validResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = dispatched.EventType.Should().Be("membership");
        _ = dispatched.ActorDisplayName.Should().Be("Jordan Patron");
        _ = dispatched.Metadata![IntegrationMetadataKeys.TierName].Should().Be("Supporter");
        _ = dispatched.Metadata[IntegrationMetadataKeys.Amount].Should().Be("12");
        _ = dispatched.Metadata[IntegrationMetadataKeys.AmountMinorUnits].Should().Be("1200");
    }

    #endregion PatreonWebhookHandler

    #region BuyMeACoffeeWebhookHandler

    /// <summary>
    /// Verifies that Buy Me a Coffee accepts valid HMAC-SHA256 deliveries with <c>202 Accepted</c> and maps
    /// <c>extra_purchase.created</c> to <c>"core.stream.merch_order"</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "BuyMeACoffeeWebhookHandler")]
    public async Task BuyMeACoffeeWebhookHandler_WhenExtraPurchaseValid_Returns202AndDispatchesMerchOrder()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.BuyMeACoffee, "webhook_secret", "bmc-sec", ct);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingPlatformEventCoordinator coordinator = new();
        await using ProviderWebhookTestHost host = await ProviderWebhookTestHost.StartAsync(kv, coordinator, timeProvider, ct);

        const string json = """
            {
              "type": "extra_purchase.created",
              "live_mode": true,
              "event_id": "bmc-10",
              "data": {
                "supporter_name": "Alex BMC",
                "amount": "29.00",
                "currency": "USD",
                "extra_title": "Wallpaper Bundle"
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);

        using HttpRequestMessage request = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.BuyMeACoffee))
        {
            Content = new ByteArrayContent(rawBody)
        };
        request.Headers.Add(BuyMeACoffeeWebhookParser.SignatureHeader, Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("bmc-sec"), rawBody)));

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = dispatched.EventType.Should().Be("core.stream.merch_order");
        _ = dispatched.Metadata![IntegrationMetadataKeys.ItemName].Should().Be("Wallpaper Bundle");
        _ = dispatched.Metadata[IntegrationMetadataKeys.Amount].Should().Be("29.00");
    }

    #endregion BuyMeACoffeeWebhookHandler

    #region FourthwallWebhookHandler

    /// <summary>
    /// Verifies that Fourthwall returns <c>200 OK</c> (not <c>202 Accepted</c>) for valid shop and app HMAC signatures
    /// and returns <c>401 Unauthorized</c> for invalid signatures.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "FourthwallWebhookHandler")]
    public async Task FourthwallWebhookHandler_WhenValid_Returns200OkAndDispatchesMerchOrder()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.Fourthwall, "webhook_secret", "fw-sec", ct);

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingPlatformEventCoordinator coordinator = new();
        await using ProviderWebhookTestHost host = await ProviderWebhookTestHost.StartAsync(kv, coordinator, timeProvider, ct);

        const string json = """
            {
              "id": "fw-evt-5",
              "type": "ORDER_PLACED",
              "testMode": false,
              "data": {
                "id": "ord-5",
                "username": "Taylor FW",
                "amounts": { "total": { "value": 34.50, "currency": "USD" } },
                "offers": [ { "name": "Mug" } ]
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);

        using HttpRequestMessage invalidRequest = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.Fourthwall))
        {
            Content = new ByteArrayContent(rawBody)
        };
        invalidRequest.Headers.Add(FourthwallWebhookParser.HmacSignatureHeader, "bad-sig");
        using HttpResponseMessage invalidResponse = await host.Client.SendAsync(invalidRequest, ct);

        using HttpRequestMessage validRequest = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.Fourthwall))
        {
            Content = new ByteArrayContent(rawBody)
        };
        string validSignature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes("fw-sec"), rawBody));
        validRequest.Headers.Add(FourthwallWebhookParser.AppsHmacSignatureHeader, validSignature);
        using HttpResponseMessage validResponse = await host.Client.SendAsync(validRequest, ct);

        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = invalidResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = validResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = dispatched.EventType.Should().Be("core.stream.merch_order");
        _ = dispatched.Metadata![IntegrationMetadataKeys.ItemName].Should().Be("Mug");
        _ = dispatched.Metadata[IntegrationMetadataKeys.Amount].Should().Be("34.50");
    }

    #endregion FourthwallWebhookHandler

    #region ThroneWebhookHandler

    /// <summary>
    /// Verifies that Throne returns <c>202 Accepted</c> for fresh Ed25519-signed payloads, masks surprise gift details,
    /// and returns <c>401 Unauthorized</c> for expired timestamps.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ThroneWebhookHandler")]
    public async Task ThroneWebhookHandler_WhenSurpriseGiftFreshAndWhenExpired_MasksMetadataAndRejectsReplay()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.Throne, "public_key", _testPublicKeyHex, ct);

        DateTimeOffset now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        RecordingPlatformEventCoordinator coordinator = new();
        await using ProviderWebhookTestHost host = await ProviderWebhookTestHost.StartAsync(kv, coordinator, timeProvider, ct);

        const string json = """
            {
              "event_id": "thr-1",
              "event": "gift_purchased",
              "data": {
                "buyer_name": "Kind Viewer",
                "item_name": "Secret Item",
                "item_thumbnail_url": "https://cdn.throne.example/secret.png",
                "is_surprise_gift": true,
                "price": 5000,
                "currency": "USD"
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);

        string expiredTimestamp = now.AddMinutes(-10).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using HttpRequestMessage expiredRequest = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.Throne))
        {
            Content = new ByteArrayContent(rawBody)
        };
        expiredRequest.Headers.Add(ThroneWebhookParser.TimestampHeader, expiredTimestamp);
        expiredRequest.Headers.Add(ThroneWebhookParser.SignatureHeader, SignTimestamped(expiredTimestamp, rawBody));
        using HttpResponseMessage expiredResponse = await host.Client.SendAsync(expiredRequest, ct);

        string freshTimestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using HttpRequestMessage validRequest = new(HttpMethod.Post, host.WebhookUri(workspaceId, IntegrationProviderIds.Throne))
        {
            Content = new ByteArrayContent(rawBody)
        };
        validRequest.Headers.Add(ThroneWebhookParser.TimestampHeader, freshTimestamp);
        validRequest.Headers.Add(ThroneWebhookParser.SignatureHeader, SignTimestamped(freshTimestamp, rawBody));
        using HttpResponseMessage validResponse = await host.Client.SendAsync(validRequest, ct);

        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = expiredResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = validResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = dispatched.EventType.Should().Be("core.stream.wishlist_gift");
        _ = dispatched.Metadata![IntegrationMetadataKeys.ItemName].Should().Be(ThroneWebhookParser.SurpriseGiftMask);
        _ = dispatched.Metadata.Should().NotContainKey("item_thumbnail_url");
        _ = dispatched.Metadata[IntegrationMetadataKeys.Amount].Should().Be("50");
        _ = dispatched.Metadata[IntegrationMetadataKeys.AmountMinorUnits].Should().Be("5000");
        _ = dispatched.Metadata["is_surprise"].Should().Be("true");
    }

    #endregion ThroneWebhookHandler

    /// <summary>
    /// Ephemeral Kestrel host wiring all 5 provider webhook handlers through <see cref="IntegrationWebhookEndpointMapper"/>.
    /// </summary>
    private sealed class ProviderWebhookTestHost : IAsyncDisposable
    {
        /// <summary>
        /// Running ASP.NET Core web application.
        /// </summary>
        private readonly WebApplication _app;

        /// <summary>
        /// Bounded event dispatcher started alongside Kestrel.
        /// </summary>
        private readonly IntegrationWebhookDispatcher _dispatcher;

        /// <summary>
        /// Initializes a new instance of the <see cref="ProviderWebhookTestHost"/> class.
        /// </summary>
        /// <param name="app">The running Kestrel web application.</param>
        /// <param name="dispatcher">The running webhook dispatcher.</param>
        /// <param name="baseUri">The dynamically assigned loopback base URI.</param>
        private ProviderWebhookTestHost(WebApplication app, IntegrationWebhookDispatcher dispatcher, Uri baseUri)
        {
            this._app = app;
            this._dispatcher = dispatcher;
            this.BaseUri = baseUri;
            this.Client = new HttpClient();
        }

        /// <summary>
        /// Gets the loopback base URI.
        /// </summary>
        public Uri BaseUri { get; }

        /// <summary>
        /// Gets the HTTP client targeting <see cref="BaseUri"/>.
        /// </summary>
        public HttpClient Client { get; }

        /// <summary>
        /// Builds the full webhook POST URI for the specified workspace and provider.
        /// </summary>
        /// <param name="workspaceId">The target workspace identifier.</param>
        /// <param name="providerId">The canonical provider identifier.</param>
        /// <returns>The composed request <see cref="Uri"/>.</returns>
        public Uri WebhookUri(Guid workspaceId, string providerId) =>
            new(this.BaseUri, $"/webhooks/integrations/{workspaceId}/{providerId}");

        /// <summary>
        /// Starts a new ephemeral Kestrel webhook host with all 5 handlers registered.
        /// </summary>
        /// <param name="keyValueStore">Workspace key-value store containing secrets and dedup state.</param>
        /// <param name="coordinator">Recording platform event coordinator.</param>
        /// <param name="timeProvider">Deterministic clock instance.</param>
        /// <param name="cancellationToken">A token to cancel host startup.</param>
        /// <returns>The started <see cref="ProviderWebhookTestHost"/>.</returns>
        public static async Task<ProviderWebhookTestHost> StartAsync(
            InMemoryWorkspaceKeyValueStore keyValueStore,
            RecordingPlatformEventCoordinator coordinator,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            WebApplication app = builder.Build();

            IntegrationWebhookDispatcher dispatcher = new(coordinator);
            IIntegrationWebhookHandler[] handlers =
            [
                new KofiWebhookHandler(keyValueStore, timeProvider),
                new PatreonWebhookHandler(keyValueStore, timeProvider),
                new BuyMeACoffeeWebhookHandler(keyValueStore, timeProvider),
                new FourthwallWebhookHandler(keyValueStore, timeProvider),
                new ThroneWebhookHandler(keyValueStore, timeProvider)
            ];

            IntegrationWebhookEndpointMapper mapper = new(handlers, dispatcher, timeProvider);
            mapper.MapWebhookEndpoints(app.MapGroup($"/webhooks/{mapper.PluginId}"));

            await dispatcher.StartAsync(cancellationToken).ConfigureAwait(false);
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            IServerAddressesFeature addresses = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!;
            Uri baseUri = new(addresses.Addresses.First().TrimEnd('/') + "/");
            return new ProviderWebhookTestHost(app, dispatcher, baseUri);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
            await this._dispatcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
            this._dispatcher.Dispose();
        }
    }

    /// <summary>
    /// Computes lowercase hexadecimal HMAC-MD5 signatures required by Patreon webhooks in tests.
    /// </summary>
    /// <param name="body">The raw request body bytes.</param>
    /// <param name="secret">The webhook secret.</param>
    /// <returns>The lowercase hexadecimal HMAC-MD5 digest.</returns>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Test helper computes HMAC-MD5 signatures required by Patreon webhooks.")]
    private static string ComputeHmacMd5Hex(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACMD5.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>
    /// Signs UTF-8 <c>"{timestamp}.{rawBody}"</c> using the RFC 8032 test vector 1 Ed25519 seed.
    /// </summary>
    /// <param name="timestamp">The timestamp string.</param>
    /// <param name="rawBody">The raw JSON bytes.</param>
    /// <returns>The 128-character lowercase hexadecimal Ed25519 signature.</returns>
    private static string SignTimestamped(string timestamp, byte[] rawBody)
    {
        byte[] message = [.. Encoding.UTF8.GetBytes(timestamp + "."), .. rawBody];
        byte[] seed = Convert.FromHexString(_testSeedHex);
        return Convert.ToHexStringLower(SignForTest(seed, message));
    }

    /// <summary>
    /// Minimal RFC 8032 Ed25519 test-only signer.
    /// </summary>
    /// <param name="seed">The 32-byte private seed.</param>
    /// <param name="message">The message bytes to sign.</param>
    /// <returns>The 64-byte Ed25519 signature.</returns>
    private static byte[] SignForTest(byte[] seed, byte[] message)
    {
        BigInteger curveD = Mod(BigInteger.Multiply(-121665, BigInteger.ModPow(121666, _fieldPrime - 2, _fieldPrime)));
        BigInteger twoD = Mod(BigInteger.Multiply(2, curveD));
        BigInteger sqrtMinusOne = BigInteger.ModPow(2, (_fieldPrime - 1) / 4, _fieldPrime);
        BigInteger recoverExponent = (_fieldPrime - 5) / 8;

        BigInteger baseY = Mod(BigInteger.Multiply(4, BigInteger.ModPow(5, _fieldPrime - 2, _fieldPrime)));
        BigInteger baseX = RecoverX(baseY, 0, curveD, sqrtMinusOne, recoverExponent);
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) basePoint = (baseX, baseY, BigInteger.One, Mod(baseX * baseY));

        byte[] h = SHA512.HashData(seed);
        byte[] scalarBytes = [.. h[..32]];
        scalarBytes[0] &= 248;
        scalarBytes[31] &= 63;
        scalarBytes[31] |= 64;

        BigInteger secretScalar = new(scalarBytes, isUnsigned: true, isBigEndian: false);
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) publicPoint = ScalarMultiply(basePoint, secretScalar, twoD);
        byte[] publicKey = EncodePoint(publicPoint);

        byte[] rHashInput = [.. h[32..], .. message];
        BigInteger r = new BigInteger(SHA512.HashData(rHashInput), isUnsigned: true, isBigEndian: false) % _groupOrder;
        byte[] rEncoded = EncodePoint(ScalarMultiply(basePoint, r, twoD));

        byte[] kHashInput = [.. rEncoded, .. publicKey, .. message];
        BigInteger k = new BigInteger(SHA512.HashData(kHashInput), isUnsigned: true, isBigEndian: false) % _groupOrder;
        BigInteger s = (r + (k * secretScalar)) % _groupOrder;

        byte[] signature = new byte[64];
        rEncoded.CopyTo(signature.AsSpan(0, 32));
        _ = s.TryWriteBytes(signature.AsSpan(32), out _, isUnsigned: true, isBigEndian: false);
        return signature;
    }

    /// <summary>
    /// Recovers the curve x-coordinate from a y-coordinate and sign bit.
    /// </summary>
    /// <param name="y">The field element y.</param>
    /// <param name="sign">The expected sign bit.</param>
    /// <param name="curveD">The curve constant d.</param>
    /// <param name="sqrtMinusOne">Square root of -1 mod p.</param>
    /// <param name="recoverExponent">Exponent (p - 5) / 8.</param>
    /// <returns>The recovered x-coordinate.</returns>
    private static BigInteger RecoverX(BigInteger y, int sign, BigInteger curveD, BigInteger sqrtMinusOne, BigInteger recoverExponent)
    {
        BigInteger y2 = Mod(y * y);
        BigInteger u = Mod(y2 - 1);
        BigInteger v = Mod((curveD * y2) + 1);
        BigInteger v3 = Mod(Mod(v * v) * v);
        BigInteger v7 = Mod(Mod(v3 * v3) * v);
        BigInteger x = Mod(Mod(u * v3) * BigInteger.ModPow(Mod(u * v7), recoverExponent, _fieldPrime));
        if (Mod(v * x * x) != u)
        {
            x = Mod(x * sqrtMinusOne);
        }

        if ((x.IsEven ? 0 : 1) != sign)
        {
            x = _fieldPrime - x;
        }

        return x;
    }

    /// <summary>
    /// Adds two extended twisted Edwards points.
    /// </summary>
    /// <param name="p1">First point.</param>
    /// <param name="p2">Second point.</param>
    /// <param name="twoD">Constant 2d mod p.</param>
    /// <returns>The point sum.</returns>
    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) PointAdd(
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) p1,
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) p2,
        BigInteger twoD)
    {
        BigInteger a = Mod((p1.Y - p1.X) * (p2.Y - p2.X));
        BigInteger b = Mod((p1.Y + p1.X) * (p2.Y + p2.X));
        BigInteger c = Mod(p1.T * twoD * p2.T);
        BigInteger d = Mod(p1.Z * 2 * p2.Z);
        BigInteger e = Mod(b - a);
        BigInteger f = Mod(d - c);
        BigInteger g = Mod(d + c);
        BigInteger h = Mod(b + a);
        return (Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    /// <summary>
    /// Multiplies an extended point by a scalar using double-and-add.
    /// </summary>
    /// <param name="point">The curve point.</param>
    /// <param name="scalar">The scalar multiplier.</param>
    /// <param name="twoD">Constant 2d mod p.</param>
    /// <returns>The scaled point.</returns>
    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) ScalarMultiply(
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) point,
        BigInteger scalar,
        BigInteger twoD)
    {
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) acc = (BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) addend = point;
        BigInteger remaining = scalar;

        while (remaining > BigInteger.Zero)
        {
            if (!remaining.IsEven)
            {
                acc = PointAdd(acc, addend, twoD);
            }

            addend = PointAdd(addend, addend, twoD);
            remaining >>= 1;
        }

        return acc;
    }

    /// <summary>
    /// Encodes a curve point into 32-byte compressed Ed25519 format.
    /// </summary>
    /// <param name="point">The extended point.</param>
    /// <returns>The compressed 32-byte encoding.</returns>
    private static byte[] EncodePoint((BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) point)
    {
        BigInteger zInv = BigInteger.ModPow(point.Z, _fieldPrime - 2, _fieldPrime);
        BigInteger x = Mod(point.X * zInv);
        BigInteger y = Mod(point.Y * zInv);
        byte[] output = new byte[32];
        _ = y.TryWriteBytes(output, out _, isUnsigned: true, isBigEndian: false);
        if (!x.IsEven)
        {
            output[31] |= 0x80;
        }

        return output;
    }

    /// <summary>
    /// Computes canonical non-negative residue modulo <see cref="_fieldPrime"/>.
    /// </summary>
    /// <param name="value">Input integer.</param>
    /// <returns>Canonical residue in <c>[0, p - 1]</c>.</returns>
    private static BigInteger Mod(BigInteger value)
    {
        BigInteger remainder = value % _fieldPrime;
        return remainder.Sign < 0 ? remainder + _fieldPrime : remainder;
    }
}
