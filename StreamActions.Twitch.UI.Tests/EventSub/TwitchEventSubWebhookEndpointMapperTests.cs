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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Twitch.UI.EventSub;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.EventSub;

public sealed class TwitchEventSubWebhookEndpointMapperTests
{
    #region Private Constants

    private const string _webhookSecret = "super-secret-eventsub-key-1234";

    #endregion Private Constants

    #region MapEndpoints

    [Fact]
    [Trait("Member", "MapEndpoints")]
    public async Task MapEndpointsWhenWebhookNotConfiguredDoesNotMapRoute()
    {
        RecordingCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = false },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };
            using StringContent content = new("{}", Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await client.PostAsync(
                new Uri($"/api/webhooks/twitch/eventsub/{Guid.NewGuid():D}", UriKind.Relative),
                content,
                TestContext.Current.CancellationToken);

            _ = response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    [Trait("Member", "MapEndpoints")]
    public async Task MapEndpointsWhenVerificationChallengeHasValidSignatureReturns200TextPlainChallenge()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = true, Secret = _webhookSecret },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };

            Guid workspaceId = Guid.NewGuid();
            string body = """{"challenge":"pogchamp-challenge-token","subscription":{"id":"11111111-1111-1111-1111-111111111111","type":"channel.follow","version":"2","status":"webhook_callback_verification_pending"}}""";
            using HttpRequestMessage request = CreateSignedRequest(
                workspaceId,
                Guid.NewGuid().ToString("D"),
                now,
                "webhook_callback_verification",
                "channel.follow",
                "2",
                body,
                _webhookSecret);

            using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            _ = response.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = response.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
            _ = responseBody.Should().Be("pogchamp-challenge-token");
            _ = coordinator.CapturedEvents.Should().BeEmpty();
        }
    }

    [Fact]
    [Trait("Member", "MapEndpoints")]
    public async Task MapEndpointsWhenNotificationValidAndReplayedReturns202AndDispatchesOnlyOnce()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = true, Secret = _webhookSecret },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };

            Guid workspaceId = Guid.NewGuid();
            string messageId = Guid.NewGuid().ToString("D");
            string body = """
                {
                  "subscription": {
                    "id": "11111111-1111-1111-1111-111111111111",
                    "type": "channel.follow",
                    "version": "2",
                    "status": "enabled"
                  },
                  "event": {
                    "broadcaster_user_id": "1001",
                    "broadcaster_user_login": "host",
                    "user_id": "2002",
                    "user_login": "follower",
                    "user_name": "Follower",
                    "followed_at": "2026-06-01T12:00:00Z"
                  }
                }
                """;

            using HttpRequestMessage first = CreateSignedRequest(workspaceId, messageId, now, "notification", "channel.follow", "2", body, _webhookSecret);
            using HttpResponseMessage firstResponse = await client.SendAsync(first, TestContext.Current.CancellationToken);

            using HttpRequestMessage duplicate = CreateSignedRequest(workspaceId, messageId, now, "notification", "channel.follow", "2", body, _webhookSecret);
            using HttpResponseMessage duplicateResponse = await client.SendAsync(duplicate, TestContext.Current.CancellationToken);

            _ = firstResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
            _ = duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
            _ = coordinator.CapturedEvents.Should().ContainSingle();
            _ = coordinator.CapturedEvents[0].WorkspaceId.Should().Be(workspaceId);
            _ = coordinator.CapturedEvents[0].EventType.Should().Be("follow");
            _ = coordinator.CapturedEvents[0].ActorUserId.Should().Be("2002");
        }
    }

    [Fact]
    [Trait("Member", "MapEndpoints")]
    public async Task MapEndpointsWhenSignatureInvalidOrTimestampOlderThan10MinutesReturns403Forbidden()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = true, Secret = _webhookSecret },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };

            Guid workspaceId = Guid.NewGuid();
            string body = """{"subscription":{"id":"11111111-1111-1111-1111-111111111111","type":"channel.follow","version":"2"}}""";

            using HttpRequestMessage badSignature = CreateSignedRequest(
                workspaceId,
                Guid.NewGuid().ToString("D"),
                now,
                "notification",
                "channel.follow",
                "2",
                body,
                "wrong-signing-secret-12345");
            using HttpResponseMessage badSigResponse = await client.SendAsync(badSignature, TestContext.Current.CancellationToken);

            DateTimeOffset expiredTimestamp = now - TimeSpan.FromMinutes(11);
            using HttpRequestMessage expired = CreateSignedRequest(
                workspaceId,
                Guid.NewGuid().ToString("D"),
                expiredTimestamp,
                "notification",
                "channel.follow",
                "2",
                body,
                _webhookSecret);
            using HttpResponseMessage expiredResponse = await client.SendAsync(expired, TestContext.Current.CancellationToken);

            _ = badSigResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            _ = expiredResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            _ = coordinator.CapturedEvents.Should().BeEmpty();
        }
    }

    [Fact]
    [Trait("Member", "MapEndpoints")]
    public async Task MapEndpointsWhenBodyExceeds256KbReturns413PayloadTooLarge()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = true, Secret = _webhookSecret },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };

            string oversizedBody = new('a', (256 * 1024) + 1);
            using HttpRequestMessage oversized = CreateSignedRequest(
                Guid.NewGuid(),
                Guid.NewGuid().ToString("D"),
                now,
                "notification",
                "channel.follow",
                "2",
                oversizedBody,
                _webhookSecret);

            using HttpResponseMessage response = await client.SendAsync(oversized, TestContext.Current.CancellationToken);

            _ = response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
            _ = coordinator.CapturedEvents.Should().BeEmpty();
        }
    }

    [Fact]
    [Trait("Member", "MapEndpoints")]
    public async Task MapEndpointsWhenRevocationValidReturns202AcceptedWithoutDispatching()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = true, Secret = _webhookSecret },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };

            string body = """{"subscription":{"id":"11111111-1111-1111-1111-111111111111","type":"channel.follow","version":"2","status":"authorization_revoked"}}""";
            using HttpRequestMessage revocation = CreateSignedRequest(
                Guid.NewGuid(),
                Guid.NewGuid().ToString("D"),
                now,
                "revocation",
                "channel.follow",
                "2",
                body,
                _webhookSecret);

            using HttpResponseMessage response = await client.SendAsync(revocation, TestContext.Current.CancellationToken);

            _ = response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            _ = coordinator.CapturedEvents.Should().BeEmpty();
        }
    }

    #endregion MapEndpoints

    #region Helpers

    private static HttpRequestMessage CreateSignedRequest(
        Guid workspaceId,
        string messageId,
        DateTimeOffset timestamp,
        string messageType,
        string subscriptionType,
        string subscriptionVersion,
        string body,
        string secret)
    {
        string timestampString = timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        using IncrementalHash hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret));
        hmac.AppendData(Encoding.UTF8.GetBytes(messageId));
        hmac.AppendData(Encoding.UTF8.GetBytes(timestampString));
        hmac.AppendData(bodyBytes);
        string signature = "sha256=" + Convert.ToHexStringLower(hmac.GetHashAndReset());

        HttpRequestMessage request = new(HttpMethod.Post, $"/api/webhooks/twitch/eventsub/{workspaceId:D}")
        {
            Content = new ByteArrayContent(bodyBytes),
        };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        request.Headers.Add("Twitch-Eventsub-Message-Id", messageId);
        request.Headers.Add("Twitch-Eventsub-Message-Timestamp", timestampString);
        request.Headers.Add("Twitch-Eventsub-Message-Signature", signature);
        request.Headers.Add("Twitch-Eventsub-Message-Type", messageType);
        request.Headers.Add("Twitch-Eventsub-Subscription-Type", subscriptionType);
        request.Headers.Add("Twitch-Eventsub-Subscription-Version", subscriptionVersion);
        return request;
    }

    private sealed class RecordingCoordinator : IPlatformEventCoordinator
    {
        public List<NormalizedPlatformEvent> CapturedEvents { get; } = [];

        public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
            NormalizedPlatformEvent platformEvent,
            CancellationToken cancellationToken = default)
        {
            this.CapturedEvents.Add(platformEvent);
            return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
        }
    }

    private sealed class WebhookTestHost(WebApplication app, Uri baseUri) : IAsyncDisposable
    {
        public Uri BaseUri { get; } = baseUri;

        public static async Task<WebhookTestHost> StartAsync(
            TwitchEventSubWebhookEndpointMapper mapper,
            CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.Logging.ClearProviders();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

            WebApplication app = builder.Build();
            mapper.MapEndpoints(app);
            await app.StartAsync(cancellationToken).ConfigureAwait(false);

            IServerAddressesFeature addresses = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!;

            return new WebhookTestHost(app, new Uri(addresses.Addresses.First()));
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    #endregion Helpers
}
