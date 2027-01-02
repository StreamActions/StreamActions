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
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Cluster;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.UI.EventSub;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.EventSub;

public sealed class TwitchEventSubWebhookEndpointMapperTests
{
    #region Private Constants

    private const string _webhookSecret = "super-secret-eventsub-key-1234";
    private const string _conduitSecret = "conduit-webhook-secret-key-567890";

    #endregion Private Constants

    #region MapWebhookEndpoints

    [Fact]
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsWhenWebhookNotConfiguredStillMapsRoutesAndReturns403()
    {
        RecordingCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        TwitchEventSubWebhookEndpointMapper mapper = new(
            new TwitchEventSubNotificationDispatcher(coordinator, timeProvider: timeProvider),
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = false },
            timeProvider);

        _ = mapper.PluginId.Should().Be("twitch");

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };
            using StringContent content = new("{}", Encoding.UTF8, "application/json");
            using HttpResponseMessage directResponse = await client.PostAsync(
                new Uri($"/webhooks/twitch/eventsub/{Guid.NewGuid():D}", UriKind.Relative),
                content,
                TestContext.Current.CancellationToken);

            using StringContent conduitContent = new("{}", Encoding.UTF8, "application/json");
            using HttpResponseMessage conduitResponse = await client.PostAsync(
                new Uri($"/webhooks/twitch/conduit/{Guid.NewGuid():D}/0", UriKind.Relative),
                conduitContent,
                TestContext.Current.CancellationToken);

            _ = directResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            _ = conduitResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsWhenVerificationChallengeHasValidSignatureReturns200TextPlainChallenge()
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
                $"/webhooks/twitch/eventsub/{workspaceId:D}",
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
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsWhenNotificationValidAndReplayedReturns202AndDispatchesOnlyOnce()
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

            string path = $"/webhooks/twitch/eventsub/{workspaceId:D}";
            using HttpRequestMessage first = CreateSignedRequest(path, messageId, now, "notification", "channel.follow", "2", body, _webhookSecret);
            using HttpResponseMessage firstResponse = await client.SendAsync(first, TestContext.Current.CancellationToken);

            using HttpRequestMessage duplicate = CreateSignedRequest(path, messageId, now, "notification", "channel.follow", "2", body, _webhookSecret);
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
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsWhenSignatureInvalidOrTimestampOlderThan10MinutesReturns403Forbidden()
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

            string path = $"/webhooks/twitch/eventsub/{Guid.NewGuid():D}";
            string body = """{"subscription":{"id":"11111111-1111-1111-1111-111111111111","type":"channel.follow","version":"2"}}""";

            using HttpRequestMessage badSignature = CreateSignedRequest(
                path,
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
                path,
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
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsWhenBodyExceeds256KbReturns413PayloadTooLarge()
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
                $"/webhooks/twitch/eventsub/{Guid.NewGuid():D}",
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
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsWhenRevocationValidReturns202AcceptedAndForwardsRevocation()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        Guid workspaceId = Guid.NewGuid();
        List<(Guid? WorkspaceId, EventSubSubscription? Subscription)> revocations = [];

        TwitchEventSubNotificationDispatcher dispatcher = new(
            coordinator,
            timeProvider: timeProvider,
            revocationCallback: (wsId, sub, _) =>
            {
                revocations.Add((wsId, sub));
                return ValueTask.CompletedTask;
            });

        TwitchEventSubWebhookEndpointMapper mapper = new(
            dispatcher,
            scopeFactory: null,
            new TwitchEventSubWebhookOptions { Enabled = true, Secret = _webhookSecret },
            timeProvider);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };

            string body = """{"subscription":{"id":"11111111-1111-1111-1111-111111111111","type":"channel.follow","version":"2","status":"authorization_revoked"}}""";
            using HttpRequestMessage revocation = CreateSignedRequest(
                $"/webhooks/twitch/eventsub/{workspaceId:D}",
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
            _ = revocations.Should().ContainSingle();
            _ = revocations[0].WorkspaceId.Should().Be(workspaceId);
            _ = revocations[0].Subscription!.Status.Should().Be(EventSubSubscription.SubscriptionStatus.AuthorizationRevoked);
        }
    }

    [Fact]
    [Trait("Member", "MapWebhookEndpoints")]
    public async Task MapWebhookEndpointsConduitWebhookHandlesVerificationMultiWorkspaceRoutingShardDisabledAndRevocation()
    {
        RecordingCoordinator coordinator = new();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        Guid conduitId = Guid.NewGuid();
        Guid workspaceA = Guid.NewGuid();
        Guid workspaceB = Guid.NewGuid();
        Guid subA = Guid.NewGuid();
        Guid subB = Guid.NewGuid();

        List<(Guid ConduitId, string ShardId, ConduitShard.ShardStatus? Status)> disabledCallbacks = [];
        List<(Guid? WorkspaceId, EventSubSubscription? Subscription)> revocations = [];

        InMemoryPlatformConduitStateStore stateStore = new();
        await stateStore.UpsertAsync(
            new PlatformConduitState(
                PlatformId: "twitch",
                ScopeKey: "root-client",
                ConduitId: conduitId.ToString("D"),
                DesiredShardCount: 2,
                ActiveShardCount: 2,
                PreferredTransportKind: PlatformShardTransportKind.Webhook,
                WebhookSecret: _conduitSecret,
                ScaleDownCandidateSinceUtc: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now),
            TestContext.Current.CancellationToken);

        TwitchEventSubNotificationDispatcher dispatcher = new(
            coordinator,
            timeProvider: timeProvider,
            shardDisabledCallback: (cId, sId, status, _) =>
            {
                disabledCallbacks.Add((cId, sId, status));
                return ValueTask.CompletedTask;
            },
            revocationCallback: (wsId, sub, _) =>
            {
                revocations.Add((wsId, sub));
                return ValueTask.CompletedTask;
            });

        dispatcher.RegisterSubscriptionRoute(subA, workspaceA, PlatformEventOrigin.Primary, "1001", "streamer_a", "root-client");
        dispatcher.RegisterSubscriptionRoute(subB, workspaceB, PlatformEventOrigin.SimulcastPeer, "2002", "streamer_b", "root-client");

        TwitchEventSubWebhookEndpointMapper mapper = new(
            dispatcher,
            scopeFactory: null,
            new TwitchEventSubWebhookOptions(),
            timeProvider,
            conduitStateStore: stateStore);

        WebhookTestHost host = await WebhookTestHost.StartAsync(mapper, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = new() { BaseAddress = host.BaseUri };
            string shardPath = $"/webhooks/twitch/conduit/{conduitId:D}/0";

            string challengeBody = """{"challenge":"conduit-verify-token"}""";
            using HttpRequestMessage verifyRequest = CreateSignedRequest(
                shardPath,
                Guid.NewGuid().ToString("D"),
                now,
                "webhook_callback_verification",
                "channel.follow",
                "2",
                challengeBody,
                _conduitSecret);
            using HttpResponseMessage verifyResponse = await client.SendAsync(verifyRequest, TestContext.Current.CancellationToken);
            _ = verifyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = (await verifyResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be("conduit-verify-token");

            string followABody = $$"""
                {
                  "subscription": { "id": "{{subA:D}}", "type": "channel.follow", "version": "2", "status": "enabled" },
                  "event": { "broadcaster_user_id": "1001", "broadcaster_user_login": "streamer_a", "user_id": "u1", "user_login": "viewer1", "user_name": "Viewer1" }
                }
                """;
            string followBBody = $$"""
                {
                  "subscription": { "id": "99999999-9999-9999-9999-999999999999", "type": "channel.follow", "version": "2", "status": "enabled" },
                  "event": { "broadcaster_user_id": "2002", "broadcaster_user_login": "streamer_b", "user_id": "u2", "user_login": "viewer2", "user_name": "Viewer2" }
                }
                """;

            using HttpRequestMessage reqA = CreateSignedRequest(shardPath, Guid.NewGuid().ToString("D"), now, "notification", "channel.follow", "2", followABody, _conduitSecret);
            using HttpRequestMessage reqB = CreateSignedRequest(shardPath, Guid.NewGuid().ToString("D"), now, "notification", "channel.follow", "2", followBBody, _conduitSecret);
            _ = (await client.SendAsync(reqA, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Accepted);
            _ = (await client.SendAsync(reqB, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Accepted);

            _ = coordinator.CapturedEvents.Should().HaveCount(2);
            _ = coordinator.CapturedEvents.Should().Contain(e => e.WorkspaceId == workspaceA && e.PlatformOrigin == PlatformEventOrigin.Primary);
            _ = coordinator.CapturedEvents.Should().Contain(e => e.WorkspaceId == workspaceB && e.PlatformOrigin == PlatformEventOrigin.SimulcastPeer);

            string disabledBody = $$"""
                {
                  "subscription": { "id": "{{Guid.NewGuid():D}}", "type": "conduit.shard.disabled", "version": "1", "status": "enabled" },
                  "event": { "conduit_id": "{{conduitId:D}}", "shard_id": "1", "status": "websocket_disconnected" }
                }
                """;
            using HttpRequestMessage disabledReq = CreateSignedRequest(
                $"/webhooks/twitch/conduit/{conduitId:D}/control",
                Guid.NewGuid().ToString("D"),
                now,
                "notification",
                "conduit.shard.disabled",
                "1",
                disabledBody,
                _conduitSecret);
            _ = (await client.SendAsync(disabledReq, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Accepted);
            _ = disabledCallbacks.Should().ContainSingle();
            _ = disabledCallbacks[0].ConduitId.Should().Be(conduitId);
            _ = disabledCallbacks[0].ShardId.Should().Be("1");
            _ = disabledCallbacks[0].Status.Should().Be(ConduitShard.ShardStatus.WebsocketDisconnected);

            string revokeBody = $$"""{ "subscription": { "id": "{{subA:D}}", "type": "channel.follow", "version": "2", "status": "notification_failures_exceeded" } }""";
            using HttpRequestMessage revokeReq = CreateSignedRequest(shardPath, Guid.NewGuid().ToString("D"), now, "revocation", "channel.follow", "2", revokeBody, _conduitSecret);
            _ = (await client.SendAsync(revokeReq, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Accepted);
            _ = revocations.Should().ContainSingle();
            _ = revocations[0].WorkspaceId.Should().Be(workspaceA);
            _ = revocations[0].Subscription!.Status.Should().Be(EventSubSubscription.SubscriptionStatus.NotificationFailuresExceeded);
        }
    }

    #endregion MapWebhookEndpoints

    #region Helpers

    private static HttpRequestMessage CreateSignedRequest(
        string path,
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

        HttpRequestMessage request = new(HttpMethod.Post, path)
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
            _ = builder.Services.AddRateLimiter(static options =>
                _ = options.AddPolicy(TwitchEventSubWebhookEndpointMapper.WebhookRateLimitPolicyName, static _ => RateLimitPartition.GetNoLimiter("test")));

            WebApplication app = builder.Build();
            _ = app.UseRateLimiter();
            RouteGroupBuilder webhookGroup = app.MapGroup($"/webhooks/{mapper.PluginId}");
            mapper.MapWebhookEndpoints(webhookGroup);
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
