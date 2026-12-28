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
using StreamActions.Integrations.Charity.StreamlabsCharity;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Integrations.Tests.Charity;

public sealed class StreamlabsCharityPollingClientTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void StreamlabsCharityPollingClient_IsDecoratedWithExpectedDocParserAttribute()
    {
        DocParserAttribute attribute = typeof(StreamlabsCharityPollingClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Should().ContainSingle()
            .Which.Should().BeOfType<DocParserAttribute>()
            .Subject;

        _ = attribute.FriendlyName.Should().Be("Streamlabs Charity API");
        _ = attribute.IssueId.Should().Be(286);
        _ = attribute.Uri.Should().Be("https://dev.streamlabs.com/llms.txt");
        _ = attribute.Parser.Should().Be("streamlabs/StreamlabsParser");
    }

    #endregion DocParserAttribute

    #region Validation

    [Theory]
    [InlineData("../admin")]
    [InlineData("team/sub")]
    [InlineData("team..id")]
    [InlineData("team%20slug")]
    [InlineData("")]
    [Trait("Member", "ValidateSlug")]
    public void ValidateIdentifiers_RejectPathTraversalAndInvalidCharacters(string invalid)
    {
        Action slugAct = () => StreamlabsCharityPollingClient.ValidateSlug(invalid, "teamSlug");
        Action teamAct = () => StreamlabsCharityPollingClient.ValidateTeamId(invalid, "teamId");
        Action tokenAct = () => StreamlabsCharityPollingClient.ValidateWidgetToken(invalid, "widgetToken");

        _ = slugAct.Should().Throw<ArgumentException>();
        _ = teamAct.Should().Throw<ArgumentException>();
        _ = tokenAct.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("http://streamlabscharity.com/")]
    [InlineData("https://evil.example.com/")]
    [InlineData("https://streamlabscharity.com.evil.com/")]
    [Trait("Member", "ValidateBaseUri")]
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "xUnit InlineData requires compile-time string literals.")]
    public void ValidateBaseUri_RejectsNonAllowlistedHostsAndSchemes(string rawUri)
    {
        Action act = () => StreamlabsCharityPollingClient.ValidateBaseUri(new(rawUri));
        _ = act.Should().Throw<ArgumentException>();
    }

    #endregion Validation

    #region PollingAndFallback

    [Fact]
    [Trait("Member", "PollEndpoints")]
    public async Task PollEndpoints_SendsCookieFreeRequestsEnforces30sCooldownAndDegradesOn4044105xx()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        bool observedCookieHeader = false;
        int statusToReturn = StatusCodes.Status200OK;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/api/v1/teams/@{teamSlug}/{campaignSlug}", (string teamSlug, string campaignSlug, HttpRequest request) =>
        {
            _ = teamSlug;
            _ = campaignSlug;
            observedCookieHeader |= request.Headers.ContainsKey("Cookie");
            return Results.Content("""{"id":"cmp-1","team_id":"42","title":"Hope Run","amount_raised":300.0,"goal_amount":1000.0,"charity":{"name":"Care Org"}}""", "application/json");
        });
        _ = app.MapGet("/api/v1/teams/{teamId}/members", (string teamId, HttpRequest request) =>
        {
            _ = teamId;
            observedCookieHeader |= request.Headers.ContainsKey("Cookie");
            return Results.Content("""{"data":[{"id":"m1","display_name":"Taylor","amount_raised":150.0}]}""", "application/json");
        });
        _ = app.MapGet("/api/v1/teams/{teamId}/leaderboards", (string teamId, HttpRequest request) =>
        {
            _ = teamId;
            observedCookieHeader |= request.Headers.ContainsKey("Cookie");
            return Results.Content("""{"data":[{"rank":1,"display_name":"Donor A","amount":100.0,"currency":"USD"}]}""", "application/json");
        });
        _ = app.MapGet("/api/v1/teams/{teamId}/donations", (string teamId, HttpRequest request) =>
        {
            _ = teamId;
            observedCookieHeader |= request.Headers.ContainsKey("Cookie");
            return statusToReturn == StatusCodes.Status200OK
                ? Results.Content("""{"data":[{"charity_donation_id":"ch-1","id":"d-1","from":"Donor A","amount":25.0,"currency":"USD","message":"Yay"}]}""", "application/json")
                : Results.StatusCode(statusToReturn);
        });
        _ = app.MapGet("/api/v1/widgets/milestones/{token}", (string token, HttpRequest request) =>
        {
            _ = token;
            observedCookieHeader |= request.Headers.ContainsKey("Cookie");
            return Results.Content("""{"milestones":[{"id":"ms-1","title":"Stretch","amount":500.0,"is_reached":false}]}""", "application/json");
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
            using HttpClient httpClient = new();
            StreamlabsCharityPollingClient client = new(httpClient, baseUri, timeProvider, allowLoopbackForTesting: true);

            StreamlabsCharityPollResult<StreamlabsCharityCampaign> campaign = await client.GetTeamCampaignAsync("my-team", "hope-run", ct);
            _ = campaign.IsSuccess.Should().BeTrue();
            _ = campaign.Data!.CharityName.Should().Be("Care Org");
            _ = (await client.GetTeamMembersAsync("42", ct)).Data.Should().ContainSingle();
            _ = (await client.GetTeamLeaderboardsAsync("42", ct)).Data.Should().ContainSingle();
            _ = (await client.GetWidgetMilestonesAsync("tok_123", ct)).Data.Should().ContainSingle();

            StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> donations = await client.GetTeamDonationsAsync("42", ct);
            _ = donations.IsSuccess.Should().BeTrue();
            _ = donations.Data.Should().ContainSingle().Which.CharityDonationId.Should().Be("ch-1");
            _ = observedCookieHeader.Should().BeFalse();

            // Calling again before 30 seconds elapses throttles locally.
            timeProvider.Advance(TimeSpan.FromSeconds(15));
            StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> throttled = await client.GetTeamDonationsAsync("42", ct);
            _ = throttled.IsThrottled.Should().BeTrue();

            foreach (int unavailableStatus in new[] { StatusCodes.Status404NotFound, StatusCodes.Status410Gone, StatusCodes.Status503ServiceUnavailable })
            {
                timeProvider.Advance(TimeSpan.FromSeconds(30));
                statusToReturn = unavailableStatus;
                StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> fallback = await client.GetTeamDonationsAsync("42", ct);
                _ = fallback.IsSuccess.Should().BeFalse();
                _ = fallback.IsEndpointUnavailable.Should().BeTrue();
                _ = fallback.FallbackToSocketOnly.Should().BeTrue();
                _ = fallback.StatusCode.Should().Be(unavailableStatus);
            }
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion PollingAndFallback
}
