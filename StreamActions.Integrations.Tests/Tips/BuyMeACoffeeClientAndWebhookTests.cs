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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Tips.BuyMeACoffee;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class BuyMeACoffeeClientAndWebhookTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void BuyMeACoffeeClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(BuyMeACoffeeClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("Buy Me a Coffee Developer Portal");
        _ = attribute.IssueId.Should().Be(291);
        _ = attribute.Uri.Should().Be("https://developers.buymeacoffee.com/apireference.md");
        _ = attribute.Parser.Should().Be("buymeacoffee/BuyMeACoffeeParser");
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void BuyMeACoffeeWebhookParser_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(BuyMeACoffeeWebhookParser)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("Buy Me a Coffee Webhooks OpenAPI");
        _ = attribute.IssueId.Should().Be(291);
        _ = attribute.Uri.Should().Be("https://cdn.buymeacoffee.com/assets/integrations/bmc-webhooks-openapi.json");
        _ = attribute.Parser.Should().Be("buymeacoffee/BuyMeACoffeeParser");
    }

    #endregion DocParserAttribute

    #region ParseAndVerify

    [Theory]
    [InlineData("donation.created", "data", "tip", "\"15.00\"")]
    [InlineData("donation.created", "response", "tip", "12.5")]
    [InlineData("membership.started", "data", "membership", "\"9.99\"")]
    [InlineData("membership.updated", "data", "membership", "19.99")]
    [InlineData("membership.cancelled", "response", "membership", "0")]
    [InlineData("extra_purchase.created", "data", "merch", "\"30.00\"")]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithDataAndLegacyResponseEnvelopes_NormalizesEventAndAmount(
        string eventType,
        string envelopeName,
        string expectedNormalized,
        string amountJson)
    {
        const string secret = "bmc-webhook-secret";
        string json = $$"""
            {
              "type": "{{eventType}}",
              "live_mode": true,
              "event_id": "bmc-evt-1",
              "{{envelopeName}}": {
                "supporter_name": "Taylor",
                "amount": {{amountJson}},
                "currency": "usd",
                "support_note": "Keep going!",
                "membership_level_name": "Coffee Club",
                "extra_title": "Wallpaper Pack"
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signature = ComputeHmacSha256Hex(rawBody, secret);

        BuyMeACoffeeWebhookParseResult result = BuyMeACoffeeWebhookParser.ParseAndVerify(rawBody, secret, signature);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Event!.EventType.Should().Be(eventType);
        _ = result.Event.NormalizedEventType.Should().Be(expectedNormalized);
        _ = result.Event.SupporterName.Should().Be("Taylor");
        _ = result.Event.Currency.Should().Be("USD");
        _ = result.Event.LiveMode.Should().BeTrue();
        _ = result.Event.Amount.Should().NotBeNull();
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenSignatureInvalidOrEventUnsupported_ReturnsExpectedFailure()
    {
        const string secret = "bmc-secret";
        byte[] rawBody = Encoding.UTF8.GetBytes("""{"type":"donation.created","data":{"amount":5}}""");
        string validSignature = ComputeHmacSha256Hex(rawBody, secret);

        BuyMeACoffeeWebhookParseResult badSig = BuyMeACoffeeWebhookParser.ParseAndVerify(rawBody, secret, "deadbeef");
        BuyMeACoffeeWebhookParseResult badType = BuyMeACoffeeWebhookParser.ParseAndVerify(
            Encoding.UTF8.GetBytes("""{"type":"unknown.event","data":{}}"""),
            secret,
            ComputeHmacSha256Hex(Encoding.UTF8.GetBytes("""{"type":"unknown.event","data":{}}"""), secret));

        _ = badSig.Status.Should().Be(BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.InvalidSignature);
        _ = badType.Status.Should().Be(BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.MalformedPayload);
        _ = validSignature.Should().HaveLength(64);
    }

    #endregion ParseAndVerify

    #region RestEndpoints

    [Fact]
    [Trait("Member", "GetSupportersAsync")]
    public async Task BuyMeACoffeeClient_AgainstKestrel_SendsBearerAuthAndParsesLaravelPagination()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        List<string?> authHeaders = [];
        string? subscriptionsQuery = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapGet("/api/v1/supporters", async context =>
        {
            authHeaders.Add(context.Request.Headers.Authorization);
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "current_page": 1,
                  "last_page": 3,
                  "per_page": 5,
                  "total": 12,
                  "next_page_url": "https://developers.buymeacoffee.com/api/v1/supporters?page=2",
                  "data": [
                    {
                      "support_id": 501,
                      "payer_name": "Casey",
                      "support_coffees": 3,
                      "support_coffee_price": "5.00",
                      "support_currency": "USD",
                      "support_note": "Great work!"
                    }
                  ]
                }
                """,
                cancellationToken);
        });

        _ = app.MapGet("/api/v1/subscriptions", async context =>
        {
            authHeaders.Add(context.Request.Headers.Authorization);
            subscriptionsQuery = context.Request.QueryString.Value;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "current_page": 2,
                  "last_page": 2,
                  "next_page_url": null,
                  "data": [
                    {
                      "subscription_id": 601,
                      "payer_name": "Morgan",
                      "membership_level_name": "VIP",
                      "subscription_coffee_price": 10.5,
                      "subscription_currency": "EUR",
                      "subscription_is_cancelled": false
                    }
                  ]
                }
                """,
                cancellationToken);
        });

        _ = app.MapGet("/api/v1/extras", async context =>
        {
            authHeaders.Add(context.Request.Headers.Authorization);
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "current_page": 1,
                  "last_page": 1,
                  "next_page_url": null,
                  "data": [
                    {
                      "extra_id": 701,
                      "extra_title": "Emote Pack",
                      "extra_price": "19.99",
                      "extra_currency": "USD"
                    }
                  ]
                }
                """,
                cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri baseUri = new(GetLoopbackHttpUri(app), "/api/v1/");

        using HttpClient httpClient = new();
        BuyMeACoffeeClient client = new(httpClient, baseUri);

        BuyMeACoffeePagedResponse<BuyMeACoffeeSupporter> supporters = await client.GetSupportersAsync("bmc-pat", page: 1, cancellationToken);
        BuyMeACoffeePagedResponse<BuyMeACoffeeSubscription> subscriptions = await client.GetSubscriptionsAsync("bmc-pat", status: "active", page: 2, cancellationToken);
        BuyMeACoffeePagedResponse<BuyMeACoffeeExtra> extras = await client.GetExtrasAsync("bmc-pat", page: 1, cancellationToken);

        _ = authHeaders.Should().OnlyContain(static h => h == "Bearer bmc-pat");
        _ = supporters.CurrentPage.Should().Be(1);
        _ = supporters.LastPage.Should().Be(3);
        _ = supporters.NextPageUrl.Should().Be(new Uri("https://developers.buymeacoffee.com/api/v1/supporters?page=2"));
        _ = supporters.Data.Should().ContainSingle().Which.SupportCoffeePrice.Should().Be(5.00m);

        _ = subscriptionsQuery.Should().Contain("status=active").And.Contain("page=2");
        _ = subscriptions.NextPageUrl.Should().BeNull();
        _ = subscriptions.Data.Should().ContainSingle().Which.MembershipLevelName.Should().Be("VIP");

        _ = extras.Data.Should().ContainSingle().Which.Title.Should().Be("Emote Pack");
        _ = extras.Data![0].Price.Should().Be(19.99m);

        await app.StopAsync(cancellationToken);
    }

    #endregion RestEndpoints

    private static string ComputeHmacSha256Hex(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static Uri GetLoopbackHttpUri(WebApplication app)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        return new(addresses.Addresses.Single());
    }
}
