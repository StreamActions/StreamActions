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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Tips.Fourthwall;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class FourthwallClientAndWebhookTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void FourthwallClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(FourthwallClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("Fourthwall Open API and Webhooks");
        _ = attribute.IssueId.Should().Be(292);
        _ = attribute.Uri.Should().Be("https://docs.fourthwall.com/llms.txt");
        _ = attribute.Parser.Should().Be("fourthwall/FourthwallParser");
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void FourthwallWebhookParser_IsNotDecoratedWithDocParserAttribute() => _ = typeof(FourthwallWebhookParser)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().BeEmpty();

    #endregion DocParserAttribute

    #region ParseAndVerify

    [Theory]
    [InlineData("ORDER_PLACED", "core.stream.merch_order")]
    [InlineData("ORDER_UPDATED", "core.stream.merch_order")]
    [InlineData("GIFT_PURCHASE", "core.stream.merch_order")]
    [InlineData("DONATION", "tip")]
    [InlineData("THANK_YOU_SENT", "tip")]
    [InlineData("SUBSCRIPTION_PURCHASED", "membership")]
    [InlineData("SUBSCRIPTION_CHANGED", "membership")]
    [InlineData("SUBSCRIPTION_EXPIRED", "membership")]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithAllSupportedEventTypes_VerifiesBase64HmacAndParsesMoneyObject(
        string eventType,
        string expectedNormalizedType)
    {
        const string secret = "fw-dashboard-secret";
        string json = $$"""
            {
              "id": "fw-evt-1",
              "type": "{{eventType}}",
              "apiVersion": "1.0",
              "createdAt": "2026-10-12T18:00:00Z",
              "testMode": true,
              "data": {
                "id": "ord-99",
                "username": "Avery",
                "message": "Awesome merch!",
                "status": "CONFIRMED",
                "amounts": {
                  "total": { "value": 49.95, "currency": "USD" }
                },
                "offers": [
                  { "name": "Graphic Tee" }
                ],
                "variant": {
                  "tier": { "name": "Super Fan" }
                }
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signature = ComputeHmacSha256Base64(rawBody, secret);

        FourthwallWebhookParseResult result = FourthwallWebhookParser.ParseAndVerify(rawBody, secret, signature);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Event!.Type.Should().Be(eventType);
        _ = result.Event.NormalizedEventType.Should().Be(expectedNormalizedType);
        _ = result.Event.TestMode.Should().BeTrue();
        _ = result.Event.Amount!.Value.Should().Be(49.95m);
        _ = result.Event.Amount.Currency.Should().Be("USD");
        _ = result.Event.SupporterName.Should().Be("Avery");
        _ = result.Event.ItemName.Should().Be("Graphic Tee");
        _ = result.Event.TierName.Should().Be("Super Fan");
    }

    [Fact]
    [Trait("Member", "ResolveSignatureHeader")]
    public void ResolveSignatureHeader_AcceptsStandardAndPlatformAppsHeaders()
    {
        Dictionary<string, string?> primary = new() { [FourthwallWebhookParser.HmacSignatureHeader] = "sig-primary" };
        Dictionary<string, string?> apps = new() { [FourthwallWebhookParser.AppsHmacSignatureHeader] = "sig-apps" };

        _ = FourthwallWebhookParser.ResolveSignatureHeader(primary).Should().Be("sig-primary");
        _ = FourthwallWebhookParser.ResolveSignatureHeader(apps).Should().Be("sig-apps");
    }

    #endregion ParseAndVerify

    #region RestEndpoints

    [Fact]
    [Trait("Member", "RegisterWebhookWithBasicAuthAsync")]
    public async Task FourthwallClient_AgainstKestrel_SupportsPlatformTokenBasicAuthAndBearerWebhookRegistration()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        List<string?> webhookAuthHeaders = [];
        string? capturedTokenBody = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapPost("/open-api/v1.0/platform/token", async context =>
        {
            using StreamReader reader = new(context.Request.Body, Encoding.UTF8);
            capturedTokenBody = await reader.ReadToEndAsync(cancellationToken);
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """{"access_token":"fw-app-token","token_type":"Bearer","expires_in":3600}""",
                cancellationToken);
        });

        _ = app.MapPost("/open-api/v1.0/webhooks", async context =>
        {
            webhookAuthHeaders.Add(context.Request.Headers.Authorization);
            context.Response.StatusCode = StatusCodes.Status201Created;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """{"id":"wh-fw-1","url":"https://example.com/fw","allowedTypes":["ORDER_PLACED","DONATION"]}""",
                cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri baseUri = GetLoopbackHttpUri(app);

        using HttpClient httpClient = new();
        FourthwallClient client = new(
            httpClient,
            apiBaseUri: new(baseUri, "/open-api/v1.0/"),
            platformTokenUri: new(baseUri, "/open-api/v1.0/platform/token"));

        FourthwallOAuthTokenResponse token = await client.ExchangePlatformTokenAsync(new()
        {
            GrantType = "client_credentials",
            ClientId = "fw-cid",
            ClientSecret = "fw-csec"
        }, cancellationToken);

        FourthwallWebhookRegistrationResponse basicReg = await client.RegisterWebhookWithBasicAuthAsync(
            "api-user",
            "api-pass",
            new()
            {
                Url = new("https://example.com/fw"),
                AllowedTypes = ["ORDER_PLACED", "DONATION"]
            },
            cancellationToken);

        FourthwallWebhookRegistrationResponse bearerReg = await client.RegisterWebhookWithBearerTokenAsync(
            token.AccessToken!,
            new()
            {
                Url = new("https://example.com/fw"),
                AllowedTypes = ["ORDER_PLACED"]
            },
            cancellationToken);

        string expectedBasic = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("api-user:api-pass"));
        _ = capturedTokenBody.Should().Contain("grant_type=client_credentials").And.Contain("client_id=fw-cid");
        _ = webhookAuthHeaders.Should().Equal(expectedBasic, "Bearer fw-app-token");
        _ = basicReg.Id.Should().Be("wh-fw-1");
        _ = bearerReg.Id.Should().Be("wh-fw-1");

        await app.StopAsync(cancellationToken);
    }

    #endregion RestEndpoints

    private static string ComputeHmacSha256Base64(byte[] body, string secret) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static Uri GetLoopbackHttpUri(WebApplication app)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        return new(addresses.Addresses.Single());
    }
}
