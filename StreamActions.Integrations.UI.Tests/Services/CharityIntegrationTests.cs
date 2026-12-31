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
using StreamActions.Abstractions.Security;
using StreamActions.Integrations.Charity.DonorDrive;
using StreamActions.Integrations.Charity.JustGiving;
using StreamActions.Integrations.Charity.StreamlabsCharity;
using StreamActions.Integrations.Charity.Tiltify;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Endpoints;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Webhooks;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Services;

/// <summary>
/// Offline Kestrel and <see cref="ISafeExternalHttpClient"/> tests for <see cref="TiltifyWebhookHandler"/>
/// and <see cref="CharityIntegrationService"/>.
/// </summary>
public sealed class CharityIntegrationTests
{
    #region TiltifyWebhookHandler

    [Fact]
    [Trait("Member", "TiltifyWebhookHandler")]
    public async Task TiltifyWebhookHandler_WithValidMisspelledVersionHeader_Returns200AndDispatchesCharityEvents()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        const string secret = "tiltify-secret-kestrel";
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        string timestamp = timeProvider.GetUtcNow().ToString("O");

        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.Tiltify, "webhook_secret", secret, ct);
        RecordingPlatformEventCoordinator coordinator = new();

        await using TiltifyWebhookTestHost host = new(kv, coordinator, timeProvider);
        await host.StartAsync(ct);

        const string body = """
            {
              "meta": {
                "id": "meta-d1",
                "event_type": "public:direct:donation_updated",
                "attempt": 1,
                "generated_at": "2026-12-20T12:00:00Z"
              },
              "data": {
                "id": "tdon-99",
                "campaign_id": "tcamp-1",
                "donor_name": "Morgan",
                "donor_comment": "Keep going!",
                "amount": { "value": "30.00", "currency": "USD" }
              }
            }
            """;
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        string signature = ComputeTimestampedHmacSha256Base64(bodyBytes, timestamp, secret);

        using HttpRequestMessage request = new(HttpMethod.Post, $"/webhooks/integrations/{workspaceId}/tiltify")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        _ = request.Headers.TryAddWithoutValidation(TiltifyWebhookParser.SignatureHeader, signature);
        _ = request.Headers.TryAddWithoutValidation(TiltifyWebhookParser.TimestampHeader, timestamp);
        _ = request.Headers.TryAddWithoutValidation(TiltifyWebhookParser.MisspelledVersionHeader, "2025-01");

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        _ = response.StatusCode.Should().Be(HttpStatusCode.OK);

        NormalizedPlatformEvent dispatched = await coordinator.FirstEventTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = dispatched.EventType.Should().Be("core.stream.charity_donation");
        _ = dispatched.PlatformId.Should().Be(IntegrationProviderIds.Tiltify);
        _ = dispatched.Metadata!["tiltify_version_header_typo"].Should().Be("true");
        _ = dispatched.Metadata[IntegrationMetadataKeys.Area].Should().Be(IntegrationArea.Charity.ToString());
    }

    [Fact]
    [Trait("Member", "TiltifyWebhookHandler")]
    public async Task TiltifyWebhookHandler_WithExpiredTimestamp_Returns401Unauthorized()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        const string secret = "tiltify-secret-kestrel";
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        string staleTimestamp = timeProvider.GetUtcNow().AddMinutes(-10).ToString("O");

        InMemoryWorkspaceKeyValueStore kv = new();
        await kv.SetAsync(workspaceId, "integrations_secrets", IntegrationProviderIds.Tiltify, "webhook_secret", secret, ct);
        RecordingPlatformEventCoordinator coordinator = new();

        await using TiltifyWebhookTestHost host = new(kv, coordinator, timeProvider);
        await host.StartAsync(ct);

        const string body = """{"meta":{"id":"m1","event_type":"public:direct:fact_updated"},"data":{"id":"f1","amount_raised":{"value":"10.00","currency":"USD"}}}""";
        string signature = ComputeTimestampedHmacSha256Base64(Encoding.UTF8.GetBytes(body), staleTimestamp, secret);

        using HttpRequestMessage request = new(HttpMethod.Post, $"/webhooks/integrations/{workspaceId}/tiltify")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        _ = request.Headers.TryAddWithoutValidation(TiltifyWebhookParser.SignatureHeader, signature);
        _ = request.Headers.TryAddWithoutValidation(TiltifyWebhookParser.TimestampHeader, staleTimestamp);

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        _ = response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = coordinator.Events.Should().BeEmpty();
    }

    #endregion TiltifyWebhookHandler

    #region CharityIntegrationService

    [Fact]
    [Trait("Member", "ValidateAndSaveDonorDriveTenantAsync")]
    public async Task DonorDrive_ValidatesCustomUrlBlocksSsrfAndTracks304Diagnostics()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        int calls = 0;

        RecordingSafeExternalHttpClient safeHttp = new(request =>
        {
            calls++;
            return string.Equals(request.IfNoneMatch, "\"dd-etag-1\"", StringComparison.Ordinal)
                ? new(
                    StatusCode: 304,
                    Body: string.Empty,
                    Headers: new Dictionary<string, IReadOnlyList<string>> { ["ETag"] = ["\"dd-etag-1\""] },
                    FinalUri: new(request.Url))
                : new(
                StatusCode: 200,
                Body: """[{"donationID":"d-100","participantID":55,"displayName":"Jamie","amount":42.0,"message":"Go!"}]""",
                Headers: new Dictionary<string, IReadOnlyList<string>> { ["ETag"] = ["\"dd-etag-1\""] },
                FinalUri: new(request.Url));
        });

        CharityIntegrationService service = new(kv, safeHttp, coordinator, timeProvider: timeProvider);

        Func<Task> badSave = async () => await service.ValidateAndSaveDonorDriveTenantAsync(workspaceId, "http://127.0.0.1:8080/", ct);
        _ = await badSave.Should().ThrowAsync<ArgumentException>();

        Uri saved = await service.ValidateAndSaveDonorDriveTenantAsync(workspaceId, "https://www.extra-life.org", ct);
        _ = saved.Should().Be(new Uri("https://www.extra-life.org/"));

        DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>> first = await service.PollDonorDriveDonationsAsync(workspaceId, 55, cancellationToken: ct);
        _ = first.IsNotModified.Should().BeFalse();
        _ = coordinator.Events.Should().ContainSingle().Which.EventType.Should().Be("core.stream.charity_donation");

        timeProvider.Advance(TimeSpan.FromSeconds(15));
        DonorDrivePollResult<IReadOnlyList<DonorDriveDonation>> second = await service.PollDonorDriveDonationsAsync(workspaceId, 55, cancellationToken: ct);
        _ = second.IsNotModified.Should().BeTrue();
        _ = safeHttp.Requests.Should().HaveCount(2);
        _ = safeHttp.Requests[1].IfNoneMatch.Should().Be("\"dd-etag-1\"");

        CharityWorkspaceDiagnostics diagnostics = await service.GetDiagnosticsAsync(workspaceId, ct);
        _ = diagnostics.DonorDrive.TotalPolls.Should().Be(2);
        _ = diagnostics.DonorDrive.NotModified304Hits.Should().Be(1);
        _ = diagnostics.DonorDrive.MinimumPollInterval.Should().Be(TimeSpan.FromSeconds(15));
        _ = calls.Should().Be(2);
    }

    [Fact]
    [Trait("Member", "SyncTiltifyCampaignAsync")]
    public async Task SyncTiltifyCampaignAsync_RoutesThroughSafeHttpClientAndDispatchesPollRewardAndMilestoneEvents()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));

        RecordingSafeExternalHttpClient safeHttp = new(request =>
        {
            string body = request.Url switch
            {
                string u when u.EndsWith("/polls", StringComparison.Ordinal) => """{"data":[{"id":"p1","name":"Game Vote","amount_raised":{"value":"20.00","currency":"USD"}}]}""",
                string u when u.EndsWith("/rewards", StringComparison.Ordinal) => """{"data":[{"id":"r1","name":"Hat","amount":{"value":"50.00","currency":"USD"}}]}""",
                string u when u.EndsWith("/milestones", StringComparison.Ordinal) => """{"data":[{"id":"m1","name":"Level Up","amount":{"value":"100.00","currency":"USD"}}]}""",
                _ => """{"data":{"id":"f1","name":"Totals","amount_raised":{"value":"200.00","currency":"USD"}}}"""
            };
            return new(200, body, new Dictionary<string, IReadOnlyList<string>>(), new(request.Url));
        });

        CharityIntegrationService service = new(kv, safeHttp, coordinator, timeProvider: timeProvider);
        int dispatched = await service.SyncTiltifyCampaignAsync(workspaceId, "tilt-tok", "camp-1", factId: "f1", ct);

        _ = dispatched.Should().Be(4);
        _ = safeHttp.Requests.Should().HaveCount(4);
        _ = coordinator.Events.Select(static e => e.EventType).Should().BeEquivalentTo(
        [
            "core.stream.charity_milestone",
            "core.stream.charity_poll_update",
            "core.stream.charity_reward_claimed",
            "core.stream.charity_milestone"
        ]);
    }

    [Fact]
    [Trait("Member", "PollJustGivingDonationsAsync")]
    public async Task JustGiving_Records403HaltAndExposesUtcMidnightCountdownDiagnostics()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 20, 0, 0, TimeSpan.Zero));

        RecordingSafeExternalHttpClient safeHttp = new(request => new(
            StatusCode: 403,
            Body: """{"message":"Quota exceeded"}""",
            Headers: new Dictionary<string, IReadOnlyList<string>>(),
            FinalUri: new(request.Url)));

        CharityIntegrationService service = new(kv, safeHttp, coordinator, timeProvider: timeProvider);
        Func<Task> act = async () => await service.PollJustGivingFundraisingPageAsync(workspaceId, accessToken: null, "bb-key", "my-page", JustGivingApiTiers.Free, ct);

        _ = (await act.Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        CharityWorkspaceDiagnostics diagnostics = await service.GetDiagnosticsAsync(workspaceId, ct);
        _ = diagnostics.JustGiving.IsQuotaExhaustedHalted.Should().BeTrue();
        _ = diagnostics.JustGiving.TimeUntilDailyReset.Should().Be(TimeSpan.FromHours(4));
        _ = diagnostics.JustGiving.NextDailyResetUtc.Should().Be(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero));
        SafeExternalHttpRequest captured = safeHttp.Requests.Should().ContainSingle().Which;
        _ = captured.Url.Should().Be("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/page/my-page");
        _ = captured.Headers![JustGivingClient.SubscriptionKeyHeader].Should().Be("bb-key");
        _ = captured.Headers.Keys.Should().NotContain(static k => string.Equals(k, "Authorization", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Member", "PollJustGivingDonationsAsync")]
    public async Task JustGiving_PollsDonationsWithCursorPaginationAndOptionalBearerToken()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);

        RecordingSafeExternalHttpClient safeHttp = new(request => new(
            StatusCode: 200,
            Body: """{"id":"42","page_short_name":"my-page","pagination":{"totalPages":2,"pageSizeRequested":50,"pageSizeReturned":1,"totalResults":51,"nextPageCursor":"cur-2"},"donations":[{"id":"jg-10","donorDisplayName":"Riley","message":"Cheers","amount":15.0,"currencyCode":"GBP","donationDate":"2026-12-20T19:00:00Z"}]}""",
            Headers: new Dictionary<string, IReadOnlyList<string>>(),
            FinalUri: new(request.Url)));

        CharityIntegrationService service = new(kv, safeHttp, coordinator, timeProvider: timeProvider);
        IReadOnlyList<JustGivingDonation> withoutToken = await service.PollJustGivingDonationsAsync(
            workspaceId,
            accessToken: null,
            "bb-key",
            "my-page",
            now.AddDays(-7),
            now,
            JustGivingApiTiers.Free,
            pageSize: 50,
            pageCursor: "cur-1",
            cancellationToken: ct);
        IReadOnlyList<JustGivingDonation> withToken = await service.PollJustGivingDonationsAsync(
            workspaceId,
            accessToken: "bb-tok",
            "bb-key",
            "my-page",
            now.AddDays(-7),
            now,
            JustGivingApiTiers.Free,
            pageSize: 50,
            pageCursor: "cur-2",
            cancellationToken: ct);

        _ = withoutToken.Should().ContainSingle().Which.Id.Should().Be("jg-10");
        _ = withToken.Should().ContainSingle().Which.Id.Should().Be("jg-10");
        _ = safeHttp.Requests.Should().HaveCount(2);
        _ = safeHttp.Requests[0].Url.Should().Be("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/page/my-page/donations?PageSize=50&PageCursor=cur-1");
        _ = safeHttp.Requests[0].Headers![JustGivingClient.SubscriptionKeyHeader].Should().Be("bb-key");
        _ = safeHttp.Requests[0].Headers!.Keys.Should().NotContain(static k => string.Equals(k, "Authorization", StringComparison.OrdinalIgnoreCase));
        _ = safeHttp.Requests[1].Url.Should().Be("https://api.sky.blackbaud.com/jg/consumer/app/consumer/v1/fundraising/pages/page/my-page/donations?PageSize=50&PageCursor=cur-2");
        _ = safeHttp.Requests[1].Headers!["Authorization"].Should().Be("Bearer bb-tok");
        _ = coordinator.Events.Should().HaveCount(2).And.OnlyContain(static e => e.EventType == "core.stream.charity_donation");
    }

    [Fact]
    [Trait("Member", "PollStreamlabsCharityTeamDonationsAsync")]
    public async Task StreamlabsCharity_DeduplicatesSocketDonationsAndFallsBackToSocketOnlyOn404()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        int responseStatus = 200;

        RecordingSafeExternalHttpClient safeHttp = new(request =>
        {
            _ = request.Headers!.Keys.Should().NotContain(static k => string.Equals(k, "Cookie", StringComparison.OrdinalIgnoreCase));
            return responseStatus == 200
                ? new(
                    200,
                    """{"data":[{"charity_donation_id":"ch-dup","id":"d-dup","from":"Socket Donor","amount":15.0,"currency":"USD"},{"charity_donation_id":"ch-new","id":"d-new","from":"Poll Donor","amount":25.0,"currency":"USD"}]}""",
                    new Dictionary<string, IReadOnlyList<string>>(),
                    new(request.Url))
                : new(responseStatus, string.Empty, new Dictionary<string, IReadOnlyList<string>>(), new(request.Url));
        });

        CharityIntegrationService service = new(kv, safeHttp, coordinator, timeProvider: timeProvider);
        await service.RecordRealtimeStreamlabsCharityDonationAsync(
            workspaceId,
            new() { CharityDonationId = "ch-dup", Id = "d-dup", From = "Socket Donor", Amount = 15m, Currency = "USD" },
            ct);

        StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> pollResult =
            await service.PollStreamlabsCharityTeamDonationsAsync(workspaceId, "team-42", ct);

        _ = pollResult.IsSuccess.Should().BeTrue();
        _ = pollResult.Data.Should().ContainSingle().Which.CharityDonationId.Should().Be("ch-new");
        _ = coordinator.Events.Should().ContainSingle().Which.ActorDisplayName.Should().Be("Poll Donor");

        timeProvider.Advance(TimeSpan.FromSeconds(30));
        responseStatus = 404;
        StreamlabsCharityPollResult<IReadOnlyList<StreamlabsCharityPolledDonation>> unavailable =
            await service.PollStreamlabsCharityTeamDonationsAsync(workspaceId, "team-42", ct);

        _ = unavailable.IsEndpointUnavailable.Should().BeTrue();
        _ = unavailable.FallbackToSocketOnly.Should().BeTrue();

        CharityWorkspaceDiagnostics diagnostics = await service.GetDiagnosticsAsync(workspaceId, ct);
        _ = diagnostics.StreamlabsCharity.DeduplicatedDonationsCount.Should().Be(1);
        _ = diagnostics.StreamlabsCharity.IsEndpointUnavailable.Should().BeTrue();
        _ = diagnostics.StreamlabsCharity.FallbackToSocketOnly.Should().BeTrue();
        _ = diagnostics.StreamlabsCharity.IsSharedSocketConnected.Should().BeFalse();
    }

    #endregion CharityIntegrationService

    private static string ComputeTimestampedHmacSha256Base64(byte[] rawBody, string timestamp, string secret)
    {
        byte[] prefix = Encoding.UTF8.GetBytes($"{timestamp}.");
        byte[] payload = new byte[prefix.Length + rawBody.Length];
        Buffer.BlockCopy(prefix, 0, payload, 0, prefix.Length);
        Buffer.BlockCopy(rawBody, 0, payload, prefix.Length, rawBody.Length);
        return Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload));
    }

    private sealed class RecordingSafeExternalHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpResponse> handler) : ISafeExternalHttpClient
    {
        public List<SafeExternalHttpRequest> Requests { get; } = [];

        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default)
        {
            this.Requests.Add(request);
            return ValueTask.FromResult(handler(request));
        }
    }

    private sealed class TiltifyWebhookTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly IntegrationWebhookDispatcher _dispatcher;

        public TiltifyWebhookTestHost(
            InMemoryWorkspaceKeyValueStore kv,
            RecordingPlatformEventCoordinator coordinator,
            TimeProvider timeProvider)
        {
            this._dispatcher = new(coordinator);
            TiltifyWebhookHandler tiltifyHandler = new(kv, timeProvider);
            IntegrationWebhookEndpointMapper mapper = new([tiltifyHandler], this._dispatcher, timeProvider);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            this._app = builder.Build();
            mapper.MapWebhookEndpoints(this._app.MapGroup($"/webhooks/{mapper.PluginId}"));
            this.Client = new();
        }

        public HttpClient Client { get; }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await this._dispatcher.StartAsync(cancellationToken);
            await this._app.StartAsync(cancellationToken);
            this.Client.BaseAddress = new(this._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        }

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this._app.StopAsync();
            await this._app.DisposeAsync();
            await this._dispatcher.StopAsync(CancellationToken.None);
            this._dispatcher.Dispose();
        }
    }
}
