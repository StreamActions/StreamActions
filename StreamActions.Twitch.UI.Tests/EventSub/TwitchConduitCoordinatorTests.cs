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

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Net;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.EventSub.Channel;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Twitch.UI.Services;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Threading.Channels;
using Xunit;
using TwitchConduitShardDisabled = StreamActions.Twitch.EventSub.Conduit.Shard.Disabled;

namespace StreamActions.Twitch.UI.Tests.EventSub;

public sealed class TwitchConduitCoordinatorTests
{
    #region GetAppSessionAsync

    [Fact]
    [Trait("Member", "GetAppSessionAsync")]
    public async Task GetAppSessionAsyncAcquiresCachesAndSingleFlightRefreshesAppTokenBeforeExpiry()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (server.ConfigureAwait(true))
        {
            int tokenCalls = 0;
            server.RegisterHandler("POST", "/oauth2/token", async context =>
            {
                int callNum = Interlocked.Increment(ref tokenCalls);
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    $$"""{"access_token":"app-tok-{{callNum}}","expires_in":300,"token_type":"bearer"}""",
                    context.RequestAborted).ConfigureAwait(false);
            });

            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
            using TwitchAppTokenCache cache = new();
            StubAppCredentialProvider credProvider = new(new PlatformWorkspaceSessionCredentials(
                BroadcasterId: string.Empty,
                BroadcasterLogin: string.Empty,
                ExtraSettings: new Dictionary<string, string>(),
                ScopeWorkspaceId: null,
                ResolvedRole: TokenRole.App,
                Payload: new PlatformTokenPayload(AccessToken: string.Empty, Scopes: [], TokenType: "bearer", ClientId: "cid-1"),
                ClientId: "cid-1",
                ClientSecret: "secret-1")
            {
                IsInstanceApp = true,
            });

            TwitchWorkspaceSessionProvider provider = new(
                credProvider,
                timeProvider,
                server.HelixBaseUri,
                customHttpClient: null,
                appTokenCache: cache,
                customTokenEndpoint: new Uri(server.BaseUri, "/oauth2/token"));

            Task<TwitchWorkspaceSessionLease?>[] concurrent =
            [
                provider.GetAppSessionAsync(null, TestContext.Current.CancellationToken).AsTask(),
                provider.GetAppSessionAsync(null, TestContext.Current.CancellationToken).AsTask(),
                provider.GetAppSessionAsync(null, TestContext.Current.CancellationToken).AsTask(),
            ];
            TwitchWorkspaceSessionLease?[] leases = await Task.WhenAll(concurrent);
            foreach (TwitchWorkspaceSessionLease? lease in leases)
            {
                _ = lease.Should().NotBeNull();
                _ = lease!.TwitchSession.Token!.OAuth.Should().Be("app-tok-1");
                _ = lease.TwitchSession.Token.Type.Should().Be(TwitchToken.TokenType.App);
                _ = lease.IsInstanceApp.Should().BeTrue();
                await lease.DisposeAsync();
            }

            _ = tokenCalls.Should().Be(1);

            // Advance inside the 2-minute refresh skew window (300s expiry - 181s elapsed = 119s left < 120s skew).
            timeProvider.Advance(TimeSpan.FromSeconds(181));
            using TwitchWorkspaceSessionLease? refreshed = await provider.GetAppSessionAsync(null, TestContext.Current.CancellationToken);
            _ = refreshed.Should().NotBeNull();
            _ = refreshed!.TwitchSession.Token!.OAuth.Should().Be("app-tok-2");
            _ = tokenCalls.Should().Be(2);

            // Stored non-expired App Access Token must be reused without calling /oauth2/token.
            StubAppCredentialProvider storedCredProvider = new(new PlatformWorkspaceSessionCredentials(
                BroadcasterId: string.Empty,
                BroadcasterLogin: string.Empty,
                ExtraSettings: new Dictionary<string, string>(),
                ScopeWorkspaceId: null,
                ResolvedRole: TokenRole.App,
                Payload: new PlatformTokenPayload(AccessToken: "stored-app-tok", ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(1), Scopes: [], TokenType: "bearer", ClientId: "cid-2"),
                ClientId: "cid-2",
                ClientSecret: "secret-2")
            {
                IsInstanceApp = true,
            });
            TwitchWorkspaceSessionProvider storedProvider = new(
                storedCredProvider,
                timeProvider,
                server.HelixBaseUri,
                customHttpClient: null,
                appTokenCache: cache,
                customTokenEndpoint: new Uri(server.BaseUri, "/oauth2/token"));

            using TwitchWorkspaceSessionLease? storedLease = await storedProvider.GetAppSessionAsync(null, TestContext.Current.CancellationToken);
            _ = storedLease.Should().NotBeNull();
            _ = storedLease!.TwitchSession.Token!.OAuth.Should().Be("stored-app-tok");
            _ = tokenCalls.Should().Be(2);
        }
    }

    #endregion GetAppSessionAsync

    #region ReconcileShardsAsync

    [Fact]
    [Trait("Member", "ReconcileShardsAsync")]
    public async Task ReconcileShardsAsyncCreatesConduitScalesUpCompactsAndScalesDownAfterCooldown()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryPlatformConduitStateStore stateStore = new();
        DefaultNodeTopology topo0 = new(new NodeBootstrapOptions { InstanceId = "node-0", Mode = NodeMode.Source });
        DefaultNodeTopology topo1 = new(new NodeBootstrapOptions { InstanceId = "node-1", Mode = NodeMode.Source });
        DefaultNodeTopology topo2 = new(new NodeBootstrapOptions { InstanceId = "node-2", Mode = NodeMode.Source });
        SharedConduitLeaseStore leaseStore = new(timeProvider);
        FakeConduitApiClient apiClient = new();
        FakeWebSocketTransport wsTransport = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(timeProvider: timeProvider);
        TwitchEventSubTransportResolver resolver = new();
        TwitchConduitCoordinatorOptions options = new()
        {
            ScaleDownCooldown = TimeSpan.FromSeconds(120),
            ShardAssignTimeout = TimeSpan.FromSeconds(10),
            WelcomeTimeout = TimeSpan.FromSeconds(5),
            DrainTimeout = TimeSpan.FromSeconds(2),
            DrainPollInterval = TimeSpan.FromMilliseconds(20),
        };

        TwitchConduitCoordinator node0 = CreateCoordinator("node-0", leaseStore, stateStore, apiClient, wsTransport, dispatcher, resolver, options, timeProvider, () => 2.0);
        TwitchConduitCoordinator node1 = CreateCoordinator("node-1", leaseStore, stateStore, apiClient, wsTransport, dispatcher, resolver, options, timeProvider, () => 0.0);
        TwitchConduitCoordinator node2 = CreateCoordinator("node-2", leaseStore, stateStore, apiClient, wsTransport, dispatcher, resolver, options, timeProvider, () => 0.0);
        await using (node0.ConfigureAwait(true))
        await using (node1.ConfigureAwait(true))
        await using (node2.ConfigureAwait(true))
        {
            _ = wsTransport.EnqueueNext("ws-0");
            _ = wsTransport.EnqueueNext("ws-1");
            _ = wsTransport.EnqueueNext("ws-2");
            _ = wsTransport.EnqueueNext("ws-1-compact");

            IReadOnlyList<ActiveSourceNodeInfo> twoNodes =
            [
                new("node-0", false, 0, timeProvider.GetUtcNow()),
                new("node-1", false, 0, timeProvider.GetUtcNow()),
            ];

            // Leader creates Conduit with 2 shards and registers conduit.shard.disabled v1.
            await node0.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-0", true, false, twoNodes, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);

            PlatformConduitState createdState = (await stateStore.GetAsync("twitch", "root-client", TestContext.Current.CancellationToken))!;
            _ = createdState.ConduitId.Should().NotBeNullOrWhiteSpace();
            _ = createdState.WebhookSecret.Should().HaveLength(64);
            _ = createdState.ActiveShardCount.Should().Be(2);
            _ = apiClient.CreateConduitCalls.Should().ContainSingle().Which.Should().Be(2);
            _ = apiClient.CreatedSubscriptions.Should().ContainSingle(s => s.Type == TwitchConduitShardDisabled.Type && s.Version == "1");

            // Scale up: 2 -> 3.
            IReadOnlyList<ActiveSourceNodeInfo> threeNodes =
            [
                new("node-0", false, 0, timeProvider.GetUtcNow()),
                new("node-1", false, 0, timeProvider.GetUtcNow()),
                new("node-2", false, 0, timeProvider.GetUtcNow()),
            ];
            await node0.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-0", true, false, threeNodes, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);
            await node1.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-1", false, false, threeNodes, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);
            await node2.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-2", false, false, threeNodes, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);

            _ = apiClient.UpdateConduitCalls.Should().Contain(3);
            IReadOnlyList<PlatformShardLease> leasesAfterScaleUp = await leaseStore.GetShardLeasesAsync("twitch", "root-client", TestContext.Current.CancellationToken);
            _ = leasesAfterScaleUp.Should().HaveCount(3);
            _ = leasesAfterScaleUp.Should().AllSatisfy(static l => l.OwnerInstanceId.Should().NotBeNullOrWhiteSpace());

            // Check load score combines Conduit shard + independent pool connections.
            double node0Load = await node0.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken);
            _ = node0Load.Should().Be(3.0);

            // Simulate node-1 leaving (slot 1 released/unowned), while node-2 owns slot 2 (>= desired 2).
            await leaseStore.AsNode(topo1.InstanceId).ReleaseShardLeaseAsync("twitch", "root-client", 1, TestContext.Current.CancellationToken);
            IReadOnlyList<ActiveSourceNodeInfo> twoRemaining =
            [
                new("node-0", false, 0, timeProvider.GetUtcNow()),
                new("node-2", false, 0, timeProvider.GetUtcNow()),
            ];

            // First reconcile records ScaleDownCandidateSinceUtc; must NOT shrink yet.
            await node0.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-0", true, false, twoRemaining, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);
            PlatformConduitState pendingScaleDown = (await stateStore.GetAsync("twitch", "root-client", TestContext.Current.CancellationToken))!;
            _ = pendingScaleDown.ScaleDownCandidateSinceUtc.Should().NotBeNull();
            _ = apiClient.UpdateConduitCalls.Should().NotContain(2);

            // Still inside 120s cooldown -> must NOT shrink.
            timeProvider.Advance(TimeSpan.FromSeconds(119));
            await node0.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-0", true, false, twoRemaining, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);
            _ = apiClient.UpdateConduitCalls.Should().NotContain(2);

            // Cooldown elapsed: slot 2 is owned while slot 1 is unowned -> must compact BEFORE shrinking.
            timeProvider.Advance(TimeSpan.FromSeconds(2));
            await node0.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-0", true, false, twoRemaining, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);
            _ = apiClient.UpdateConduitCalls.Should().NotContain(2);

            // Node-2 compacts from slot 2 -> slot 1 and releases slot 2.
            await node2.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-2", false, false, twoRemaining, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);

            // Leader now sees slot 2 unowned (OwnerInstanceId == null) -> shrinks Conduit 3 -> 2 and prunes slot 2.
            await node0.ReconcileShardsAsync(
                new PlatformShardReconcileContext("node-0", true, false, twoRemaining, 2, "https://bot.example.com"),
                TestContext.Current.CancellationToken);

            _ = apiClient.UpdateConduitCalls.Should().Contain(2);
            PlatformConduitState afterScaleDown = (await stateStore.GetAsync("twitch", "root-client", TestContext.Current.CancellationToken))!;
            _ = afterScaleDown.ActiveShardCount.Should().Be(2);
            _ = afterScaleDown.ScaleDownCandidateSinceUtc.Should().BeNull();
            IReadOnlyList<PlatformShardLease> prunedLeases = await leaseStore.GetShardLeasesAsync("twitch", "root-client", TestContext.Current.CancellationToken);
            _ = prunedLeases.Should().HaveCount(2);
            _ = prunedLeases.Should().NotContain(static l => l.ShardIndex >= 2);
            _ = topo0.InstanceId.Should().Be("node-0");
            _ = topo2.InstanceId.Should().Be("node-2");
        }
    }

    [Fact]
    [Trait("Member", "PrepareForDrainAsync")]
    public async Task RollingUpdatePrepareForDrainHoldsSocketUntilReplacementAcquiresAndAssignsWebSocketAndHealsDisabledShard()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryPlatformConduitStateStore stateStore = new();
        SharedConduitLeaseStore leaseStore = new(timeProvider);
        FakeConduitApiClient apiClient = new();
        FakeWebSocketTransport wsTransport = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(timeProvider: timeProvider);
        TwitchEventSubTransportResolver resolver = new();
        TwitchConduitCoordinatorOptions options = new()
        {
            ShardAssignTimeout = TimeSpan.FromSeconds(10),
            WelcomeTimeout = TimeSpan.FromSeconds(5),
            DrainTimeout = TimeSpan.FromSeconds(10),
            DrainPollInterval = TimeSpan.FromMilliseconds(25),
        };

        TwitchConduitCoordinator oldPod = CreateCoordinator("pod-old", leaseStore, stateStore, apiClient, wsTransport, dispatcher, resolver, options, timeProvider);
        TwitchConduitCoordinator newPod = CreateCoordinator("pod-new", leaseStore, stateStore, apiClient, wsTransport, dispatcher, resolver, options, timeProvider);
        await using (oldPod.ConfigureAwait(true))
        await using (newPod.ConfigureAwait(true))
        {
            FakeWebSocketConnection oldWs = wsTransport.EnqueueNext("sess-old");
            IReadOnlyList<ActiveSourceNodeInfo> singleNode = [new("pod-old", false, 0, timeProvider.GetUtcNow())];

            await oldPod.ReconcileShardsAsync(
                new PlatformShardReconcileContext("pod-old", true, false, singleNode, 2, null),
                TestContext.Current.CancellationToken);

            _ = oldWs.IsClosed.Should().BeFalse();
            PlatformConduitState state = (await stateStore.GetAsync("twitch", "root-client", TestContext.Current.CancellationToken))!;
            Guid conduitGuid = Guid.Parse(state.ConduitId!);
            _ = apiClient.ShardUpdates.Should().ContainSingle(u => u.ShardId == "0" && u.SessionId == "sess-old");

            // Start SIGTERM drain on oldPod; it marks shard 0 IsHandingOff=true and keeps oldWs open while awaiting takeover.
            Task drainTask = oldPod.PrepareForDrainAsync(TestContext.Current.CancellationToken).AsTask();
            PlatformShardLease handingOffLease = (await leaseStore.GetShardLeasesAsync("twitch", "root-client", TestContext.Current.CancellationToken)).Single();
            _ = handingOffLease.IsHandingOff.Should().BeTrue();
            _ = handingOffLease.OwnerInstanceId.Should().Be("pod-old");
            _ = oldWs.IsClosed.Should().BeFalse();

            // Replacement pod takes over lease with incremented FencingToken, connects WS, receives session_welcome, and updates shard.
            FakeWebSocketConnection newWs = wsTransport.EnqueueNext("sess-new");
            IReadOnlyList<ActiveSourceNodeInfo> rolloutNodes =
            [
                new("pod-old", true, 0, timeProvider.GetUtcNow()),
                new("pod-new", false, 0, timeProvider.GetUtcNow()),
            ];
            await newPod.ReconcileShardsAsync(
                new PlatformShardReconcileContext("pod-new", false, false, rolloutNodes, 2, null),
                TestContext.Current.CancellationToken);

            timeProvider.Advance(TimeSpan.FromMilliseconds(50));
            await drainTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            PlatformShardLease newOwnerLease = (await leaseStore.GetShardLeasesAsync("twitch", "root-client", TestContext.Current.CancellationToken)).Single();
            _ = newOwnerLease.OwnerInstanceId.Should().Be("pod-new");
            _ = newOwnerLease.FencingToken.Should().BeGreaterThan(handingOffLease.FencingToken);
            _ = oldWs.IsClosed.Should().BeTrue();
            _ = newWs.IsClosed.Should().BeFalse();
            _ = apiClient.ShardUpdates.Should().Contain(u => u.ShardId == "0" && u.SessionId == "sess-new");

            // Trigger conduit.shard.disabled self-healing on newPod.
            _ = wsTransport.EnqueueNext("sess-healed");
            await newPod.HandleShardDisabledAsync(conduitGuid, "0", ConduitShard.ShardStatus.WebsocketDisconnected, TestContext.Current.CancellationToken);
            _ = apiClient.ShardUpdates.Should().Contain(u => u.ShardId == "0" && u.SessionId == "sess-healed");
        }
    }

    #endregion ReconcileShardsAsync

    #region DisposeAsync

    [Fact]
    [Trait("Member", "DisposeAsync")]
    public async Task DisposeAsyncClosesOwnedShardsAndIsIdempotent()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryPlatformConduitStateStore stateStore = new();
        SharedConduitLeaseStore leaseStore = new(timeProvider);
        FakeConduitApiClient apiClient = new();
        FakeWebSocketTransport wsTransport = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(timeProvider: timeProvider);
        TwitchEventSubTransportResolver resolver = new();
        TwitchConduitCoordinatorOptions options = new()
        {
            ShardAssignTimeout = TimeSpan.FromSeconds(10),
            WelcomeTimeout = TimeSpan.FromSeconds(5),
        };

        TwitchConduitCoordinator coordinator = CreateCoordinator("pod-dispose", leaseStore, stateStore, apiClient, wsTransport, dispatcher, resolver, options, timeProvider);
        FakeWebSocketConnection ws = wsTransport.EnqueueNext("sess-dispose");
        IReadOnlyList<ActiveSourceNodeInfo> singleNode = [new("pod-dispose", false, 0, timeProvider.GetUtcNow())];

        await coordinator.ReconcileShardsAsync(
            new PlatformShardReconcileContext("pod-dispose", true, false, singleNode, 2, null),
            TestContext.Current.CancellationToken);

        _ = ws.IsClosed.Should().BeFalse();

        await coordinator.DisposeAsync();
        await coordinator.DisposeAsync();

        _ = ws.IsClosed.Should().BeTrue();
    }

    #endregion DisposeAsync

    #region SynchronizeWorkspaceAsync

    [Fact]
    [Trait("Member", "SynchronizeWorkspaceAsync")]
    public async Task SynchronizeWorkspaceAsyncSwitchesZeroDropCreateBeforeDeleteWithMatchingTokenTypesAndHandlesRevocations()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingEventCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, timeProvider: timeProvider);
        FakeWebSocketTransport wsTransport = new();
        FakeConduitApiClient apiClient = new();
        EventSubConnectionPool pool = new(dispatcher, wsTransport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            TwitchEventSubTransportResolver resolver = new();
            TwitchEventSubTransportSynchronizer synchronizer = new(dispatcher, pool, apiClient, resolver, timeProvider);

            Guid workspaceId = Guid.NewGuid();
            Guid conduitId = Guid.NewGuid();
            using TwitchSession userSession = CreateUserSession("root-client", "user-tok");
            using TwitchSession appSession = CreateAppSession("root-client", "app-tok");
            TwitchDesiredEventSubSubscription followSub = new(
                Follow.Type,
                Follow.Version,
                new BroadcasterAndModeratorUserIdCondition { BroadcasterUserId = "1001", ModeratorUserId = "1001" });

            // 1. Start on Direct WebSocket.
            _ = wsTransport.EnqueueNext("ws-sub-1");
            IReadOnlyList<Guid> wsIds = await synchronizer.SynchronizeWorkspaceAsync(
                new WorkspaceEventSubSyncRequest(
                    workspaceId,
                    PlatformEventOrigin.Primary,
                    "root-client",
                    "1001",
                    "streamer",
                    TwitchEventSubTransportMode.WebSocket,
                    [followSub],
                    UserSession: userSession,
                    AppSession: appSession),
                TestContext.Current.CancellationToken);
            Guid oldWsSubId = wsIds.Single();

            // 2. Switch WebSocket -> ConduitWebhook: must CREATE new with App token FIRST, THEN DELETE old with User token.
            apiClient.Operations.Clear();
            IReadOnlyList<Guid> conduitIds = await synchronizer.SynchronizeWorkspaceAsync(
                new WorkspaceEventSubSyncRequest(
                    workspaceId,
                    PlatformEventOrigin.Primary,
                    "root-client",
                    "1001",
                    "streamer",
                    TwitchEventSubTransportMode.ConduitWebhook,
                    [followSub],
                    UserSession: userSession,
                    AppSession: appSession,
                    ConduitId: conduitId),
                TestContext.Current.CancellationToken);
            Guid conduitSubId = conduitIds.Single();

            _ = apiClient.Operations.Should().HaveCount(2);
            _ = apiClient.Operations[0].Kind.Should().Be("CREATE");
            _ = apiClient.Operations[0].TokenType.Should().Be(TwitchToken.TokenType.App);
            _ = apiClient.Operations[1].Kind.Should().Be("DELETE");
            _ = apiClient.Operations[1].SubscriptionId.Should().Be(oldWsSubId);
            _ = apiClient.Operations[1].TokenType.Should().Be(TwitchToken.TokenType.User);

            // 3. Switch ConduitWebhook -> Webhook failing create must NOT delete the existing Conduit subscription.
            apiClient.Operations.Clear();
            apiClient.FailNextCreate = true;
            Func<Task> failedSwitch = () => synchronizer.SynchronizeWorkspaceAsync(
                new WorkspaceEventSubSyncRequest(
                    workspaceId,
                    PlatformEventOrigin.Primary,
                    "root-client",
                    "1001",
                    "streamer",
                    TwitchEventSubTransportMode.Webhook,
                    [followSub],
                    UserSession: userSession,
                    AppSession: appSession,
                    PublicWebhookBaseUrl: "https://bot.example.com"),
                TestContext.Current.CancellationToken);
            _ = await failedSwitch.Should().ThrowAsync<InvalidOperationException>();
            _ = apiClient.Operations.Should().NotContain(static o => o.Kind == "DELETE");
            _ = synchronizer.GetWorkspaceMode(workspaceId).Should().Be(TwitchEventSubTransportMode.ConduitWebhook);

            // 4. Switch ConduitWebhook -> Webhook succeeds using App token for both CREATE and DELETE.
            apiClient.Operations.Clear();
            _ = await synchronizer.SynchronizeWorkspaceAsync(
                new WorkspaceEventSubSyncRequest(
                    workspaceId,
                    PlatformEventOrigin.Primary,
                    "root-client",
                    "1001",
                    "streamer",
                    TwitchEventSubTransportMode.Webhook,
                    [followSub],
                    UserSession: userSession,
                    AppSession: appSession,
                    PublicWebhookBaseUrl: "https://bot.example.com"),
                TestContext.Current.CancellationToken);

            _ = apiClient.Operations.Should().HaveCount(2);
            _ = apiClient.Operations[0].Kind.Should().Be("CREATE");
            _ = apiClient.Operations[0].TokenType.Should().Be(TwitchToken.TokenType.App);
            _ = apiClient.Operations[1].Kind.Should().Be("DELETE");
            _ = apiClient.Operations[1].SubscriptionId.Should().Be(conduitSubId);
            _ = apiClient.Operations[1].TokenType.Should().Be(TwitchToken.TokenType.App);
            _ = synchronizer.GetWorkspaceWebhookSecret(workspaceId).Should().HaveLength(64);

            // 5. Revocation handling flags reauth and resubscribe cleanly.
            await synchronizer.HandleRevocationAsync(
                workspaceId,
                new EventSubSubscription { Id = Guid.NewGuid(), Type = Follow.Type, Status = EventSubSubscription.SubscriptionStatus.AuthorizationRevoked },
                TestContext.Current.CancellationToken);
            await synchronizer.HandleRevocationAsync(
                workspaceId,
                new EventSubSubscription { Id = Guid.NewGuid(), Type = Follow.Type, Status = EventSubSubscription.SubscriptionStatus.NotificationFailuresExceeded },
                TestContext.Current.CancellationToken);

            TwitchEventSubRevocationState? revocation = synchronizer.GetWorkspaceRevocationState(workspaceId);
            _ = revocation.Should().NotBeNull();
            _ = revocation!.RequiresReauthorization.Should().BeTrue();
            _ = revocation.PendingResubscribe.Should().BeTrue();
        }
    }

    #endregion SynchronizeWorkspaceAsync

    #region EventSubConnectionPoolSafety

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task EventSubConnectionPoolDoesNotMisattributeUnmatchedSubscriptionIdAndHandlesOwnershipChanged()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingEventCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, timeProvider: timeProvider);
        FakeWebSocketTransport wsTransport = new();
        FakeConduitApiClient apiClient = new();
        DefaultNodeTopology topology = new(new NodeBootstrapOptions { InstanceId = "src-0", Mode = NodeMode.Source });
        Guid wsA = Guid.NewGuid();
        Guid wsB = Guid.NewGuid();
        SimpleShardRouter router = new(new Dictionary<Guid, int> { [wsA] = 0, [wsB] = 1 }, ownedBucket: 0);

        EventSubConnectionPool pool = new(dispatcher, wsTransport, apiClient, timeProvider, nodeTopology: topology, shardRouter: router);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateUserSession("root-client", "tok-shared");
            FakeWebSocketConnection socket = wsTransport.EnqueueNext("ws-shared");
            _ = await pool.SubscribeAsync(
                new EventSubSubscriptionRequest(wsA, PlatformEventOrigin.Primary, "1001", "a", session, Follow.Type, Follow.Version, new BroadcasterAndModeratorUserIdCondition { BroadcasterUserId = "1001", ModeratorUserId = "1001" }),
                TestContext.Current.CancellationToken);

            // Send notification with an UNKNOWN subscription ID; must NOT misattribute to wsA.
            socket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent<Follow>
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.Notification,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                        SubscriptionType = Follow.Type,
                    },
                    Payload = new EventPayload<Follow>
                    {
                        Subscription = new EventSubSubscription { Id = Guid.NewGuid(), Type = Follow.Type },
                        Event = new Follow { BroadcasterUserId = "9999", BroadcasterUserLogin = "other", UserId = "u1", UserLogin = "v1", UserName = "V1" },
                    },
                },
            });

            socket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.SessionKeepAlive,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                    },
                },
            });

            await socket.WaitForReceiveCountAsync(3, TestContext.Current.CancellationToken);
            _ = coordinator.CapturedEvents.Should().BeEmpty();

            // OwnershipChanged rebalance disconnects wsA and invokes acquire callback for wsB.
            bool acquiredWsB = false;
            pool.RegisterWorkspaceAcquireCallback(wsB, _ =>
            {
                acquiredWsB = true;
                return ValueTask.CompletedTask;
            });

            router.SetOwnedBucket(1);
            await pool.ReconcileOwnershipChangeAsync(
                new PartitionOwnershipChangedEventArgs("source", [1], [1], [0]),
                TestContext.Current.CancellationToken);

            _ = pool.GetWorkspaceShardSnapshots(wsA).Should().BeEmpty();
            _ = acquiredWsB.Should().BeTrue();
        }
    }

    #endregion EventSubConnectionPoolSafety

    #region Helpers

    private static TwitchConduitCoordinator CreateCoordinator(
        string instanceId,
        SharedConduitLeaseStore sharedLeaseStore,
        InMemoryPlatformConduitStateStore stateStore,
        FakeConduitApiClient apiClient,
        FakeWebSocketTransport wsTransport,
        TwitchEventSubNotificationDispatcher dispatcher,
        TwitchEventSubTransportResolver resolver,
        TwitchConduitCoordinatorOptions options,
        TimeProvider timeProvider,
        Func<double>? independentConnections = null) =>
        new(
            appSessionFactory: (_, _) => ValueTask.FromResult<TwitchWorkspaceSessionLease?>(
                new TwitchWorkspaceSessionLease(CreateAppSession("root-client", "app-tok"), string.Empty, string.Empty)
                {
                    ClientId = "root-client",
                    IsInstanceApp = true,
                }),
            scopeTargetsProvider: _ => ValueTask.FromResult<IReadOnlyList<TwitchConduitScopeTarget>>(
            [
                new TwitchConduitScopeTarget("root-client", null, true, 3, ShardAssignmentMode.DynamicLease, 1, "Auto"),
            ]),
            dispatcher,
            resolver,
            apiClient,
            wsTransport,
            stateStore,
            sharedLeaseStore.AsNode(instanceId),
            options,
            timeProvider,
            independentConnectionCountProvider: independentConnections);

    private static TwitchSession CreateUserSession(string clientId, string accessToken) => new()
    {
        CustomClientId = clientId,
        Token = new TwitchToken { OAuth = accessToken, Type = TwitchToken.TokenType.User, UserId = "1001" },
    };

    private static TwitchSession CreateAppSession(string clientId, string accessToken) => new()
    {
        CustomClientId = clientId,
        Token = new TwitchToken { OAuth = accessToken, Type = TwitchToken.TokenType.App },
    };

    private sealed class StubAppCredentialProvider(PlatformWorkspaceSessionCredentials credentials) : IPlatformSessionCredentialProvider
    {
        public ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformWorkspaceSessionCredentials?>(null);

        public ValueTask<PlatformWorkspaceSessionCredentials?> GetAppCredentialsAsync(Guid? workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformWorkspaceSessionCredentials?>(credentials);

        public ValueTask<PlatformTokenPayload?> RefreshTokenAsync(Guid? scopeWorkspaceId, string platformId, TokenRole role, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformTokenPayload?>(null);
    }

    private sealed class RecordingEventCoordinator : IPlatformEventCoordinator
    {
        public ConcurrentQueue<NormalizedPlatformEvent> CapturedEvents { get; } = new();

        public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(NormalizedPlatformEvent platformEvent, CancellationToken cancellationToken = default)
        {
            this.CapturedEvents.Enqueue(platformEvent);
            return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
        }
    }

    private sealed class SimpleShardRouter(Dictionary<Guid, int> buckets, int ownedBucket) : IWorkspaceShardRouter
    {
        private int _ownedBucket = ownedBucket;

        public void SetOwnedBucket(int bucket) => this._ownedBucket = bucket;

        public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) =>
            buckets.TryGetValue(workspaceId, out int bucket) && bucket == this._ownedBucket;

        public int GetShardForWorkspace(Guid workspaceId) => buckets.GetValueOrDefault(workspaceId);
    }

    /// <summary>
    /// Simulates a shared multi-node database lease table using distinct per-node instance IDs over a single backing dictionary.
    /// </summary>
    private sealed class SharedConduitLeaseStore(TimeProvider timeProvider)
    {
        private readonly Lock _gate = new();
        private readonly TimeProvider _timeProvider = timeProvider;
        private readonly Dictionary<(string PlatformId, string ScopeKey, int ShardIndex), PlatformShardLease> _rows = [];

        public ValueTask<IReadOnlyList<PlatformShardLease>> GetShardLeasesAsync(string platformId, string scopeKey, CancellationToken cancellationToken = default) =>
            this.AsNode(string.Empty).GetShardLeasesAsync(platformId, scopeKey, cancellationToken);

        public IPlatformShardLeaseStore AsNode(string instanceId) => new NodeView(this, instanceId);

        private sealed class NodeView(SharedConduitLeaseStore owner, string instanceId) : IPlatformShardLeaseStore
        {
            public ValueTask<IReadOnlyList<ActiveSourceNodeInfo>> GetActiveSourceNodesAsync(CancellationToken cancellationToken = default) =>
                ValueTask.FromResult<IReadOnlyList<ActiveSourceNodeInfo>>([]);

            public ValueTask<bool> IsSourceLeaderAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

            public ValueTask<IReadOnlyList<PlatformShardLease>> GetShardLeasesAsync(string platformId, string scopeKey, CancellationToken cancellationToken = default)
            {
                lock (owner._gate)
                {
                    return ValueTask.FromResult<IReadOnlyList<PlatformShardLease>>(
                        [.. owner._rows.Values.Where(r => r.PlatformId == platformId && r.ScopeKey == scopeKey).OrderBy(static r => r.ShardIndex)]);
                }
            }

            public ValueTask EnsureShardSlotsAsync(string platformId, string scopeKey, string? externalCoordinatorId, int desiredShardCount, CancellationToken cancellationToken = default)
            {
                DateTimeOffset now = owner._timeProvider.GetUtcNow();
                lock (owner._gate)
                {
                    for (int i = 0; i < desiredShardCount; i++)
                    {
                        (string, string, int) key = (platformId, scopeKey, i);
                        if (!owner._rows.ContainsKey(key))
                        {
                            owner._rows[key] = new PlatformShardLease(platformId, scopeKey, externalCoordinatorId, i, null, 0, PlatformShardTransportKind.WebSocket, null, false, null, now, now, now);
                        }
                    }
                }

                return ValueTask.CompletedTask;
            }

            public ValueTask<int> PruneReleasedShardSlotsAboveAsync(string platformId, string scopeKey, int targetShardCount, CancellationToken cancellationToken = default)
            {
                lock (owner._gate)
                {
                    List<(string, string, int)> keys = [.. owner._rows.Where(p => p.Value.PlatformId == platformId && p.Value.ScopeKey == scopeKey && p.Value.ShardIndex >= targetShardCount && p.Value.OwnerInstanceId is null).Select(static p => p.Key)];
                    foreach ((string, string, int) key in keys)
                    {
                        _ = owner._rows.Remove(key);
                    }

                    return ValueTask.FromResult(keys.Count);
                }
            }

            public ValueTask<long?> TryAcquireShardLeaseAsync(string platformId, string scopeKey, int shardIndex, long expectedFencingToken, PlatformShardTransportKind transportKind, CancellationToken cancellationToken = default)
            {
                DateTimeOffset now = owner._timeProvider.GetUtcNow();
                lock (owner._gate)
                {
                    (string, string, int) key = (platformId, scopeKey, shardIndex);
                    if (!owner._rows.TryGetValue(key, out PlatformShardLease? row) || row.FencingToken != expectedFencingToken)
                    {
                        return ValueTask.FromResult<long?>(null);
                    }

                    bool acquirable = row.OwnerInstanceId is null || row.OwnerInstanceId == instanceId || row.LeaseExpiresAtUtc <= now || row.IsHandingOff;
                    if (!acquirable)
                    {
                        return ValueTask.FromResult<long?>(null);
                    }

                    long next = expectedFencingToken + 1;
                    owner._rows[key] = row with { OwnerInstanceId = instanceId, FencingToken = next, TransportKind = transportKind, IsHandingOff = false, PendingOwnerInstanceId = null, LeaseAcquiredAtUtc = now, LeaseExpiresAtUtc = now.AddMinutes(5), UpdatedAtUtc = now };
                    return ValueTask.FromResult<long?>(next);
                }
            }

            public ValueTask<bool> TryRenewShardLeaseAsync(string platformId, string scopeKey, int shardIndex, long fencingToken, string? shardStatus = null, CancellationToken cancellationToken = default)
            {
                DateTimeOffset now = owner._timeProvider.GetUtcNow();
                lock (owner._gate)
                {
                    (string, string, int) key = (platformId, scopeKey, shardIndex);
                    if (!owner._rows.TryGetValue(key, out PlatformShardLease? row) || row.OwnerInstanceId != instanceId || row.FencingToken != fencingToken || row.IsHandingOff)
                    {
                        return ValueTask.FromResult(false);
                    }

                    owner._rows[key] = row with { ShardStatus = shardStatus ?? row.ShardStatus, LeaseExpiresAtUtc = now.AddMinutes(5), UpdatedAtUtc = now };
                    return ValueTask.FromResult(true);
                }
            }

            public ValueTask<bool> MarkShardHandingOffAsync(string platformId, string scopeKey, int shardIndex, string? pendingOwnerInstanceId = null, CancellationToken cancellationToken = default)
            {
                DateTimeOffset now = owner._timeProvider.GetUtcNow();
                lock (owner._gate)
                {
                    (string, string, int) key = (platformId, scopeKey, shardIndex);
                    if (!owner._rows.TryGetValue(key, out PlatformShardLease? row) || row.OwnerInstanceId != instanceId)
                    {
                        return ValueTask.FromResult(false);
                    }

                    owner._rows[key] = row with { IsHandingOff = true, PendingOwnerInstanceId = pendingOwnerInstanceId, UpdatedAtUtc = now };
                    return ValueTask.FromResult(true);
                }
            }

            public ValueTask ReleaseShardLeaseAsync(string platformId, string scopeKey, int shardIndex, CancellationToken cancellationToken = default)
            {
                DateTimeOffset now = owner._timeProvider.GetUtcNow();
                lock (owner._gate)
                {
                    (string, string, int) key = (platformId, scopeKey, shardIndex);
                    if (owner._rows.TryGetValue(key, out PlatformShardLease? row) && row.OwnerInstanceId == instanceId)
                    {
                        owner._rows[key] = row with { OwnerInstanceId = null, IsHandingOff = false, PendingOwnerInstanceId = null, UpdatedAtUtc = now };
                    }
                }

                return ValueTask.CompletedTask;
            }

            public ValueTask ReleaseAllOwnedShardLeasesAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        }
    }

    private sealed class FakeConduitApiClient : IEventSubSubscriptionApiClient
    {
        private Conduit? _conduit;

        public bool FailNextCreate { get; set; }

        public List<int> CreateConduitCalls { get; } = [];

        public List<int> UpdateConduitCalls { get; } = [];

        public List<(string ShardId, string? SessionId, string? Callback)> ShardUpdates { get; } = [];

        public List<EventSubSubscription> CreatedSubscriptions { get; } = [];

        public List<(string Kind, Guid SubscriptionId, TwitchToken.TokenType? TokenType)> Operations { get; } = [];

        public ValueTask<ResponseData<EventSubSubscription>?> CreateSubscriptionAsync(TwitchSession session, EventSubSubscriptionCreationParameters parameters, CancellationToken cancellationToken = default)
        {
            Guid id = Guid.NewGuid();
            this.Operations.Add(("CREATE", id, session.Token?.Type));
            if (this.FailNextCreate)
            {
                this.FailNextCreate = false;
                return ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription> { Status = HttpStatusCode.BadRequest });
            }

            EventSubSubscription sub = new()
            {
                Id = id,
                Type = parameters.Type,
                Version = parameters.Version,
                Condition = parameters.Condition,
                Transport = parameters.Transport,
                Status = EventSubSubscription.SubscriptionStatus.Enabled,
                Cost = 1,
            };
            this.CreatedSubscriptions.Add(sub);
            return ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription> { Status = HttpStatusCode.Accepted, Data = [sub] });
        }

        public ValueTask<JsonApiResponse?> DeleteSubscriptionAsync(TwitchSession session, Guid subscriptionId, CancellationToken cancellationToken = default)
        {
            this.Operations.Add(("DELETE", subscriptionId, session.Token?.Type));
            return ValueTask.FromResult<JsonApiResponse?>(new JsonApiResponse { Status = HttpStatusCode.NoContent });
        }

        public ValueTask<ResponseData<EventSubSubscription>?> GetSubscriptionsAsync(TwitchSession session, EventSubSubscription.SubscriptionStatus? status = null, string? type = null, string? userId = null, Guid? subscriptionId = null, Guid? conduitId = null, string? after = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription>
            {
                Status = HttpStatusCode.OK,
                Data = [.. this.CreatedSubscriptions.Where(s => string.IsNullOrWhiteSpace(type) || string.Equals(s.Type, type, StringComparison.OrdinalIgnoreCase))],
            });

        public ValueTask<ResponseData<Conduit>?> GetConduitsAsync(TwitchSession session, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ResponseData<Conduit>?>(new ResponseData<Conduit> { Status = HttpStatusCode.OK, Data = this._conduit is not null ? [this._conduit] : [] });

        public ValueTask<ResponseData<Conduit>?> CreateConduitAsync(TwitchSession session, ConduitCreationParameters parameters, CancellationToken cancellationToken = default)
        {
            int count = parameters.ShardCount ?? 1;
            this.CreateConduitCalls.Add(count);
            this._conduit = new Conduit { Id = Guid.NewGuid(), ShardCount = count };
            return ValueTask.FromResult<ResponseData<Conduit>?>(new ResponseData<Conduit> { Status = HttpStatusCode.OK, Data = [this._conduit] });
        }

        public ValueTask<ResponseData<Conduit>?> UpdateConduitAsync(TwitchSession session, ConduitUpdateParameters parameters, CancellationToken cancellationToken = default)
        {
            int count = parameters.ShardCount ?? 1;
            this.UpdateConduitCalls.Add(count);
            this._conduit = new Conduit { Id = parameters.Id, ShardCount = count };
            return ValueTask.FromResult<ResponseData<Conduit>?>(new ResponseData<Conduit> { Status = HttpStatusCode.OK, Data = [this._conduit] });
        }

        public ValueTask<ConduitShardUpdateResponse?> UpdateConduitShardsAsync(TwitchSession session, ConduitShardUpdateParameters parameters, CancellationToken cancellationToken = default)
        {
            List<ConduitShard> updated = [];
            foreach (ConduitShardUpdateShardParameters shard in parameters.Shards ?? [])
            {
                this.ShardUpdates.Add((shard.Id ?? string.Empty, shard.Transport?.SessionId, shard.Transport?.Callback));
                updated.Add(new ConduitShard { Id = shard.Id, Status = ConduitShard.ShardStatus.Enabled, Transport = shard.Transport });
            }

            return ValueTask.FromResult<ConduitShardUpdateResponse?>(new ConduitShardUpdateResponse { Status = HttpStatusCode.Accepted, Data = updated });
        }
    }

    private sealed class FakeWebSocketTransport : IEventSubWebSocketTransport
    {
        private readonly ConcurrentQueue<FakeWebSocketConnection> _planned = new();

        public FakeWebSocketConnection EnqueueNext(string sessionId, int keepaliveSeconds = 30)
        {
            FakeWebSocketConnection conn = new();
            conn.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent
                {
                    Metadata = new EventMetadata { MessageId = Guid.NewGuid(), MessageType = EventMetadata.MessageTypes.SessionWelcome, MessageTimestamp = DateTime.UtcNow },
                    Payload = new EventPayload { Session = new EventSubSession { Id = sessionId, KeepaliveTimeoutSeconds = keepaliveSeconds } },
                },
            });
            this._planned.Enqueue(conn);
            return conn;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership transfers to the caller.")]
        public ValueTask<IEventSubWebSocketConnection> ConnectAsync(int? keepaliveTimeoutSeconds = null, Uri? uri = null, CancellationToken cancellationToken = default) =>
            this._planned.TryDequeue(out FakeWebSocketConnection? conn)
                ? ValueTask.FromResult<IEventSubWebSocketConnection>(conn)
                : throw new InvalidOperationException("No planned FakeWebSocketConnection available.");
    }

    private sealed class FakeWebSocketConnection : IEventSubWebSocketConnection
    {
        private readonly Channel<EventSubWebsocketResult> _incoming = Channel.CreateUnbounded<EventSubWebsocketResult>();
        private int _receiveCount;
        private int _closed;

        public bool IsClosed => Volatile.Read(ref this._closed) != 0;

        public void EnqueueMessage(EventSubWebsocketResult result) => _ = this._incoming.Writer.TryWrite(result);

        public async ValueTask<EventSubWebsocketResult> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            _ = Interlocked.Increment(ref this._receiveCount);
            try
            {
                return await this._incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                return new EventSubWebsocketResult { Exception = ex };
            }
            catch (ChannelClosedException)
            {
                return new EventSubWebsocketResult { CloseCode = Twitch.EventSub.EventSub.CloseCodes.NormalClosure };
            }
        }

        public async Task WaitForReceiveCountAsync(int expectedCount, CancellationToken cancellationToken)
        {
            while (Volatile.Read(ref this._receiveCount) < expectedCount)
            {
                await Task.Delay(5, cancellationToken).ConfigureAwait(false);
            }
        }

        public ValueTask CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken = default)
        {
            _ = Interlocked.Exchange(ref this._closed, 1);
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _ = Interlocked.Exchange(ref this._closed, 1);
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    #endregion Helpers
}
