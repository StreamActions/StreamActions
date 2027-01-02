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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Attributes;
using StreamActions.Integrations.Charity.JustGiving;
using System.Net;

namespace StreamActions.Integrations.Tests.Charity;

public sealed class JustGivingClientAndQuotaTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void JustGivingClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(JustGivingClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "JustGiving Blackbaud SKY API",
                IssueId = 296,
                Uri = "https://developer.sky.blackbaud.com/developer/apis/jg-consumer?export=true&api-version=2022-04-01-preview",
                Parser = "justgiving/JustGivingParser"
            },
            new
            {
                FriendlyName = "JustGiving Developer Portal",
                IssueId = 296,
                Uri = "https://apisupport.justgiving.com/for-developers",
                Parser = "justgiving/JustGivingParser"
            }
        ]);
    }

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void JustGivingQuotaGovernor_IsNotDecoratedWithDocParserAttribute() => _ = typeof(JustGivingQuotaGovernor)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().BeEmpty();

    #endregion DocParserAttribute

    #region OAuthAndPkce

    [Fact]
    [Trait("Member", "BuildAuthorizeUri")]
    public void BuildAuthorizeUri_IncludesSvvJgAndPkceS256Parameters()
    {
        JustGivingPkceChallenge pkce = JustGivingClient.CreatePkceChallenge("deterministic-verifier-for-test-only");
        using HttpClient httpClient = new();
        JustGivingClient client = new(httpClient);

        Uri authorizeUri = client.BuildAuthorizeUri(new()
        {
            ClientId = "bb-client",
            RedirectUri = new("https://app.example.com/oauth/justgiving"),
            State = "state-1",
            CodeChallenge = pkce.CodeChallenge,
            CodeChallengeMethod = pkce.CodeChallengeMethod
        });

        _ = authorizeUri.Should().HaveScheme("https")
            .And.HaveHost("app.justgiving.com")
            .And.HavePath("/oauth/authorize")
            .And.HaveQueryParameter("svv", "jg")
            .And.HaveQueryParameter("code_challenge_method", "S256")
            .And.HaveQueryParameter("code_challenge", pkce.CodeChallenge);
    }

    [Fact]
    [Trait("Member", "ValidateApiBaseUri")]
    public void Constructor_WhenGivenLegacyApiJustGivingHost_ThrowsArgumentException()
    {
        using HttpClient httpClient = new();
        Action act = () => _ = new JustGivingClient(
            httpClient,
            new("https://api.justgiving.com/app123/v1/"),
            JustGivingClient.DefaultAuthorizeUri,
            JustGivingClient.DefaultTokenUri,
            allowLoopbackForTesting: true);

        _ = act.Should().Throw<ArgumentException>().WithMessage("*api.justgiving.com*");
    }

    #endregion OAuthAndPkce

    #region DateRangeAndTimestamps

    [Fact]
    [Trait("Member", "ValidateDateRange")]
    public void ValidateDateRange_RejectsRangeOverThreeMonthsAndFutureDates()
    {
        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);

        Action tooWide = () => JustGivingClient.ValidateDateRange(now.AddMonths(-4), now, timeProvider);
        Action futureEnd = () => JustGivingClient.ValidateDateRange(now.AddDays(-5), now.AddDays(1), timeProvider);
        Action inverted = () => JustGivingClient.ValidateDateRange(now.AddDays(-1), now.AddDays(-5), timeProvider);
        Action valid = () => JustGivingClient.ValidateDateRange(now.AddMonths(-3), now, timeProvider);

        _ = tooWide.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*3 calendar months*");
        _ = futureEnd.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*future*");
        _ = inverted.Should().Throw<ArgumentOutOfRangeException>();
        _ = valid.Should().NotThrow();
    }

    [Theory]
    [InlineData("/Date(1700000000000+0000)/", 2023, 11, 14, 22, 13, 20)]
    [InlineData("2026-12-20T15:30:45Z", 2026, 12, 20, 15, 30, 45)]
    [Trait("Member", "ParseTimestampUtc")]
    public void ParseTimestampUtc_SupportsLegacyAspNetAjaxAndIso8601(
        string raw,
        int year,
        int month,
        int day,
        int hour,
        int minute,
        int second)
    {
        DateTimeOffset? parsed = JustGivingJsonParser.ParseTimestampUtc(raw);

        _ = parsed.Should().Be(new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero));
    }

    #endregion DateRangeAndTimestamps

    #region QuotaGovernorAndClient

    [Theory]
    [InlineData(JustGivingApiTiers.Free, 1_000)]
    [InlineData(JustGivingApiTiers.Standard, 25_000)]
    [InlineData(JustGivingApiTiers.Partner, 500_000)]
    [Trait("Member", "JustGivingQuotaGovernor")]
    public void GetDailyLimit_ReturnsExpectedBlackbaudTierCap(JustGivingApiTiers tier, int expectedLimit) =>
        _ = JustGivingQuotaGovernor.GetDailyLimit(tier).Should().Be(expectedLimit);

    [Fact]
    [Trait("Member", "JustGivingQuotaGovernor")]
    public void QuotaGovernor_Enforces10CallsPerSecond429RetryAfter403HaltAndUtcMidnightReset()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 23, 50, 0, TimeSpan.Zero));
        JustGivingQuotaGovernor governor = new(JustGivingApiTiers.Free, timeProvider);

        for (int i = 0; i < 10; i++)
        {
            _ = governor.TryAcquire(out _, out _).Should().BeTrue();
        }

        _ = governor.TryAcquire(out string? burstReason, out TimeSpan? burstRetry).Should().BeFalse();
        _ = burstReason.Should().Contain("10 calls/sec");
        _ = burstRetry.Should().BePositive();

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        _ = governor.TryAcquire(out _, out _).Should().BeTrue();

        governor.RecordRateLimited("5");
        _ = governor.TryAcquire(out string? retryReason, out _).Should().BeFalse();
        _ = retryReason.Should().Contain("429");

        timeProvider.Advance(TimeSpan.FromSeconds(5));
        _ = governor.TryAcquire(out _, out _).Should().BeTrue();

        governor.RecordQuotaForbidden();
        JustGivingQuotaSnapshot halted = governor.GetSnapshot();
        _ = halted.IsQuotaExhaustedHalted.Should().BeTrue();
        _ = halted.NextDailyResetUtc.Should().Be(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero));
        _ = governor.TryAcquire(out _, out _).Should().BeFalse();

        // Advance past 00:00 UTC to verify clean reset.
        timeProvider.Advance(TimeSpan.FromMinutes(11));
        JustGivingQuotaSnapshot reset = governor.GetSnapshot();
        _ = reset.IsQuotaExhaustedHalted.Should().BeFalse();
        _ = reset.DailyUsed.Should().Be(0);
        _ = governor.TryAcquire(out _, out _).Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "BuildFundraisingPageUri")]
    public void BuildFundraisingPageUri_UsesConsumerAppPrefixAndEscapesSegments()
    {
        _ = JustGivingClient.DefaultApiBaseUri.Should().Be(new Uri("https://api.sky.blackbaud.com/jg/consumer/app/"));

        Uri defaultPrefixUri = JustGivingClient.BuildFundraisingPageUri(JustGivingClient.DefaultApiBaseUri, "stream-aid");
        Uri idPrefixUri = JustGivingClient.BuildFundraisingPageUri(JustGivingClient.DefaultApiBaseUri, "12345", prefix: "ID");
        Action blankPrefix = () => _ = JustGivingClient.BuildFundraisingPageUri(JustGivingClient.DefaultApiBaseUri, "stream-aid", prefix: " ");
        Action blankShortName = () => _ = JustGivingClient.BuildFundraisingPageUri(JustGivingClient.DefaultApiBaseUri, " ");

        _ = defaultPrefixUri.Should().Be(new Uri("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/page/stream-aid"));
        _ = idPrefixUri.Should().Be(new Uri("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/ID/12345"));
        _ = blankPrefix.Should().Throw<ArgumentException>();
        _ = blankShortName.Should().Throw<ArgumentException>();
    }

    [Fact]
    [Trait("Member", "BuildPageDonationsUri")]
    public void BuildPageDonationsUri_UsesConsumerEndpointWithPascalCaseCursorParameters()
    {
        Uri withoutQuery = JustGivingClient.BuildPageDonationsUri(JustGivingClient.DefaultApiBaseUri, "stream-aid");
        Uri withCursor = JustGivingClient.BuildPageDonationsUri(
            JustGivingClient.DefaultApiBaseUri,
            "stream-aid",
            pageSize: 25,
            pageCursor: "cursor-abc");

        _ = withoutQuery.Should().Be(new Uri("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/page/stream-aid/donations"));
        _ = withCursor.Should().Be(new Uri("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/page/stream-aid/donations?PageSize=25&PageCursor=cursor-abc"));
    }

    [Fact]
    [Trait("Member", "ParseFundraisingPage")]
    public void ParseFundraisingPage_ReadsNestedCharityIdAndFallsBackToTopLevelCharityId()
    {
        JustGivingFundraisingPage nested = JustGivingJsonParser.ParseFundraisingPage("""{"pageId":1,"charity":{"id":98765,"name":"Example Charity"}}""");
        JustGivingFundraisingPage fallback = JustGivingJsonParser.ParseFundraisingPage("""{"pageId":2,"charityId":54321}""");

        _ = nested.CharityId.Should().Be(98765);
        _ = fallback.CharityId.Should().Be(54321);
    }

    [Fact]
    [Trait("Member", "ParseDonationsPage")]
    public void ParseDonationsPage_CapturesCursorMetadataErrorMessageAndDelegatesFromParseDonations()
    {
        const string json = """
            {
              "id": "page-42",
              "page_short_name": "stream-aid",
              "error_message": "partial warning",
              "pagination": {
                "totalPages": 3,
                "pageSizeRequested": 10,
                "pageSizeReturned": 1,
                "totalResults": 21,
                "nextPageCursor": "cursor-next"
              },
              "donations": [
                {
                  "id": "jg-1",
                  "donorDisplayName": "Alex",
                  "amount": 20.0,
                  "currencyCode": "GBP",
                  "donationDate": "\/Date(1700000000000+0000)\/"
                }
              ]
            }
            """;

        JustGivingDonationsPage page = JustGivingJsonParser.ParseDonationsPage(json);
        IReadOnlyList<JustGivingDonation> donations = JustGivingJsonParser.ParseDonations(json);

        _ = page.Should().BeEquivalentTo(new
        {
            Id = "page-42",
            PageShortName = "stream-aid",
            ErrorMessage = "partial warning",
            Pagination = new
            {
                TotalPages = 3,
                PageSizeRequested = 10,
                PageSizeReturned = 1,
                TotalResults = 21,
                NextPageCursor = "cursor-next"
            }
        });
        _ = page.Donations.Should().ContainSingle().Which.PageShortName.Should().Be("stream-aid");
        _ = donations.Should().BeEquivalentTo(page.Donations);
    }

    [Fact]
    [Trait("Member", "GetPageDonationsAsync")]
    public async Task Client_SendsSubscriptionKeyParsesAjaxDatesAndHaltsOn403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? observedSubKey = null;
        string? observedPageAuth = null;
        string? observedDonationsAuth = null;
        string? observedPagePath = null;
        string? observedDonationsQuery = null;
        bool returnForbidden = false;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/jg/consumer/app/consumer/v1/fundraising/pages/{prefix}/{shortName}", (string prefix, string shortName, HttpRequest request) =>
        {
            observedSubKey = request.Headers[JustGivingClient.SubscriptionKeyHeader];
            observedPageAuth = request.Headers.Authorization;
            observedPagePath = request.Path.Value;
            return returnForbidden
                ? Results.StatusCode(StatusCodes.Status403Forbidden)
                : Results.Content($$$"""{"pageId":42,"pageShortName":"{{{shortName}}}","title":"Stream Aid","currencyCode":"GBP","fundraisingTarget":500.0,"grandTotalRaisedExcludingGiftAid":250.0,"charity":{"id":98765,"name":"{{{prefix}}} Charity"}}""", "application/json");
        });
        _ = app.MapGet("/jg/consumer/app/consumer/v1/fundraising/pages/{prefix}/{shortName}/donations", (string prefix, string shortName, HttpRequest request) =>
        {
            _ = prefix;
            _ = shortName;
            observedSubKey = request.Headers[JustGivingClient.SubscriptionKeyHeader];
            observedDonationsAuth = request.Headers.Authorization;
            observedDonationsQuery = request.QueryString.Value;
            return Results.Content("""{"id":"page-42","page_short_name":"stream-aid","error_message":null,"pagination":{"totalPages":3,"pageSizeRequested":10,"pageSizeReturned":1,"totalResults":21,"nextPageCursor":"next-cursor-1"},"donations":[{"id":"jg-1","donorDisplayName":"Alex","message":"Go!","amount":20.0,"currencyCode":"GBP","donationDate":"\/Date(1700000000000+0000)\/","status":"Accepted"}]}""", "application/json");
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
            FakeTimeProvider timeProvider = new(now);
            JustGivingQuotaGovernor governor = new(JustGivingApiTiers.Standard, timeProvider);
            using HttpClient httpClient = new();
            JustGivingClient client = new(
                httpClient,
                new(baseUri, "/jg/consumer/app/"),
                JustGivingClient.DefaultAuthorizeUri,
                JustGivingClient.DefaultTokenUri,
                governor,
                timeProvider,
                allowLoopbackForTesting: true);

            JustGivingFundraisingPage page = await client.GetFundraisingPageAsync("bb-sub-key", "stream-aid", cancellationToken: ct);
            JustGivingDonationsPage donationsPage = await client.GetPageDonationsAsync(
                "bb-sub-key",
                "stream-aid",
                pageSize: 10,
                pageCursor: "cur-0",
                accessToken: "tok-1",
                cancellationToken: ct);

            _ = observedSubKey.Should().Be("bb-sub-key");
            _ = observedPageAuth.Should().BeNull();
            _ = observedPagePath.Should().Be("/jg/consumer/app/consumer/v1/fundraising/pages/page/stream-aid");
            _ = observedDonationsAuth.Should().Be("Bearer tok-1");
            _ = observedDonationsQuery.Should().Be("?PageSize=10&PageCursor=cur-0");
            _ = page.CharityId.Should().Be(98765);
            _ = donationsPage.Id.Should().Be("page-42");
            _ = donationsPage.PageShortName.Should().Be("stream-aid");
            _ = donationsPage.ErrorMessage.Should().BeNull();
            _ = donationsPage.Pagination.Should().BeEquivalentTo(new
            {
                TotalPages = 3,
                PageSizeRequested = 10,
                PageSizeReturned = 1,
                TotalResults = 21,
                NextPageCursor = "next-cursor-1"
            });
            _ = donationsPage.Donations.Should().ContainSingle().Which.DonationDateUtc.Should().Be(new DateTimeOffset(2023, 11, 14, 22, 13, 20, TimeSpan.Zero));

            returnForbidden = true;
            Func<Task> act = () => client.GetFundraisingPageAsync("bb-sub-key", "stream-aid", "tok-1", cancellationToken: ct);
            _ = (await act.Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            _ = governor.GetSnapshot().IsQuotaExhaustedHalted.Should().BeTrue();
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion QuotaGovernorAndClient
}
