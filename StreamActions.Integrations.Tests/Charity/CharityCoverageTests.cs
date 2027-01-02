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

using Microsoft.Extensions.Time.Testing;
using StreamActions.Integrations.Charity.DonorDrive;
using StreamActions.Integrations.Charity.JustGiving;
using StreamActions.Integrations.Charity.StreamlabsCharity;
using StreamActions.Integrations.Charity.Tiltify;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tests.Charity;

public sealed class CharityCoverageTests
{
    #region Helpers

    /// <summary>
    /// Deterministic in-memory <see cref="HttpMessageHandler"/> for offline charity client tests.
    /// </summary>
    /// <param name="handler">Synchronous delegate constructing responses for each request.</param>
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        /// <summary>
        /// Gets the captured outgoing requests in arrival order.
        /// </summary>
        public List<HttpRequestMessage> Requests { get; } = [];

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add(request);
            return Task.FromResult(handler(request));
        }
    }

    /// <summary>
    /// Creates a JSON <see cref="HttpResponseMessage"/> with the given status code and body.
    /// </summary>
    /// <param name="json">The raw JSON payload.</param>
    /// <param name="statusCode">The HTTP status code.</param>
    /// <returns>The constructed response message.</returns>
    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    /// <summary>
    /// Computes the Base64 HMAC-SHA256 signature expected by Tiltify v5 webhooks.
    /// </summary>
    /// <param name="body">The raw UTF-8 request body.</param>
    /// <param name="secret">The webhook signing secret.</param>
    /// <param name="timestamp">The ISO-8601 timestamp string.</param>
    /// <returns>The Base64 signature header value.</returns>
    private static string SignTiltify(ReadOnlySpan<byte> body, string secret, string timestamp)
    {
        byte[] prefix = Encoding.UTF8.GetBytes($"{timestamp}.");
        byte[] payload = new byte[prefix.Length + body.Length];
        prefix.CopyTo(payload, 0);
        body.CopyTo(payload.AsSpan(prefix.Length));
        byte[] hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return Convert.ToBase64String(hash);
    }

    #endregion Helpers

    #region JustGivingQuotaGovernor

    [Fact]
    [Trait("Member", "GetDailyLimit")]
    public void GetDailyLimit_WhenUnknownTier_FallsBackToFreeTierLimit() =>
        _ = JustGivingQuotaGovernor.GetDailyLimit((JustGivingApiTiers)999)
            .Should().Be(JustGivingQuotaGovernor.FreeTierDailyLimit);

    [Fact]
    [Trait("Member", "RecordRateLimited")]
    public void RecordRateLimited_WithHttpHeadersDeltaDateRawAndEmpty_AppliesBackoff()
    {
        DateTimeOffset start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(start);
        JustGivingQuotaGovernor governor = new(JustGivingApiTiers.Free, time);

        using HttpResponseMessage deltaResponse = new(HttpStatusCode.TooManyRequests);
        deltaResponse.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(5));
        governor.RecordRateLimited(deltaResponse.Headers);
        _ = governor.GetSnapshot().RetryAfterUntilUtc.Should().Be(start.AddSeconds(5));

        using HttpResponseMessage dateResponse = new(HttpStatusCode.TooManyRequests);
        DateTimeOffset futureDate = start.AddSeconds(30);
        dateResponse.Headers.RetryAfter = new RetryConditionHeaderValue(futureDate);
        governor.RecordRateLimited(dateResponse.Headers);
        _ = governor.GetSnapshot().RetryAfterUntilUtc.Should().Be(futureDate);

        using HttpResponseMessage rawResponse = new(HttpStatusCode.TooManyRequests);
        _ = rawResponse.Headers.TryAddWithoutValidation("Retry-After", "2026-06-01T12:01:00Z");
        governor.RecordRateLimited(rawResponse.Headers);
        _ = governor.GetSnapshot().RetryAfterUntilUtc.Should().Be(new DateTimeOffset(2026, 6, 1, 12, 1, 0, TimeSpan.Zero));

        using HttpResponseMessage zeroDeltaResponse = new(HttpStatusCode.TooManyRequests);
        zeroDeltaResponse.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
        governor.RecordRateLimited(zeroDeltaResponse.Headers);
        _ = governor.GetSnapshot().RetryAfterUntilUtc.Should().Be(new DateTimeOffset(2026, 6, 1, 12, 1, 0, TimeSpan.Zero));

        JustGivingQuotaGovernor fresh = new(JustGivingApiTiers.Free, time);
        fresh.RecordRateLimited((HttpResponseHeaders?)null);
        _ = fresh.GetSnapshot().RetryAfterUntilUtc.Should().Be(start.AddSeconds(1));

        JustGivingQuotaGovernor pastDateGovernor = new(JustGivingApiTiers.Free, time);
        pastDateGovernor.RecordRateLimited("Mon, 01 Jun 2026 11:00:00 GMT");
        _ = pastDateGovernor.GetSnapshot().RetryAfterUntilUtc.Should().Be(start.AddSeconds(1));

        JustGivingQuotaGovernor dailyGovernor = new(JustGivingApiTiers.Free, time);
        for (int index = 0; index < JustGivingQuotaGovernor.FreeTierDailyLimit; index++)
        {
            if (index > 0 && index % JustGivingQuotaGovernor.MaxCallsPerSecond == 0)
            {
                time.Advance(TimeSpan.FromSeconds(2));
            }

            _ = dailyGovernor.TryAcquire(out _, out _).Should().BeTrue();
        }

        _ = dailyGovernor.TryAcquire(out string? dailyReason, out TimeSpan? dailyRetry).Should().BeFalse();
        _ = dailyReason.Should().Contain("daily quota limit");
        _ = dailyRetry.Should().BePositive();
    }

    #endregion JustGivingQuotaGovernor

    #region JustGivingClient

    [Fact]
    [Trait("Member", "BuildAuthorizeUri")]
    public void JustGivingClient_BuildAuthorizeUri_IncludesScopeAndDefaultPkceMethod()
    {
        using HttpClient httpClient = new();
        JustGivingClient client = new(httpClient);

        Uri authorizeUri = client.BuildAuthorizeUri(new JustGivingOAuthAuthorizeRequest
        {
            ClientId = "jg-client",
            RedirectUri = new Uri("https://app.example/callback"),
            Scope = "openid profile",
            State = "csrf",
            CodeChallenge = "challenge-value"
        });

        _ = authorizeUri.Query.Should().Contain("scope=openid%20profile")
            .And.Contain("code_challenge_method=S256")
            .And.Contain("svv=jg");
    }

    [Fact]
    [Trait("Member", "ExchangeTokenAsync")]
    public async Task JustGivingClient_ExchangeTokenAsync_PostsFormFieldsAndHandlesEmptyResponse()
    {
        int call = 0;
        string? capturedForm = null;
        using StubHttpMessageHandler handler = new(request =>
        {
            call++;
            capturedForm = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return call == 1
                ? JsonResponse("""{"access_token":"jg-at","refresh_token":"jg-rt","token_type":"bearer","expires_in":3600}""")
                : JsonResponse("null");
        });
        using HttpClient httpClient = new(handler);
        JustGivingClient client = new(
            httpClient,
            new Uri("http://127.0.0.1:5000/jg/consumer/app/"),
            new Uri("http://127.0.0.1:5000/authorize"),
            new Uri("http://127.0.0.1:5000/token"),
            allowLoopbackForTesting: true);

        JustGivingOAuthTokenResponse token = await client.ExchangeTokenAsync(
            new JustGivingOAuthTokenRequest
            {
                GrantType = "authorization_code",
                ClientId = "client",
                ClientSecret = "secret",
                Code = "code-1",
                CodeVerifier = "verifier-1",
                RefreshToken = "refresh-1",
                RedirectUri = new Uri("https://app.example/cb")
            },
            TestContext.Current.CancellationToken);

        _ = token.AccessToken.Should().Be("jg-at");
        _ = token.ExpiresIn.Should().Be(TimeSpan.FromHours(1));
        _ = capturedForm.Should().Contain("code=code-1")
            .And.Contain("code_verifier=verifier-1")
            .And.Contain("refresh_token=refresh-1")
            .And.Contain("redirect_uri=");

        _ = await FluentActions.Awaiting(() => client.ExchangeTokenAsync(
                new JustGivingOAuthTokenRequest
                {
                    GrantType = "authorization_code",
                    ClientId = "client",
                    ClientSecret = "secret"
                },
                TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();

        JustGivingOAuthTokenResponse emptyExpires = new();
        _ = emptyExpires.ExpiresIn.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "GetFundraisingPageAsync")]
    public async Task JustGivingClient_GetJsonAsync_HandlesQuotaBlockAndRateLimit429And403()
    {
        int call = 0;
        using StubHttpMessageHandler handler = new(_ =>
        {
            call++;
            if (call == 1)
            {
                HttpResponseMessage tooMany = new(HttpStatusCode.TooManyRequests);
                tooMany.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
                return tooMany;
            }

            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });
        FakeTimeProvider time = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        JustGivingQuotaGovernor governor = new(JustGivingApiTiers.Free, time);
        using HttpClient httpClient = new(handler);
        JustGivingClient client = new(
            httpClient,
            new Uri("http://127.0.0.1:5000/jg/consumer/app"),
            null,
            null,
            governor,
            time,
            allowLoopbackForTesting: true);

        _ = await FluentActions.Awaiting(() => client.GetFundraisingPageAsync("sub-key", "demo", cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<HttpRequestException>();
        _ = await FluentActions.Awaiting(() => client.GetFundraisingPageAsync("sub-key", "demo", cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();

        time.Advance(TimeSpan.FromSeconds(15));
        _ = await FluentActions.Awaiting(() => client.GetFundraisingPageAsync("sub-key", "demo", cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<HttpRequestException>();
        _ = governor.GetSnapshot().IsQuotaExhaustedHalted.Should().BeTrue();

        Action futureStart = () => JustGivingClient.ValidateDateRange(time.GetUtcNow().AddHours(1), time.GetUtcNow().AddHours(2), time);
        _ = futureStart.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("startUtc");

        Action relativeBase = () => _ = new JustGivingClient(httpClient, new Uri("/jg/consumer/app/", UriKind.Relative), null, null);
        _ = relativeBase.Should().Throw<ArgumentException>().WithParameterName("candidate");

        Action wrongHost = () => _ = new JustGivingClient(httpClient, new Uri("https://example.com/jg/consumer/app/"), null, null);
        _ = wrongHost.Should().Throw<ArgumentException>().WithParameterName("candidate");
    }

    #endregion JustGivingClient

    #region JustGivingJsonParser

    [Fact]
    [Trait("Member", "ParseFundraisingPage")]
    public void JustGivingJsonParser_ParseFundraisingPage_ParsesMilestonesAndBooleanVariants()
    {
        string json = """
        {
          "pageId": "101",
          "pageShortName": "demo-page",
          "title": 123,
          "currencyCode": { "ignored": true },
          "totalRaisedOnline": "150.50",
          "totalRaisedOffline": 49.50,
          "charityId": "77",
          "milestones": [
            "ignored-item",
            { "id": "m1", "name": "First", "targetAmount": "100", "isAchieved": true },
            { "id": "m2", "name": "Second", "amount": 500, "achieved": false },
            { "id": "m3", "name": "Third", "targetAmount": 150, "isAchieved": "true" },
            { "id": "m4", "name": "Fourth", "targetAmount": 250, "isAchieved": "not-bool" }
          ]
        }
        """;

        JustGivingFundraisingPage page = JustGivingJsonParser.ParseFundraisingPage(json);
        _ = page.PageId.Should().Be(101);
        _ = page.Title.Should().Be("123");
        _ = page.CurrencyCode.Should().BeNull();
        _ = page.Milestones.Should().HaveCount(4);
        _ = page.Milestones![0].IsAchieved.Should().BeTrue();
        _ = page.Milestones[1].IsAchieved.Should().BeFalse();
        _ = page.Milestones[2].IsAchieved.Should().BeTrue();
        _ = page.Milestones[3].IsAchieved.Should().BeFalse();

        JustGivingFundraisingPage nonObject = JustGivingJsonParser.ParseFundraisingPage("[]");
        _ = nonObject.PageId.Should().BeNull();

        JustGivingDonationsPage donationsPage = JustGivingJsonParser.ParseDonationsPage("""{"DONATIONS":["skip-me"]}""");
        _ = donationsPage.Donations.Should().BeEmpty();

        _ = JustGivingJsonParser.ParseTimestampUtc("/Date(99999999999999999)/").Should().BeNull();
    }

    #endregion JustGivingJsonParser

    #region TiltifyModels

    [Fact]
    [Trait("Member", "TiltifyJsonParser")]
    public void TiltifyJsonParser_CoversAllScalarTypesMoneyAndPollEdgeCases()
    {
        using JsonDocument doc = JsonDocument.Parse("""
        {
          "strNum": 42,
          "strObj": { "x": 1 },
          "decNull": null,
          "decNum": 12.5,
          "decHuge": 1e100,
          "decBad": "nope",
          "decObj": {},
          "intNull": null,
          "intStr": "19",
          "intBad": "abc",
          "intObj": [],
          "boolFalse": false,
          "boolStr": "true",
          "boolBad": "maybe",
          "boolNum": 1,
          "tsEpoch": 1700000000,
          "tsHuge": 99999999999999999,
          "tsBool": true,
          "tsBlank": "   ",
          "UPPER": "matched",
          "moneyNotObj": "bad"
        }
        """);
        JsonElement root = doc.RootElement;

        _ = TiltifyJsonParser.ReadString(root, "strNum").Should().Be("42");
        _ = TiltifyJsonParser.ReadString(root, "strObj").Should().BeNull();
        _ = TiltifyJsonParser.ReadDecimal(root, "decNull").Should().BeNull();
        _ = TiltifyJsonParser.ReadDecimal(root, "decNum").Should().Be(12.5m);
        Action hugeDecimal = () => _ = TiltifyJsonParser.ReadDecimal(root, "decHuge");
        _ = hugeDecimal.Should().Throw<OverflowException>();
        _ = TiltifyJsonParser.ReadDecimal(root, "decBad").Should().BeNull();
        _ = TiltifyJsonParser.ReadDecimal(root, "decObj").Should().BeNull();
        _ = TiltifyJsonParser.ReadInt32(root, "intNull").Should().BeNull();
        _ = TiltifyJsonParser.ReadInt32(root, "intStr").Should().Be(19);
        _ = TiltifyJsonParser.ReadInt32(root, "intBad").Should().BeNull();
        _ = TiltifyJsonParser.ReadInt32(root, "intObj").Should().BeNull();
        _ = TiltifyJsonParser.ReadBoolean(root, "boolFalse").Should().BeFalse();
        _ = TiltifyJsonParser.ReadBoolean(root, "boolStr").Should().BeTrue();
        _ = TiltifyJsonParser.ReadBoolean(root, "boolBad").Should().BeNull();
        _ = TiltifyJsonParser.ReadBoolean(root, "boolNum").Should().BeNull();
        _ = TiltifyJsonParser.ReadTimestampUtc(root, "tsEpoch").Should().Be(DateTimeOffset.FromUnixTimeSeconds(1700000000));
        _ = TiltifyJsonParser.ReadTimestampUtc(root, "tsHuge").Should().BeNull();
        _ = TiltifyJsonParser.ReadTimestampUtc(root, "tsBool").Should().BeNull();
        _ = TiltifyJsonParser.ReadTimestampUtc(root, "tsBlank").Should().BeNull();
        _ = TiltifyJsonParser.ReadString(root, "upper").Should().Be("matched");
        _ = TiltifyJsonParser.ReadMoney(root, "moneyNotObj").Should().BeNull();

        using JsonDocument nonObjectDoc = JsonDocument.Parse("[]");
        _ = TiltifyJsonParser.TryGetProperty(nonObjectDoc.RootElement, ["id"], out _).Should().BeFalse();
        _ = TiltifyJsonParser.ParsePollsResponse("{}").Should().BeEmpty();

        using JsonDocument pollDoc = JsonDocument.Parse("""{"id":"p1","options":["skip-me",{"id":"o1","name":"Yes","quantity":"3"}]}""");
        TiltifyPoll poll = TiltifyJsonParser.ParsePoll(pollDoc.RootElement);
        _ = poll.Options.Should().ContainSingle();
        _ = poll.Options![0].Quantity.Should().Be(3);

        TiltifyOAuthTokenResponse noExpiry = new();
        _ = noExpiry.ExpiresIn.Should().BeNull();
    }

    #endregion TiltifyModels

    #region TiltifyClient

    [Fact]
    [Trait("Member", "ExchangeTokenAsync")]
    public async Task TiltifyClient_ExchangeTokenAsync_IncludesAllOptionalFieldsAndRejectsNull()
    {
        int call = 0;
        string? capturedForm = null;
        using StubHttpMessageHandler handler = new(request =>
        {
            call++;
            capturedForm = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return call == 1
                ? JsonResponse("""{"access_token":"t-at","expires_in":7200}""")
                : JsonResponse("null");
        });
        using HttpClient httpClient = new(handler);
        TiltifyClient client = new(
            httpClient,
            new Uri("http://127.0.0.1:5000"),
            new Uri("http://127.0.0.1:5000/oauth/authorize"),
            new Uri("http://127.0.0.1:5000/oauth/token"));

        TiltifyOAuthTokenResponse token = await client.ExchangeTokenAsync(
            new TiltifyOAuthTokenRequest
            {
                GrantType = "authorization_code",
                ClientId = "cid",
                ClientSecret = "csec",
                Code = "code-1",
                RefreshToken = "rt-1",
                RedirectUri = new Uri("https://app.example/cb"),
                Scope = "public"
            },
            TestContext.Current.CancellationToken);

        _ = token.ExpiresIn.Should().Be(TimeSpan.FromHours(2));
        _ = capturedForm.Should().Contain("code=code-1")
            .And.Contain("refresh_token=rt-1")
            .And.Contain("redirect_uri=")
            .And.Contain("scope=public");

        _ = await FluentActions.Awaiting(() => client.ExchangeTokenAsync(
                new TiltifyOAuthTokenRequest { GrantType = "client_credentials", ClientId = "cid", ClientSecret = "csec" },
                TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>();

        Action invalidLimit = () => _ = TiltifyClient.BuildCampaignDonationsUri(new Uri("https://v5api.tiltify.com"), "camp-1", 0, null);
        _ = invalidLimit.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("limit");
    }

    #endregion TiltifyClient

    #region TiltifyWebhookParser

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void TiltifyWebhookParser_HandlesMalformedPayloadsAndHeaderCaseFallback()
    {
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);
        string timestamp = now.ToString("O");
        const string secret = "tiltify-secret";

        string[] malformedBodies =
        [
            "{not-json",
            "[]",
            """{"data":{}}""",
            """{"meta":{"event_type":"unknown"},"data":{}}""",
            """{"meta":{"event_type":"public:direct:donation_updated"}}"""
        ];

        foreach (string json in malformedBodies)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            string sig = SignTiltify(body, secret, timestamp);
            TiltifyWebhookParseResult result = TiltifyWebhookParser.ParseAndVerify(body, secret, sig, timestamp, time);
            _ = result.Status.Should().Be(TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload);
        }

        byte[] validBody = Encoding.UTF8.GetBytes("""{"meta":{"id":"m1","event_type":"public:direct:fact_updated"},"data":{"id":"f1"}}""");
        const string numericTimestamp = "1700000000";
        string numericSig = SignTiltify(validBody, secret, numericTimestamp);
        TiltifyWebhookParseResult expiredNumeric = TiltifyWebhookParser.ParseAndVerify(validBody, secret, numericSig, numericTimestamp, time);
        _ = expiredNumeric.Status.Should().Be(TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.ExpiredTimestamp);

        Dictionary<string, string?> headers = new(StringComparer.Ordinal)
        {
            ["x-tiltify-version"] = "v5"
        };
        string? resolved = TiltifyWebhookParser.ResolveVersionHeader(headers, out bool misspelled);
        _ = resolved.Should().Be("v5");
        _ = misspelled.Should().BeFalse();
    }

    #endregion TiltifyWebhookParser

    #region DonorDriveModels

    [Fact]
    [Trait("Member", "FindById")]
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Explicitly verifies the string overload of ValidateTenantHost rejects whitespace input.")]
    public void DonorDriveTenantPresets_FindByIdAndValidateTenantHost_CoverAllBranches()
    {
        _ = DonorDriveTenantPresets.FindById(null).Should().BeNull();
        _ = DonorDriveTenantPresets.FindById(" ").Should().BeNull();
        _ = DonorDriveTenantPresets.FindById("EXTRA-LIFE").Should().Be(DonorDriveTenantPresets.ExtraLife);
        _ = DonorDriveTenantPresets.FindById("unknown").Should().BeNull();

        _ = DonorDriveTenantPresets.ValidateTenantHost("   ", out _, out string? blankError).Should().BeFalse();
        _ = blankError.Should().NotBeNullOrWhiteSpace();

        _ = DonorDriveTenantPresets.ValidateTenantHost((Uri?)null, out _, out string? nullError).Should().BeFalse();
        _ = nullError.Should().NotBeNullOrWhiteSpace();

        _ = DonorDriveTenantPresets.ValidateTenantHost(new Uri("https://[::ffff:127.0.0.1]/"), out _, out _).Should().BeFalse();
        _ = DonorDriveTenantPresets.ValidateTenantHost(new Uri("https://[::ffff:10.0.0.1]/"), out _, out _).Should().BeFalse();
        _ = DonorDriveTenantPresets.ValidateTenantHost(new Uri("https://[fc00::1]/"), out _, out _).Should().BeFalse();
        _ = DonorDriveTenantPresets.ValidateTenantHost(new Uri("https://[fe80::1]/"), out _, out _).Should().BeFalse();
        _ = DonorDriveTenantPresets.ValidateTenantHost(new Uri("https://[2001:4860:4860::8888]/"), out Uri? validV6, out _).Should().BeTrue();
        _ = validV6.Should().NotBeNull();
    }

    [Fact]
    [Trait("Member", "DonorDriveJsonParser")]
    public void DonorDriveJsonParser_CoversBooleanAndStringFallbackBranches()
    {
        string donationsJson = """
        [
          { "donationID": 123, "displayName": {}, "isRegFee": false },
          { "donationID": "d2", "isRegFee": "true" },
          { "donationID": "d3", "isRegFee": "nope" },
          { "donationID": "d4", "isRegFee": 1 }
        ]
        """;

        IReadOnlyList<DonorDriveDonation> donations = DonorDriveJsonParser.ParseDonations(donationsJson);
        _ = donations.Should().HaveCount(4);
        _ = donations[0].DonationId.Should().Be("123");
        _ = donations[0].DisplayName.Should().BeNull();
        _ = donations[0].IsRegFee.Should().BeFalse();
        _ = donations[1].IsRegFee.Should().BeTrue();
        _ = donations[2].IsRegFee.Should().BeNull();
        _ = donations[3].IsRegFee.Should().BeNull();

        _ = DonorDriveJsonParser.ParseDonations("{}").Should().BeEmpty();
        _ = DonorDriveJsonParser.ParseParticipant("[]").ParticipantId.Should().BeNull();
        _ = DonorDriveJsonParser.ParseParticipant("""{"DISPLAYNAME":"Upper"}""").DisplayName.Should().Be("Upper");
    }

    #endregion DonorDriveModels

    #region DonorDriveClient

    [Fact]
    [Trait("Member", "DonorDriveClient")]
    public async Task DonorDriveClient_PublicConstructorValidationAndRawEtag_WorkAsExpected()
    {
        using StubHttpMessageHandler handler = new(request =>
        {
            _ = request;
            HttpResponseMessage response = JsonResponse("""{"participantID":1,"displayName":"Hero"}""");
            _ = response.Headers.TryAddWithoutValidation("ETag", "raw-etag-no-quotes");
            return response;
        });
        using HttpClient httpClient = new(handler);

        DonorDriveClient prodClient = new(httpClient);
        _ = await FluentActions.Awaiting(() => prodClient.GetParticipantAsync(new Uri("http://localhost:5000"), 1, cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("tenantBaseUri");

        DonorDriveClient testClient = new(httpClient, new FakeTimeProvider(), allowLoopbackForTesting: true);
        DonorDrivePollResult<DonorDriveParticipant> result = await testClient.GetParticipantAsync(
            new Uri("http://127.0.0.1:5000"),
            1,
            cancellationToken: TestContext.Current.CancellationToken);
        _ = result.ETag.Should().Be("raw-etag-no-quotes");
    }

    #endregion DonorDriveClient

    #region StreamlabsCharityModels

    [Fact]
    [Trait("Member", "StreamlabsCharityJsonParser")]
    public void StreamlabsCharityJsonParser_CoversBooleanAndStringFallbackBranches()
    {
        string milestonesJson = """
        [
          { "id": 7, "title": {}, "is_reached": true },
          { "id": "m2", "is_reached": false },
          { "id": "m3", "is_reached": "true" },
          { "id": "m4", "is_reached": "nope" },
          { "id": "m5", "is_reached": 0 }
        ]
        """;

        IReadOnlyList<StreamlabsCharityMilestone> milestones = StreamlabsCharityJsonParser.ParseMilestones(milestonesJson);
        _ = milestones.Should().HaveCount(5);
        _ = milestones[0].Id.Should().Be("7");
        _ = milestones[0].Title.Should().BeNull();
        _ = milestones[0].IsReached.Should().BeTrue();
        _ = milestones[1].IsReached.Should().BeFalse();
        _ = milestones[2].IsReached.Should().BeTrue();
        _ = milestones[3].IsReached.Should().BeNull();
        _ = milestones[4].IsReached.Should().BeNull();

        _ = StreamlabsCharityJsonParser.ParseMembers("{}").Should().BeEmpty();
        _ = StreamlabsCharityJsonParser.ParseCampaign("[]").Title.Should().BeNull();
        _ = StreamlabsCharityJsonParser.ParseCampaign("""{"TITLE":"Upper"}""").Title.Should().Be("Upper");
    }

    #endregion StreamlabsCharityModels

    #region StreamlabsCharityPollingClient

    [Fact]
    [Trait("Member", "ValidateBaseUri")]
    public void StreamlabsCharityPollingClient_PublicConstructorAndValidateBaseUri_EnforceRules()
    {
        using HttpClient httpClient = new();
        StreamlabsCharityPollingClient publicClient = new(httpClient);
        _ = publicClient.Should().NotBeNull();

        Action relative = () => _ = StreamlabsCharityPollingClient.ValidateBaseUri(new Uri("/relative", UriKind.Relative));
        _ = relative.Should().Throw<ArgumentException>().WithParameterName("candidate");

        Action userInfo = () => _ = StreamlabsCharityPollingClient.ValidateBaseUri(new Uri("https://user:pass@streamlabscharity.com/"));
        _ = userInfo.Should().Throw<ArgumentException>().WithParameterName("candidate");
    }

    [Fact]
    [Trait("Member", "GetTeamCampaignAsync")]
    public async Task StreamlabsCharityPollingClient_WhenEndpointReturns400_ReturnsNonSuccessWithoutFallback()
    {
        using StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
        using HttpClient httpClient = new(handler);
        StreamlabsCharityPollingClient client = new(
            httpClient,
            new Uri("http://127.0.0.1:5000"),
            new FakeTimeProvider(),
            allowLoopbackForTesting: true);

        StreamlabsCharityPollResult<StreamlabsCharityCampaign> result = await client.GetTeamCampaignAsync(
            "team-slug",
            "campaign-slug",
            TestContext.Current.CancellationToken);

        _ = result.IsSuccess.Should().BeFalse();
        _ = result.IsEndpointUnavailable.Should().BeFalse();
        _ = result.FallbackToSocketOnly.Should().BeFalse();
        _ = result.StatusCode.Should().Be(400);
        _ = result.ErrorMessage.Should().Contain("400");
    }

    #endregion StreamlabsCharityPollingClient
}
