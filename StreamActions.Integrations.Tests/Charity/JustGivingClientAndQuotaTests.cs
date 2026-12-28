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
using StreamActions.Integrations.Charity.JustGiving;
using System.Net;

namespace StreamActions.Integrations.Tests.Charity;

public sealed class JustGivingClientAndQuotaTests
{
    #region DocParserAttribute

    [Theory]
    [InlineData(typeof(JustGivingClient))]
    [InlineData(typeof(JustGivingQuotaGovernor))]
    [Trait("Member", "DocParserAttribute")]
    public void JustGivingTypes_AreDecoratedWithExpectedDocParserAttribute(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);

        DocParserAttribute attribute = targetType
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("JustGiving Blackbaud SKY API");
        _ = attribute.IssueId.Should().Be(296);
        _ = attribute.Uri.Should().Be("https://developer.blackbaud.com/skyapi/apis/justgiving");
        _ = attribute.Parser.Should().Be("justgiving/JustGivingParser");
    }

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
    [Trait("Member", "GetPageDonationsAsync")]
    public async Task Client_SendsSubscriptionKeyParsesAjaxDatesAndHaltsOn403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? observedSubKey = null;
        bool returnForbidden = false;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/jg/v1/fundraising/pages/{shortName}", (string shortName, HttpRequest request) =>
        {
            observedSubKey = request.Headers[JustGivingClient.SubscriptionKeyHeader];
            return returnForbidden
                ? Results.StatusCode(StatusCodes.Status403Forbidden)
                : Results.Content($$"""{"pageId":42,"pageShortName":"{{shortName}}","title":"Stream Aid","currencyCode":"GBP","fundraisingTarget":500.0,"grandTotalRaisedExcludingGiftAid":250.0,"milestones":[{"id":"m1","name":"Halfway","targetAmount":250.0}]}""", "application/json");
        });
        _ = app.MapGet("/jg/v1/fundraising/pages/{shortName}/donations", (string shortName, HttpRequest request) =>
        {
            _ = shortName;
            observedSubKey = request.Headers[JustGivingClient.SubscriptionKeyHeader];
            return Results.Content("""{"donations":[{"id":"jg-1","donorDisplayName":"Alex","message":"Go!","amount":20.0,"currencyCode":"GBP","donationDate":"\/Date(1700000000000+0000)\/","status":"Accepted"}]}""", "application/json");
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
                new(baseUri, "/jg/"),
                JustGivingClient.DefaultAuthorizeUri,
                JustGivingClient.DefaultTokenUri,
                governor,
                timeProvider,
                allowLoopbackForTesting: true);

            JustGivingFundraisingPage page = await client.GetFundraisingPageAsync("tok-1", "bb-sub-key", "stream-aid", ct);
            IReadOnlyList<JustGivingDonation> donations = await client.GetPageDonationsAsync(
                "tok-1",
                "bb-sub-key",
                "stream-aid",
                now.AddDays(-7),
                now,
                cancellationToken: ct);

            _ = observedSubKey.Should().Be("bb-sub-key");
            _ = page.Milestones.Should().ContainSingle().Which.IsAchieved.Should().BeTrue();
            _ = donations.Should().ContainSingle().Which.DonationDateUtc.Should().Be(new DateTimeOffset(2023, 11, 14, 22, 13, 20, TimeSpan.Zero));

            returnForbidden = true;
            Func<Task> act = () => client.GetFundraisingPageAsync("tok-1", "bb-sub-key", "stream-aid", ct);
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
