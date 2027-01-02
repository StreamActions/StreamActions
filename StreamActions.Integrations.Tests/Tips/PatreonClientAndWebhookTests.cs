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
using StreamActions.Integrations.Tips.Patreon;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class PatreonClientAndWebhookTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void PatreonClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(PatreonClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("Patreon API and Webhooks");
        _ = attribute.IssueId.Should().Be(290);
        _ = attribute.Uri.Should().Be("https://docs.patreon.com/");
        _ = attribute.Parser.Should().Be("patreon/PatreonParser");
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void PatreonWebhookParser_IsNotDecoratedWithDocParserAttribute() => _ = typeof(PatreonWebhookParser)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().BeEmpty();

    #endregion DocParserAttribute

    #region BuildAuthorizationUrl

    [Fact]
    [Trait("Member", "BuildAuthorizationUrl")]
    public void BuildAuthorizationUrl_WithDefaults_IncludesAllRequiredPatreonScopes()
    {
        using HttpClient httpClient = new();
        PatreonClient client = new(httpClient);

        Uri authorizeUrl = client.BuildAuthorizationUrl(new()
        {
            ClientId = "pat-client",
            RedirectUri = new("https://localhost/callback/patreon"),
            State = "state-42"
        });

        _ = authorizeUrl.Should().HaveScheme("https").And.HaveHost("www.patreon.com");
        _ = authorizeUrl.AbsolutePath.Should().Be("/oauth2/authorize");
        _ = authorizeUrl.Query.Should().Contain("client_id=pat-client")
            .And.Contain("response_type=code")
            .And.Contain("state=state-42")
            .And.Contain("identity")
            .And.Contain("campaigns")
            .And.Contain("campaigns.members")
            .And.Contain("w%3Acampaigns.webhook");
    }

    #endregion BuildAuthorizationUrl

    #region RestEndpoints

    [Fact]
    [Trait("Member", "ExchangeAuthorizationCodeAsync")]
    public async Task PatreonClient_AgainstKestrel_ExchangesTokenRegistersWebhookAndResolvesCampaignMembers()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string? capturedTokenBody = null;
        string? capturedWebhookBody = null;
        string? capturedCampaignId = null;
        string? capturedMembersQuery = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using WebApplication app = builder.Build();
        _ = app.MapPost("/api/oauth2/token", async context =>
        {
            using StreamReader reader = new(context.Request.Body, Encoding.UTF8);
            capturedTokenBody = await reader.ReadToEndAsync(cancellationToken);
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """{"access_token":"pat-access","refresh_token":"pat-refresh","expires_in":2678400,"scope":"identity campaigns","token_type":"Bearer"}""",
                cancellationToken);
        });

        _ = app.MapPost("/api/oauth2/v2/webhooks", async context =>
        {
            using StreamReader reader = new(context.Request.Body, Encoding.UTF8);
            capturedWebhookBody = await reader.ReadToEndAsync(cancellationToken);
            context.Response.StatusCode = StatusCodes.Status201Created;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "data": {
                    "id": "wh-101",
                    "type": "webhook",
                    "attributes": {
                      "uri": "https://example.com/webhooks/patreon",
                      "triggers": ["members:pledge:create", "members:pledge:update"],
                      "secret": "pat-webhook-secret",
                      "paused": false,
                      "num_consecutive_times_failed": 0
                    }
                  }
                }
                """,
                cancellationToken);
        });

        _ = app.MapGet("/api/oauth2/v2/campaigns", async context =>
        {
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "data": [
                    {
                      "id": "camp-77",
                      "type": "campaign",
                      "attributes": {
                        "creation_name": "Stream Studio",
                        "summary": "Behind the scenes",
                        "vanity": "streamstudio",
                        "url": "https://www.patreon.com/streamstudio",
                        "patron_count": 42
                      }
                    }
                  ]
                }
                """,
                cancellationToken);
        });

        _ = app.MapGet("/api/oauth2/v2/campaigns/{campaignId}/members", async (string campaignId, HttpContext context) =>
        {
            capturedCampaignId = campaignId;
            capturedMembersQuery = context.Request.QueryString.Value;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """
                {
                  "data": [
                    {
                      "id": "mem-1",
                      "type": "member",
                      "attributes": {
                        "patron_status": "active_patron",
                        "currently_entitled_amount_cents": 1500,
                        "lifetime_support_cents": 9000,
                        "currency_code": "EUR"
                      },
                      "relationships": {
                        "user": { "data": { "type": "user", "id": "usr-5" } },
                        "currently_entitled_tiers": { "data": [ { "type": "tier", "id": "tier-9" } ] },
                        "campaign": { "data": { "type": "campaign", "id": "camp-77" } }
                      }
                    }
                  ],
                  "included": [
                    { "id": "usr-5", "type": "user", "attributes": { "full_name": "Alex Patron" } },
                    { "id": "tier-9", "type": "tier", "attributes": { "title": "Producer Tier", "amount_cents": 1500, "currency_code": "EUR" } }
                  ],
                  "meta": {
                    "pagination": {
                      "total": 1,
                      "cursors": { "next": "cursor-page-2" }
                    }
                  }
                }
                """,
                cancellationToken);
        });

        await app.StartAsync(cancellationToken);
        Uri baseUri = GetLoopbackHttpUri(app);

        using HttpClient httpClient = new();
        PatreonClient client = new(
            httpClient,
            apiBaseUri: new(baseUri, "/api/oauth2/v2/"),
            tokenUri: new(baseUri, "/api/oauth2/token"));

        PatreonOAuthTokenResponse token = await client.ExchangeAuthorizationCodeAsync(new()
        {
            ClientId = "cid",
            ClientSecret = "csec",
            RedirectUri = new("https://localhost/cb"),
            Code = "code-99"
        }, cancellationToken);

        PatreonWebhookRecord webhook = await client.RegisterWebhookAsync(
            token.AccessToken!,
            new()
            {
                CampaignId = "camp-77",
                Triggers = ["members:pledge:create", "members:pledge:update"],
                Uri = new("https://example.com/webhooks/patreon")
            },
            cancellationToken);

        IReadOnlyList<PatreonCampaign> campaigns = await client.GetCampaignsAsync(token.AccessToken!, cancellationToken);
        PatreonMembersPage membersPage = await client.GetCampaignMembersAsync(token.AccessToken!, "camp-77", pageCursor: "cursor-1", pageSize: 25, cancellationToken);

        _ = capturedTokenBody.Should().Contain("grant_type=authorization_code").And.Contain("code=code-99");
        _ = capturedWebhookBody.Should().Contain("\"triggers\"").And.Contain("camp-77");
        _ = webhook.Id.Should().Be("wh-101");
        _ = webhook.Secret.Should().Be("pat-webhook-secret");
        _ = webhook.Triggers.Should().BeEquivalentTo(["members:pledge:create", "members:pledge:update"]);

        PatreonCampaign campaign = campaigns.Should().ContainSingle().Subject;
        _ = campaign.Id.Should().Be("camp-77");
        _ = campaign.PatronCount.Should().Be(42);

        _ = capturedCampaignId.Should().Be("camp-77");
        _ = capturedMembersQuery.Should().Contain("include=currently_entitled_tiers").And.Contain("page%5Bcursor%5D=cursor-1").And.Contain("page%5Bcount%5D=25");
        _ = membersPage.NextCursor.Should().Be("cursor-page-2");
        _ = membersPage.Total.Should().Be(1);
        PatreonMember member = membersPage.Members.Should().ContainSingle().Subject;
        _ = member.FullName.Should().Be("Alex Patron");
        _ = member.PledgeAmountCents.Should().Be(1500);
        _ = member.PledgeAmount.Should().Be(15.00m);
        _ = member.LifetimeSupportAmount.Should().Be(90.00m);
        _ = member.CurrencyCode.Should().Be("EUR");
        _ = member.EntitledTiers.Should().ContainSingle().Which.Title.Should().Be("Producer Tier");

        await app.StopAsync(cancellationToken);
    }

    #endregion RestEndpoints

    #region ParseAndVerify

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithValidMemberPledgeWebhook_VerifiesHmacMd5AndResolvesIncludedRelationships()
    {
        const string secret = "patreon-test-secret";
        const string json = """
            {
              "data": {
                "id": "member-42",
                "type": "member",
                "attributes": {
                  "patron_status": "active_patron",
                  "currently_entitled_amount_cents": 2500,
                  "lifetime_support_cents": 10000,
                  "currency_code": "USD",
                  "last_charge_status": "Paid",
                  "last_charge_date": "2026-11-01T10:15:00Z"
                },
                "relationships": {
                  "user": { "data": { "type": "user", "id": "user-42" } },
                  "campaign": { "data": { "type": "campaign", "id": "camp-1" } },
                  "currently_entitled_tiers": {
                    "data": [
                      { "type": "tier", "id": "tier-1" },
                      { "type": "tier", "id": "tier-2" }
                    ]
                  }
                }
              },
              "included": [
                { "id": "user-42", "type": "user", "attributes": { "full_name": "Riley Creator" } },
                { "id": "tier-1", "type": "tier", "attributes": { "title": "Backstage", "amount_cents": 1000 } },
                { "id": "tier-2", "type": "tier", "attributes": { "title": "VIP", "amount_cents": 2500 } }
              ]
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signature = ComputeHmacMd5Hex(rawBody, secret);

        PatreonWebhookParseResult result = PatreonWebhookParser.ParseAndVerify(rawBody, secret, signature, "members:pledge:create");

        _ = result.IsValid.Should().BeTrue();
        _ = result.Payload!.EventType.Should().Be("members:pledge:create");
        _ = result.Payload.CampaignId.Should().Be("camp-1");
        _ = result.Payload.IncludedCount.Should().Be(3);
        _ = result.Payload.Member!.FullName.Should().Be("Riley Creator");
        _ = result.Payload.Member.PledgeAmountCents.Should().Be(2500);
        _ = result.Payload.Member.PledgeAmount.Should().Be(25.00m);
        _ = result.Payload.Member.EntitledTiers!.Select(static t => t.Title).Should().Equal("Backstage", "VIP");
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithPostsPublishEvent_ParsesPostMetadata()
    {
        const string secret = "patreon-test-secret";
        const string json = """
            {
              "data": {
                "id": "post-88",
                "type": "post",
                "attributes": {
                  "title": "Monthly Stream Update",
                  "url": "https://www.patreon.com/posts/88"
                },
                "relationships": {
                  "campaign": { "data": { "type": "campaign", "id": "camp-1" } }
                }
              }
            }
            """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signature = ComputeHmacMd5Hex(rawBody, secret);

        PatreonWebhookParseResult result = PatreonWebhookParser.ParseAndVerify(rawBody, secret, signature, "posts:publish");

        _ = result.IsValid.Should().BeTrue();
        _ = result.Payload!.PostId.Should().Be("post-88");
        _ = result.Payload.PostTitle.Should().Be("Monthly Stream Update");
        _ = result.Payload.PostUrl.Should().Be(new Uri("https://www.patreon.com/posts/88"));
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenSignatureTamperedOrEventUnsupported_ReturnsExpectedFailure()
    {
        const string secret = "patreon-test-secret";
        byte[] rawBody = Encoding.UTF8.GetBytes("""{"data":{"id":"1","type":"member"}}""");
        string validSignature = ComputeHmacMd5Hex(rawBody, secret);

        PatreonWebhookParseResult badSig = PatreonWebhookParser.ParseAndVerify(rawBody, secret, "00" + validSignature[2..], "members:create");
        PatreonWebhookParseResult badEvent = PatreonWebhookParser.ParseAndVerify(rawBody, secret, validSignature, "unknown:event");
        PatreonWebhookParseResult missingEvent = PatreonWebhookParser.ParseAndVerify(rawBody, secret, validSignature, null);

        _ = badSig.Status.Should().Be(PatreonWebhookParseResult.PatreonWebhookParseStatuses.InvalidSignature);
        _ = badEvent.Status.Should().Be(PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload);
        _ = missingEvent.Status.Should().Be(PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload);
    }

    #endregion ParseAndVerify

    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Test helper computes HMAC-MD5 signatures required by Patreon webhooks.")]
    private static string ComputeHmacMd5Hex(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACMD5.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static Uri GetLoopbackHttpUri(WebApplication app)
    {
        IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        return new(addresses.Addresses.Single());
    }
}
