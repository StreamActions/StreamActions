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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Charity.Tiltify;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Tests.Charity;

public sealed class TiltifyClientAndWebhookTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void TiltifyClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(TiltifyClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "Tiltify API v5 Reference",
                IssueId = 294,
                Uri = "https://v5api.tiltify.com/api/public/openapi",
                Parser = "tiltify/TiltifyParser"
            },
            new
            {
                FriendlyName = "Tiltify API v5 Private Reference",
                IssueId = 294,
                Uri = "https://v5api.tiltify.com/api/private/openapi",
                Parser = "tiltify/TiltifyParser"
            },
            new
            {
                FriendlyName = "Tiltify API v5 Docs",
                IssueId = 294,
                Uri = "https://developers.tiltify.com/docs/api/authorization/oauth",
                Parser = "tiltify/TiltifyParser"
            },
            new
            {
                FriendlyName = "Tiltify API v5 Scopes",
                IssueId = 294,
                Uri = "https://developers.tiltify.com/docs/api/authorization/scopes",
                Parser = "tiltify/TiltifyParser"
            }
        ]);
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void TiltifyWebhookParser_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(TiltifyWebhookParser)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "Tiltify API v5 Webhook Verification",
                IssueId = 294,
                Uri = "https://developers.tiltify.com/docs/webhooks/receiving-webhooks/verifying",
                Parser = "tiltify/TiltifyParser"
            },
            new
            {
                FriendlyName = "Tiltify API v5 Webhook Events",
                IssueId = 294,
                Uri = "https://developers.tiltify.com/docs/webhooks/subscriptions/types-of-events",
                Parser = "tiltify/TiltifyParser"
            }
        ]);
    }

    #endregion DocParserAttribute

    #region ParseAndVerify

    [Theory]
    [InlineData(TiltifyWebhookParser.DirectDonationUpdatedEvent, "core.stream.charity_donation")]
    [InlineData(TiltifyWebhookParser.IndirectDonationUpdatedEvent, "core.stream.charity_donation")]
    [InlineData(TiltifyWebhookParser.DirectFactUpdatedEvent, "core.stream.charity_milestone")]
    [InlineData(TiltifyWebhookParser.IndirectFactUpdatedEvent, "core.stream.charity_milestone")]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithSupportedEvents_VerifiesTimestampedHmacAndNormalizesEventType(
        string tiltifyEventType,
        string expectedNormalizedType)
    {
        ArgumentNullException.ThrowIfNull(tiltifyEventType);

        const string secret = "tiltify-webhook-secret";
        DateTimeOffset now = new(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
        string timestamp = now.AddMinutes(-2).ToString("O");
        FakeTimeProvider timeProvider = new(now);

        string json = tiltifyEventType.EndsWith("donation_updated", StringComparison.Ordinal)
            ? $$"""
                {
                  "meta": {
                    "id": "meta-1",
                    "event_type": "{{tiltifyEventType}}",
                    "attempt": 1,
                    "generated_at": "2026-12-20T14:58:00Z"
                  },
                  "data": {
                    "id": "don-42",
                    "campaign_id": "camp-9",
                    "cause_id": "cause-3",
                    "donor_name": "Jordan",
                    "donor_comment": "For the kids!",
                    "amount": { "value": "25.50", "currency": "USD" },
                    "reward_id": "rew-7"
                  }
                }
                """
            : $$"""
                {
                  "meta": {
                    "id": "meta-2",
                    "event_type": "{{tiltifyEventType}}",
                    "attempt": 1,
                    "generated_at": "2026-12-20T14:58:00Z"
                  },
                  "data": {
                    "id": "fact-9",
                    "name": "Winter Drive",
                    "cause_id": "cause-3",
                    "amount_raised": { "value": "500.00", "currency": "USD" },
                    "goal": { "value": "1000.00", "currency": "USD" },
                    "total_amount_raised": { "value": "750.00", "currency": "USD" }
                  }
                }
                """;
        byte[] rawBody = Encoding.UTF8.GetBytes(json);
        string signature = ComputeTimestampedHmacSha256Base64(rawBody, timestamp, secret);

        TiltifyWebhookParseResult result = TiltifyWebhookParser.ParseAndVerify(
            rawBody,
            secret,
            signature,
            timestamp,
            timeProvider,
            versionHeader: "2025-01",
            usedMisspelledVersionHeader: true);

        _ = result.IsValid.Should().BeTrue();
        _ = result.Event.Should().NotBeNull();
        _ = result.Event!.EventType.Should().Be(tiltifyEventType);
        _ = result.Event.NormalizedEventType.Should().Be(expectedNormalizedType);
        _ = result.Event.Version.Should().Be("2025-01");
        _ = result.Event.UsedMisspelledVersionHeader.Should().BeTrue();

        if (tiltifyEventType.EndsWith("donation_updated", StringComparison.Ordinal))
        {
            _ = result.Event.Donation!.Amount!.Value.Should().Be(25.50m);
            _ = result.Event.Donation.Amount.Currency.Should().Be("USD");
            _ = result.Event.Donation.DonorName.Should().Be("Jordan");
            _ = result.Event.Donation.RewardId.Should().Be("rew-7");
        }
        else
        {
            _ = result.Event.Facts!.TotalAmountRaised!.Value.Should().Be(750.00m);
            _ = result.Event.Facts.Goal!.Value.Should().Be(1000.00m);
        }
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenTimestampOutsideFiveMinuteWindow_ReturnsExpiredTimestamp()
    {
        const string secret = "tiltify-webhook-secret";
        DateTimeOffset now = new(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
        string staleTimestamp = now.AddMinutes(-6).ToString("O");
        FakeTimeProvider timeProvider = new(now);
        byte[] rawBody = Encoding.UTF8.GetBytes("""{"meta":{"event_type":"public:direct:donation_updated"},"data":{"id":"d1"}}""");
        string signature = ComputeTimestampedHmacSha256Base64(rawBody, staleTimestamp, secret);

        TiltifyWebhookParseResult result = TiltifyWebhookParser.ParseAndVerify(
            rawBody,
            secret,
            signature,
            staleTimestamp,
            timeProvider);

        _ = result.IsValid.Should().BeFalse();
        _ = result.Status.Should().Be(TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.ExpiredTimestamp);
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenSignatureInvalid_ReturnsInvalidSignature()
    {
        DateTimeOffset now = new(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
        string timestamp = now.ToString("O");
        FakeTimeProvider timeProvider = new(now);
        byte[] rawBody = Encoding.UTF8.GetBytes("""{"meta":{"event_type":"public:direct:donation_updated"},"data":{"id":"d1"}}""");

        TiltifyWebhookParseResult result = TiltifyWebhookParser.ParseAndVerify(
            rawBody,
            "tiltify-webhook-secret",
            "bad-signature",
            timestamp,
            timeProvider);

        _ = result.IsValid.Should().BeFalse();
        _ = result.Status.Should().Be(TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.InvalidSignature);
    }

    [Fact]
    [Trait("Member", "ResolveVersionHeader")]
    public void ResolveVersionHeader_AcceptsCanonicalMisspelledAndMissingHeaders()
    {
        Dictionary<string, string?> canonical = new() { [TiltifyWebhookParser.VersionHeader] = "v5" };
        Dictionary<string, string?> misspelled = new() { [TiltifyWebhookParser.MisspelledVersionHeader] = "v5-typo" };
        Dictionary<string, string?> missing = [];

        _ = TiltifyWebhookParser.ResolveVersionHeader(canonical, out bool usedTypoCanonical).Should().Be("v5");
        _ = usedTypoCanonical.Should().BeFalse();

        _ = TiltifyWebhookParser.ResolveVersionHeader(misspelled, out bool usedTypoMisspelled).Should().Be("v5-typo");
        _ = usedTypoMisspelled.Should().BeTrue();

        _ = TiltifyWebhookParser.ResolveVersionHeader(missing, out bool usedTypoMissing).Should().BeNull();
        _ = usedTypoMissing.Should().BeFalse();
    }

    #endregion ParseAndVerify

    #region TiltifyClient

    [Fact]
    [Trait("Member", "BuildAuthorizeUri")]
    public void BuildAuthorizeUri_UsesV5AuthorizeEndpointAndQueryParameters()
    {
        using HttpClient httpClient = new();
        TiltifyClient client = new(httpClient);

        Uri authorizeUri = client.BuildAuthorizeUri(new()
        {
            ClientId = "tilt-client-1",
            RedirectUri = new("https://app.example.com/oauth/tiltify"),
            Scopes = ["public", "webhooks:write"],
            State = "csrf-123"
        });

        _ = authorizeUri.Should().HaveScheme("https")
            .And.HaveHost("v5api.tiltify.com")
            .And.HavePath("/oauth/authorize")
            .And.HaveQueryParameter("client_id", "tilt-client-1")
            .And.HaveQueryParameter("response_type", "code")
            .And.HaveQueryParameter("state", "csrf-123");
    }

    [Fact]
    [Trait("Member", "ExchangeTokenAsync")]
    public async Task ExchangeTokenAndV5RestEndpoints_AgainstKestrelFixture_ParsesAllResources()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? capturedGrantType = null;
        string? capturedAuthHeader = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapPost("/oauth/token", async (HttpRequest request) =>
        {
            IFormCollection form = await request.ReadFormAsync(ct);
            capturedGrantType = form["grant_type"];
            return Results.Content("""{"access_token":"tok-1","refresh_token":"ref-1","token_type":"bearer","expires_in":7200}""", "application/json");
        });
        _ = app.MapGet("/api/public/facts/{factId}", (string factId, HttpRequest request) =>
        {
            capturedAuthHeader = request.Headers.Authorization;
            return Results.Content($$"""{"data":{"id":"{{factId}}","name":"Main Event","amount_raised":{"value":"100.00","currency":"USD"},"goal":{"value":"500.00","currency":"USD"},"total_amount_raised":{"value":"250.00","currency":"USD"} } }""", "application/json");
        });
        _ = app.MapGet("/api/public/campaigns/{campaignId}/polls", (string campaignId) =>
        {
            _ = campaignId;
            return Results.Content("""{"data":[{"id":"poll-1","name":"Next Game","active":true,"amount_raised":{"value":"40.00","currency":"USD"},"options":[{"id":"opt-1","name":"Indies","amount_raised":{"value":"40.00","currency":"USD"},"quantity":2}]}]}""", "application/json");
        });
        _ = app.MapGet("/api/public/campaigns/{campaignId}/rewards", (string campaignId) =>
        {
            _ = campaignId;
            return Results.Content("""{"data":[{"id":"rew-1","name":"Drink Water","description":"Hydrate","amount":{"value":"10.00","currency":"USD"},"quantity":5,"quantity_remaining":3,"active":true}]}""", "application/json");
        });
        _ = app.MapGet("/api/public/campaigns/{campaignId}/milestones", (string campaignId) =>
        {
            _ = campaignId;
            return Results.Content("""{"data":[{"id":"ms-1","name":"100 Dollars","amount":{"value":"100.00","currency":"USD"},"active":true}]}""", "application/json");
        });
        _ = app.MapGet("/api/public/campaigns/{campaignId}/donations", (string campaignId, int? limit, string? after) =>
        {
            _ = campaignId;
            return Results.Content($$"""{"data":[{"id":"don-1","campaign_id":"camp-1","donor_name":"Sam","donor_comment":"{{limit}}:{{after}}","amount":{"value":"15.00","currency":"USD"},"completed_at":"2026-12-20T12:00:00Z"}]}""", "application/json");
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            using HttpClient httpClient = new();
            TiltifyClient client = new(httpClient, baseUri, new(baseUri, "/oauth/authorize"), new(baseUri, "/oauth/token"));

            TiltifyOAuthTokenResponse token = await client.ExchangeTokenAsync(new()
            {
                GrantType = "client_credentials",
                ClientId = "cid",
                ClientSecret = "csec"
            }, ct);
            TiltifyCampaignFacts facts = await client.GetCampaignFactsAsync(token.AccessToken!, "fact-42", ct);
            IReadOnlyList<TiltifyPoll> polls = await client.GetPollsAsync(token.AccessToken!, "camp-1", ct);
            IReadOnlyList<TiltifyReward> rewards = await client.GetRewardsAsync(token.AccessToken!, "camp-1", ct);
            IReadOnlyList<TiltifyMilestone> milestones = await client.GetMilestonesAsync(token.AccessToken!, "camp-1", ct);
            IReadOnlyList<TiltifyDonation> donations = await client.GetDonationsAsync(token.AccessToken!, "camp-1", limit: 25, after: "cur-9", ct);

            _ = capturedGrantType.Should().Be("client_credentials");
            _ = capturedAuthHeader.Should().Be("Bearer tok-1");
            _ = token.ExpiresIn.Should().Be(TimeSpan.FromHours(2));
            _ = facts.Id.Should().Be("fact-42");
            _ = facts.TotalAmountRaised!.Value.Should().Be(250m);
            _ = polls.Should().ContainSingle().Which.Options.Should().ContainSingle();
            _ = rewards.Should().ContainSingle().Which.QuantityRemaining.Should().Be(3);
            _ = milestones.Should().ContainSingle().Which.Amount!.Value.Should().Be(100m);
            _ = donations.Should().ContainSingle().Which.DonorComment.Should().Be("25:cur-9");
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion TiltifyClient

    private static string ComputeTimestampedHmacSha256Base64(byte[] rawBody, string timestamp, string secret)
    {
        byte[] prefix = Encoding.UTF8.GetBytes($"{timestamp}.");
        byte[] payload = new byte[prefix.Length + rawBody.Length];
        Buffer.BlockCopy(prefix, 0, payload, 0, prefix.Length);
        Buffer.BlockCopy(rawBody, 0, payload, prefix.Length, rawBody.Length);
        return Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload));
    }
}
