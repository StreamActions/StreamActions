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
using StreamActions.Integrations.Charity.DonorDrive;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Integrations.Tests.Charity;

public sealed class DonorDriveClientTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void DonorDriveClient_IsDecoratedWithExpectedDocParserAttributes()
    {
        DocParserAttribute[] attributes = [.. typeof(DonorDriveClient)
            .GetCustomAttributes(typeof(DocParserAttribute), inherit: false)
            .Cast<DocParserAttribute>()];

        _ = attributes.Should().BeEquivalentTo(
        [
            new
            {
                FriendlyName = "DonorDrive Public API",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/overview.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Participants",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/participants.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Donations",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/donations.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Incentives",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/incentives.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Milestones",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/milestones.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Donors",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/donors.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Teams",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/teams.md",
                Parser = "donordrive/DonorDriveParser"
            },
            new
            {
                FriendlyName = "DonorDrive Public API Events",
                IssueId = 295,
                Uri = "https://raw.githubusercontent.com/DonorDrive/PublicAPI/master/resources/events.md",
                Parser = "donordrive/DonorDriveParser"
            }
        ]);
    }

    #endregion DocParserAttribute

    #region TenantPresetsAndValidation

    [Fact]
    [Trait("Member", "DonorDriveTenantPresets")]
    public void All_ContainsSixCuratedHttpsPresets()
    {
        _ = DonorDriveTenantPresets.All.Should().HaveCount(6);
        _ = DonorDriveTenantPresets.All.Select(static p => p.DisplayName).Should().BeEquivalentTo(
        [
            "Extra Life",
            "Stack Up",
            "Children's Miracle Network Hospitals",
            "Miracle Network Dance Marathon",
            "CureSearch",
            "AFSP"
        ]);
        _ = DonorDriveTenantPresets.All.Should().OnlyContain(static p => p.BaseUri.Scheme == Uri.UriSchemeHttps);
    }

    [Theory]
    [InlineData("http://www.extra-life.org")]
    [InlineData("https://localhost/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://10.0.0.5/")]
    [InlineData("https://169.254.169.254/")]
    [InlineData("https://internal/")]
    [InlineData("https://user:pass@charity.example.org/")]
    [InlineData("not-a-url")]
    [Trait("Member", "ValidateTenantHost")]
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "xUnit InlineData requires string literals including syntactically invalid URLs.")]
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Tests explicitly validate raw string inputs including syntactically invalid URLs.")]
    public void ValidateTenantHost_WithUnsafeOrInvalidUrl_ReturnsFalse(string rawUrl)
    {
        bool isValid = DonorDriveTenantPresets.ValidateTenantHost(rawUrl, out Uri? normalized, out string? errorMessage);

        _ = isValid.Should().BeFalse();
        _ = normalized.Should().BeNull();
        _ = errorMessage.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    [Trait("Member", "ValidateTenantHost")]
    [SuppressMessage("Usage", "CA2234:Pass system uri objects instead of strings", Justification = "Tests explicitly validate raw string inputs passed by operators.")]
    public void ValidateTenantHost_WithValidCustomHttpsDomain_ReturnsNormalizedBaseUri()
    {
        bool isValid = DonorDriveTenantPresets.ValidateTenantHost(
            "https://fundraise.customcharity.org/custom/path",
            out Uri? normalized,
            out string? errorMessage);

        _ = isValid.Should().BeTrue();
        _ = errorMessage.Should().BeNull();
        _ = normalized.Should().Be(new Uri("https://fundraise.customcharity.org/"));
    }

    #endregion TenantPresetsAndValidation

    #region PollingAndConditionalETag

    [Fact]
    [Trait("Member", "PollEndpoints")]
    public async Task PollEndpoints_EnforcesMinimum15SecondIntervalAndHandles304NotModified()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? observedIfNoneMatch = null;
        int participantHits = 0;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();

        _ = app.MapGet("/api/participants/{id:long}", (long id, HttpContext context) =>
        {
            participantHits++;
            observedIfNoneMatch = context.Request.Headers.IfNoneMatch;
            if (string.Equals(observedIfNoneMatch, "\"etag-v1\"", StringComparison.Ordinal))
            {
                context.Response.Headers.ETag = "\"etag-v1\"";
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            context.Response.Headers.ETag = "\"etag-v1\"";
            return Results.Content($$"""{"participantID":{{id}},"displayName":"Casey","fundraisingGoal":1000.0,"sumDonations":250.5,"numDonations":4}""", "application/json");
        });
        _ = app.MapGet("/api/participants/{id:long}/donations", (long id) =>
        {
            _ = id;
            return Results.Content("""[{"donationID":"DD-1","participantID":123,"displayName":"Pat","amount":25.0,"message":"GLHF","createdDateUTC":"2026-12-20T10:00:00.000+0000"}]""", "application/json");
        });
        _ = app.MapGet("/api/participants/{id:long}/incentives", (long id) =>
        {
            _ = id;
            return Results.Content("""[{"incentiveID":"INC-1","description":"Sticker","amount":15.0,"quantity":10,"quantityClaimed":2}]""", "application/json");
        });
        _ = app.MapGet("/api/participants/{id:long}/milestones", (long id) =>
        {
            _ = id;
            return Results.Content("""[{"milestoneID":"MS-1","description":"Goal 1","fundraisingGoal":100.0,"isComplete":true}]""", "application/json");
        });
        _ = app.MapGet("/api/participants/{id:long}/donors", (long id) =>
        {
            _ = id;
            return Results.Content("""[{"donorID":"D-1","displayName":"Pat","sumDonations":25.0,"numDonations":1}]""", "application/json");
        });
        _ = app.MapGet("/api/teams/{id:long}/donations", (long id) =>
        {
            _ = id;
            return Results.Content("""[{"donationID":"TD-1","teamID":55,"displayName":"Team Fan","amount":50.0}]""", "application/json");
        });
        _ = app.MapGet("/api/events/{id:long}/donations", (long id) =>
        {
            _ = id;
            return Results.Content("""[{"donationID":"ED-1","eventID":77,"displayName":"Event Fan","amount":100.0}]""", "application/json");
        });

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
            using HttpClient httpClient = new();
            DonorDriveClient client = new(httpClient, timeProvider, allowLoopbackForTesting: true);

            DonorDrivePollResult<DonorDriveParticipant> first = await client.GetParticipantAsync(baseUri, 123, cancellationToken: ct);
            _ = first.IsNotModified.Should().BeFalse();
            _ = first.ETag.Should().Be("\"etag-v1\"");
            _ = first.Data!.DisplayName.Should().Be("Casey");

            // Polling before 15 seconds elapses must fail without calling the server.
            timeProvider.Advance(TimeSpan.FromSeconds(14));
            Func<Task> tooSoon = () => client.GetParticipantAsync(baseUri, 123, first.ETag, ct);
            _ = await tooSoon.Should().ThrowAsync<InvalidOperationException>().WithMessage("*15 seconds*");
            _ = participantHits.Should().Be(1);

            // Once 15 seconds have elapsed, conditional ETag returns 304 Not Modified.
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            DonorDrivePollResult<DonorDriveParticipant> cached = await client.GetParticipantAsync(baseUri, 123, first.ETag, ct);
            _ = cached.IsNotModified.Should().BeTrue();
            _ = cached.ETag.Should().Be("\"etag-v1\"");
            _ = cached.Data.Should().BeNull();
            _ = observedIfNoneMatch.Should().Be("\"etag-v1\"");
            _ = participantHits.Should().Be(2);

            _ = (await client.GetParticipantDonationsAsync(baseUri, 123, cancellationToken: ct)).Data.Should().ContainSingle().Which.DonationId.Should().Be("DD-1");
            _ = (await client.GetParticipantIncentivesAsync(baseUri, 123, cancellationToken: ct)).Data.Should().ContainSingle().Which.IncentiveId.Should().Be("INC-1");
            _ = (await client.GetParticipantMilestonesAsync(baseUri, 123, cancellationToken: ct)).Data.Should().ContainSingle().Which.IsComplete.Should().BeTrue();
            _ = (await client.GetParticipantDonorsAsync(baseUri, 123, cancellationToken: ct)).Data.Should().ContainSingle().Which.DonorId.Should().Be("D-1");
            _ = (await client.GetTeamDonationsAsync(baseUri, 55, cancellationToken: ct)).Data.Should().ContainSingle().Which.DonationId.Should().Be("TD-1");
            _ = (await client.GetEventDonationsAsync(baseUri, 77, cancellationToken: ct)).Data.Should().ContainSingle().Which.DonationId.Should().Be("ED-1");
            _ = DonorDriveClient.MinimumPollInterval.Should().Be(TimeSpan.FromSeconds(15));
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion PollingAndConditionalETag
}
