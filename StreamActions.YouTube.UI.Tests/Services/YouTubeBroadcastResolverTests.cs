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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Plugins;
using StreamActions.YouTube.UI.Services;
using StreamActions.YouTube.UI.Tests.TestDoubles;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.YouTube.UI.Tests.Services;

/// <summary>
/// Unit and integration tests for <see cref="YouTubeBroadcastResolver"/> covering two-tier polling with
/// <see cref="FakeTimeProvider"/>, live chat binding, event emission, caching, batched public lookups, and shard gating.
/// </summary>
public sealed class YouTubeBroadcastResolverTests
{
    #region PollDueWorkspacesAsync

    [Fact]
    [Trait("Member", "PollDueWorkspacesAsync")]
    public async Task TwoTierResolverTransitionsOfflineToLiveUpdatesTitleAndViewersAndDetachesOnComplete()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        YouTubePluginOptions options = new()
        {
            OfflinePollInterval = TimeSpan.FromMinutes(5),
            LivePollInterval = TimeSpan.FromSeconds(45),
            DailyQuotaSoftCap = 7_500,
            DailyQuotaHardCap = 10_000,
        };

        YouTubeQuotaBudgetService quotaService = new(options, timeProvider);
        InMemoryWorkspaceKeyValueStore kvStore = new();
        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        ServiceProvider cacheProvider = cacheServices.BuildServiceProvider();
        await using (cacheProvider.ConfigureAwait(true))
        {
            HybridCache hybridCache = cacheProvider.GetRequiredService<HybridCache>();
            RecordingPlatformEventCoordinator eventCoordinator = new();
            RecordingInboundChatIngress chatIngress = new();

            string phase = "offline";
            string streamTitle = "Coding Stream";
            string categoryId = "20";
            ulong viewers = 120;

            KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
            {
                if (ctx.Request.Path == "/liveBroadcasts")
                {
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    if (phase == "offline")
                    {
                        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { items = Array.Empty<object>() })).ConfigureAwait(false);
                        return;
                    }

                    string lifeCycleStatus = phase == "live" ? "live" : "complete";
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "bc-123",
                                snippet = new
                                {
                                    title = streamTitle,
                                    liveChatId = "chat-abc",
                                    actualStartTime = "2026-06-15T18:05:00Z",
                                },
                                status = new { lifeCycleStatus },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;
                }

                if (ctx.Request.Path == "/videos")
                {
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                id = "bc-123",
                                snippet = new { title = streamTitle, categoryId },
                                liveStreamingDetails = new
                                {
                                    activeLiveChatId = "chat-abc",
                                    concurrentViewers = viewers,
                                },
                            },
                        },
                    })).ConfigureAwait(false);
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            }, ct);
            await using (mockServer.ConfigureAwait(true))
            {

                StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
                YouTubeWorkspaceSessionProvider sessionProvider = new(
                    credentialProvider,
                    quotaService,
                    timeProvider,
                    customBaseUri: mockServer.BaseUri);

                TaskCompletionSource<bool> streamBoundTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                YouTubeLiveChatEventNormalizer normalizer = new(chatIngress, eventCoordinator, timeProvider);
                YouTubeChatPlatform chatPlatform = new(
                    sessionProvider,
                    normalizer,
                    streamFactory: (_, _, token) => WaitUntilCancelledAsync(streamBoundTcs, token));
                await using (chatPlatform.ConfigureAwait(true))
                {

                    YouTubeChapterTracker chapterTracker = new(kvStore, sessionProvider, options, timeProvider);
                    YouTubeBroadcastResolver resolver = new(
                        sessionProvider,
                        quotaService,
                        chatPlatform,
                        chapterTracker,
                        eventCoordinator,
                        kvStore,
                        hybridCache,
                        options: options,
                        timeProvider: timeProvider);
                    await using (resolver.ConfigureAwait(true))
                    {
                        await resolver.RegisterWorkspaceAsync(workspaceId, ct);

                        // 1. Offline poll -> zero liveChatMessages quota, zero search.list calls.
                        await resolver.PollDueWorkspacesAsync(ct);
                        YouTubeBroadcastState? offlineState = await resolver.GetStateAsync(workspaceId, ct);
                        _ = offlineState.Should().NotBeNull();
                        _ = offlineState!.IsLive.Should().BeFalse();
                        _ = offlineState.CurrentPollInterval.Should().Be(TimeSpan.FromMinutes(5));
                        _ = chatPlatform.IsListening(workspaceId).Should().BeFalse();
                        _ = mockServer.Requests.Should().NotContain(static r => r.Path.Contains("search", StringComparison.OrdinalIgnoreCase));
                        _ = mockServer.Requests.Should().NotContain(static r => r.Path.Contains("liveChat", StringComparison.OrdinalIgnoreCase));

                        // Before 5m elapses, PollDueWorkspacesAsync should not issue another HTTP poll.
                        int reqCountBefore = mockServer.Requests.Count;
                        timeProvider.Advance(TimeSpan.FromMinutes(4));
                        await resolver.PollDueWorkspacesAsync(ct);
                        _ = mockServer.Requests.Count.Should().Be(reqCountBefore);

                        // 2. Advance past 5m and transition to LIVE.
                        phase = "live";
                        timeProvider.Advance(TimeSpan.FromMinutes(1));
                        await resolver.PollDueWorkspacesAsync(ct);

                        _ = await streamBoundTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                        YouTubeBroadcastState? liveState = await resolver.GetStateAsync(workspaceId, ct);
                        _ = liveState!.IsLive.Should().BeTrue();
                        _ = liveState.BroadcastId.Should().Be("bc-123");
                        _ = liveState.LiveChatId.Should().Be("chat-abc");
                        _ = liveState.ConcurrentViewers.Should().Be(120UL);
                        _ = liveState.CurrentPollInterval.Should().Be(TimeSpan.FromSeconds(45));
                        _ = chatPlatform.IsListening(workspaceId).Should().BeTrue();
                        _ = eventCoordinator.Events.Should().Contain(static e => e.EventType == "stream.online");
                        _ = (await kvStore.GetStringAsync(workspaceId, YouTubeBroadcastResolver.BroadcastCacheTableName, YouTubeBroadcastResolver.BroadcastSectionName, "live_broadcast_id", null, ct))
                            .Should().Be("bc-123");

                        // 3. Advance 45s -> title/category change emits channel.update + chapter marker.
                        streamTitle = "Boss Rush!";
                        categoryId = "21";
                        viewers = 450;
                        timeProvider.Advance(TimeSpan.FromSeconds(45));
                        await resolver.PollDueWorkspacesAsync(ct);

                        YouTubeBroadcastState? updatedState = await resolver.GetStateAsync(workspaceId, ct);
                        _ = updatedState!.Title.Should().Be("Boss Rush!");
                        _ = updatedState.ConcurrentViewers.Should().Be(450UL);
                        _ = eventCoordinator.Events.Should().Contain(static e => e.EventType == "channel.update");
                        _ = (await chapterTracker.GetMarkersAsync(workspaceId, ct))
                            .Should().Contain(static m => m.Source == "category" && m.Label == "21");

                        // 4. Advance 45s -> broadcast completes -> detaches live chat listener + emits stream.offline.
                        phase = "complete";
                        timeProvider.Advance(TimeSpan.FromSeconds(45));
                        await resolver.PollDueWorkspacesAsync(ct);

                        YouTubeBroadcastState? endedState = await resolver.GetStateAsync(workspaceId, ct);
                        _ = endedState!.IsLive.Should().BeFalse();
                        _ = endedState.CurrentPollInterval.Should().Be(TimeSpan.FromMinutes(5));
                        _ = chatPlatform.IsListening(workspaceId).Should().BeFalse();
                        _ = eventCoordinator.Events.Should().Contain(static e => e.EventType == "stream.offline");
                    }
                }
            }
        }
    }

    [Fact]
    [Trait("Member", "PollDueWorkspacesAsync")]
    public async Task TwoTierResolverAppliesQuotaBackoffAndBlocksOfflinePollAtHardCap()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        YouTubePluginOptions options = new()
        {
            OfflinePollInterval = TimeSpan.FromMinutes(5),
            DailyQuotaSoftCap = 75,
            DailyQuotaHardCap = 100,
        };

        YouTubeQuotaBudgetService quotaService = new(options, timeProvider);
        StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            await ctx.Response.WriteAsync("{\"items\":[]}").ConfigureAwait(false);
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);
            YouTubeChatPlatform chatPlatform = new(sessionProvider, new YouTubeLiveChatEventNormalizer());
            await using (chatPlatform.ConfigureAwait(true))
            {
                YouTubeBroadcastResolver resolver = new(sessionProvider, quotaService, chatPlatform, options: options, timeProvider: timeProvider);
                await using (resolver.ConfigureAwait(true))
                {
                    // Push usage to 75% -> 2x slow-poll backoff -> 10m cadence.
                    quotaService.RecordConsumption("yt-client-1", "seed", 75);
                    YouTubeBroadcastState? state2x = await resolver.RefreshWorkspaceAsync(workspaceId, ct);
                    _ = state2x!.CurrentPollInterval.Should().Be(TimeSpan.FromMinutes(10));
                    int requestsBeforeHardCap = mockServer.Requests.Count;

                    // Push usage to 100% -> hard cap reached -> offline poll skipped with zero API calls.
                    quotaService.RecordConsumption("yt-client-1", "seed", 25);
                    YouTubeBroadcastState? blockedState = await resolver.RefreshWorkspaceAsync(workspaceId, ct);
                    _ = blockedState!.LastError.Should().Contain("hard cap");
                    _ = mockServer.Requests.Count.Should().Be(requestsBeforeHardCap);
                }
            }
        }
    }

    #endregion PollDueWorkspacesAsync

    #region BatchedPublicAndShardRouting

    [Fact]
    [Trait("Member", "GetPublicVideosBatchedAsync")]
    public async Task BatchedPublicQueriesChunkBy50AndHonorShardRouting()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid ownedWorkspace = Guid.NewGuid();
        Guid unownedWorkspace = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            string idsParam = ctx.Request.Query["id"].ToString();
            string[] ids = idsParam.Split(',', StringSplitOptions.RemoveEmptyEntries);
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            object[] items = [.. ids.Select(id => (object)new { id, snippet = new { title = "Item " + id } })];
            await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { items })).ConfigureAwait(false);
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(ownedWorkspace, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);
            YouTubeChatPlatform chatPlatform = new(
                sessionProvider,
                new YouTubeLiveChatEventNormalizer(),
                nodeTopology: new TestNodeTopology(NodeMode.Source),
                shardRouter: new TestWorkspaceShardRouter(id => id == ownedWorkspace));
            await using (chatPlatform.ConfigureAwait(true))
            {
                YouTubeBroadcastResolver resolver = new(
                    sessionProvider,
                    quotaService,
                    chatPlatform,
                    nodeTopology: new TestNodeTopology(NodeMode.Source),
                    shardRouter: new TestWorkspaceShardRouter(id => id == ownedWorkspace),
                    timeProvider: timeProvider);
                await using (resolver.ConfigureAwait(true))
                {
                    // Shard gating rejects unowned workspace.
                    _ = await resolver.RefreshWorkspaceAsync(unownedWorkspace, ct);
                    _ = mockServer.Requests.Should().BeEmpty();

                    using YouTubeSession publicSession = new()
                    {
                        ApiKey = "public-key",
                        CustomBaseUri = mockServer.BaseUri,
                        Token = YouTubeToken.Empty,
                    };

                    string[] videoIds = [.. Enumerable.Range(1, 55).Select(i => $"v{i}")];
                    IReadOnlyDictionary<string, Video> videos = await resolver.GetPublicVideosBatchedAsync(publicSession, videoIds, ct);
                    _ = videos.Should().HaveCount(55);
                    _ = mockServer.Requests.Count(static r => r.Path == "/videos").Should().Be(2);

                    string[] channelIds = [.. Enumerable.Range(1, 52).Select(i => $"UC{i}")];
                    IReadOnlyDictionary<string, YouTube.Api.Channels.Channel> channels = await resolver.GetPublicChannelsBatchedAsync(publicSession, channelIds, ct);
                    _ = channels.Should().HaveCount(52);
                    _ = mockServer.Requests.Count(static r => r.Path == "/channels").Should().Be(2);

                    await resolver.RegisterWorkspaceAsync(ownedWorkspace, ct);
                    await resolver.UnregisterWorkspaceAsync(ownedWorkspace, ct);
                }
            }
        }
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task PollingHostedServicePollsOnTickAndHonorsDisabledFlag()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        TaskCompletionSource<bool> polledTwice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StubPollingResolver stubResolver = new(polledTwice);

        using YouTubeBroadcastPollingHostedService disabledService = new(
            stubResolver,
            Options.Create(new YouTubePluginOptions { EnableBackgroundPolling = false }),
            timeProvider);
        await disabledService.StartAsync(ct);
        await disabledService.StopAsync(ct);
        _ = stubResolver.PollCount.Should().Be(0);

        using YouTubeBroadcastPollingHostedService enabledService = new(
            stubResolver,
            Options.Create(new YouTubePluginOptions { EnableBackgroundPolling = true, PollingTickInterval = TimeSpan.FromSeconds(5) }),
            timeProvider);
        await enabledService.StartAsync(ct);
        await Task.Delay(50, ct);
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        _ = await polledTwice.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await enabledService.StopAsync(ct);
        _ = stubResolver.PollCount.Should().BeGreaterThanOrEqualTo(2);
    }

    #endregion BatchedPublicAndShardRouting

    #region OwnershipChanged

    [Fact]
    [Trait("Member", "RegisterWorkspaceAsync")]
    public async Task OwnershipChangedDynamicLeaseAcquireAndReleaseSynchronizesResolverAndStopsListener()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 18, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        MutablePartitionLeaseCoordinator leaseCoordinator = new();
        BucketWorkspaceShardRouter shardRouter = new(leaseCoordinator, _ => 7);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            if (ctx.Request.Path == "/liveBroadcasts")
            {
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    items = new[]
                    {
                        new
                        {
                            id = "bc-dyn-1",
                            snippet = new
                            {
                                title = "Dynamic Lease Stream",
                                liveChatId = "chat-dyn-7",
                                actualStartTime = "2026-06-15T18:00:00Z",
                            },
                            status = new { lifeCycleStatus = "live" },
                        },
                    },
                })).ConfigureAwait(false);
                return;
            }

            await ctx.Response.WriteAsync("{\"items\":[]}").ConfigureAwait(false);
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);
            TaskCompletionSource<bool> startedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> cancelledTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

            YouTubeChatPlatform chatPlatform = new(
                sessionProvider,
                new YouTubeLiveChatEventNormalizer(),
                streamFactory: (_, _, token) => WaitUntilCancelledAsync(startedTcs, cancelledTcs, token),
                nodeTopology: new TestNodeTopology(NodeMode.Source),
                shardRouter: shardRouter,
                partitionLeaseCoordinator: leaseCoordinator);
            await using (chatPlatform.ConfigureAwait(true))
            {
                YouTubeBroadcastResolver resolver = new(
                    sessionProvider,
                    quotaService,
                    chatPlatform,
                    nodeTopology: new TestNodeTopology(NodeMode.Source),
                    shardRouter: shardRouter,
                    timeProvider: timeProvider,
                    partitionLeaseCoordinator: leaseCoordinator);
                _ = leaseCoordinator.SubscriberCount.Should().Be(2);

                await resolver.RegisterWorkspaceAsync(workspaceId, ct);
                _ = (await resolver.GetStateAsync(workspaceId, ct)).Should().BeNull("bucket 7 is initially unowned");
                await resolver.PollDueWorkspacesAsync(ct);
                _ = mockServer.Requests.Should().BeEmpty();

                leaseCoordinator.SetOwnedBuckets("source", [7]);
                YouTubeBroadcastState? acquiredState = await WaitForStateAsync(resolver, workspaceId, expectPresent: true, ct);
                _ = acquiredState.Should().NotBeNull();

                await resolver.PollDueWorkspacesAsync(ct);
                _ = await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = chatPlatform.IsListening(workspaceId).Should().BeTrue();

                leaseCoordinator.SetOwnedBuckets("source", []);
                _ = await cancelledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = (await WaitForStateAsync(resolver, workspaceId, expectPresent: false, ct)).Should().BeNull();
                _ = chatPlatform.IsListening(workspaceId).Should().BeFalse();

                await resolver.DisposeAsync();
                _ = leaseCoordinator.SubscriberCount.Should().Be(1);
            }

            _ = leaseCoordinator.SubscriberCount.Should().Be(0);
        }
    }

    #endregion OwnershipChanged

    #region Private Helpers

    /// <summary>
    /// Minimal <see cref="IYouTubeBroadcastResolver"/> stub tracking background polling ticks.
    /// </summary>
    private sealed class StubPollingResolver(TaskCompletionSource<bool> secondPollSignal) : IYouTubeBroadcastResolver
    {
        private int _pollCount;

        /// <summary>
        /// Gets the total number of <see cref="PollDueWorkspacesAsync"/> invocations.
        /// </summary>
        public int PollCount => Volatile.Read(ref this._pollCount);

        /// <inheritdoc/>
        public ValueTask RegisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UnregisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<YouTubeBroadcastState?> GetStateAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<YouTubeBroadcastState?>(null);

        /// <inheritdoc/>
        public ValueTask<YouTubeBroadcastState?> RefreshWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<YouTubeBroadcastState?>(null);

        /// <inheritdoc/>
        public ValueTask PollDueWorkspacesAsync(CancellationToken cancellationToken = default)
        {
            int count = Interlocked.Increment(ref this._pollCount);
            if (count == 2)
            {
                _ = secondPollSignal.TrySetResult(true);
                throw new InvalidOperationException("Simulated transient poll error");
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, Video>> GetPublicVideosBatchedAsync(YouTubeSession session, IEnumerable<string> videoIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, Video>>(new Dictionary<string, Video>(StringComparer.Ordinal));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, YouTube.Api.Channels.Channel>> GetPublicChannelsBatchedAsync(YouTubeSession session, IEnumerable<string> channelIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, YouTube.Api.Channels.Channel>>(new Dictionary<string, YouTube.Api.Channels.Channel>(StringComparer.Ordinal));
    }

    private static StubPlatformSessionCredentialProvider CreateCredentialProvider(Guid workspaceId, FakeTimeProvider timeProvider)
    {
        StubPlatformSessionCredentialProvider provider = new();
        provider.CredentialsByWorkspace[workspaceId] = new PlatformWorkspaceSessionCredentials(
            BroadcasterId: "UC-channel-1",
            BroadcasterLogin: "@streamer",
            ExtraSettings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ScopeWorkspaceId: workspaceId,
            ResolvedRole: TokenRole.Broadcaster,
            Payload: new PlatformTokenPayload(
                AccessToken: "yt-access-1",
                RefreshToken: "yt-refresh-1",
                ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(1),
                Scopes: ["https://www.googleapis.com/auth/youtube"],
                TokenType: "Bearer",
                ClientId: "yt-client-1"),
            ClientId: "yt-client-1",
            ClientSecret: "yt-secret-1");
        return provider;
    }

    private static async Task<YouTubeBroadcastState?> WaitForStateAsync(
        YouTubeBroadcastResolver resolver,
        Guid workspaceId,
        bool expectPresent,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        while (true)
        {
            YouTubeBroadcastState? state = await resolver.GetStateAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if ((state is not null) == expectPresent || DateTimeOffset.UtcNow >= deadline)
            {
                return state;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async IAsyncEnumerable<LiveChatMessageListResponse> WaitUntilCancelledAsync(
        TaskCompletionSource<bool> boundSignal,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (LiveChatMessageListResponse page in WaitUntilCancelledAsync(boundSignal, cancelledTcs: null, cancellationToken).ConfigureAwait(false))
        {
            yield return page;
        }
    }

    private static async IAsyncEnumerable<LiveChatMessageListResponse> WaitUntilCancelledAsync(
        TaskCompletionSource<bool> boundSignal,
        TaskCompletionSource<bool>? cancelledTcs,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _ = boundSignal.TrySetResult(true);
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = cancelledTcs?.TrySetResult(true);
        }

        yield break;
    }

    #endregion Private Helpers
}
