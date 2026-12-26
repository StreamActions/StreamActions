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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Caching;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using Xunit;

namespace StreamActions.Core.Tests.Caching;

/// <summary>
/// Tests for <see cref="ClusterCacheInvalidator"/> and <see cref="ClusterCacheInvalidationHostedService"/>.
/// </summary>
public sealed class ClusterCacheInvalidatorTests
{
    #region InvalidateTagAsync

    [Fact]
    [Trait("Member", "InvalidateTagAsync")]
    public async Task InvalidateTagAsyncEvictsLocalCacheAndBroadcastsOriginStampedEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache localCache = provider.GetRequiredService<HybridCache>();

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions { InstanceId = "web-pod-1", Mode = NodeMode.Web });
        DateTimeOffset now = new(2026, 12, 25, 4, 40, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);

        ClusterCacheInvalidator invalidator = new(localCache, bus, topology, timeProvider);

        int factoryCalls = 0;
        string v1 = await localCache.GetOrCreateAsync(
            "k1",
            _ =>
            {
                factoryCalls++;
                return ValueTask.FromResult("initial");
            },
            tags: ["ws:1:perms"],
            cancellationToken: ct);
        _ = v1.Should().Be("initial");

        TaskCompletionSource<CacheTagInvalidatedEvent> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = bus.Subscribe<CacheTagInvalidatedEvent>((evt, cancellationToken) =>
        {
            _ = received.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        await invalidator.InvalidateTagAsync("ws:1:perms", ct);

        CacheTagInvalidatedEvent broadcast = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = broadcast.Tag.Should().Be("ws:1:perms");
        _ = broadcast.OriginInstanceId.Should().Be("web-pod-1");
        _ = broadcast.InvalidatedAtUtc.Should().Be(now);

        string v2 = await localCache.GetOrCreateAsync(
            "k1",
            _ =>
            {
                factoryCalls++;
                return ValueTask.FromResult("reloaded");
            },
            tags: ["ws:1:perms"],
            cancellationToken: ct);
        _ = v2.Should().Be("reloaded");
        _ = factoryCalls.Should().Be(2);
    }

    [Fact]
    [Trait("Member", "InvalidateTagsAsync")]
    public async Task InvalidateTagsAsyncDeduplicatesTagsAndPublishesEachDistinctTag()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache localCache = provider.GetRequiredService<HybridCache>();

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions { InstanceId = "sink-0", Mode = NodeMode.Sink });
        ClusterCacheInvalidator invalidator = new(localCache, bus, topology);

        List<string> publishedTags = [];
        TaskCompletionSource allReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = bus.Subscribe<CacheTagInvalidatedEvent>((evt, cancellationToken) =>
        {
            publishedTags.Add(evt.Tag);
            if (publishedTags.Count == 2)
            {
                _ = allReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        await invalidator.InvalidateTagsAsync(["tag-a", "tag-b", "tag-a"], ct);
        await allReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = publishedTags.Should().Equal("tag-a", "tag-b");
    }

    #endregion

    #region ClusterCacheInvalidationHostedService

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task HostedServiceEvictsPeerInvalidationsAndSuppressesSelfOriginEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache peerCache = provider.GetRequiredService<HybridCache>();

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology peerTopology = new(new NodeBootstrapOptions { InstanceId = "web-pod-2", Mode = NodeMode.Web });
        using ClusterCacheInvalidationHostedService hostedService = new(peerCache, bus, peerTopology);
        await hostedService.StartAsync(ct);

        try
        {
            int factoryCalls = 0;
            _ = await peerCache.GetOrCreateAsync(
                "item",
                _ =>
                {
                    factoryCalls++;
                    return ValueTask.FromResult("cached-1");
                },
                tags: ["tag:shared"],
                cancellationToken: ct);

            // Self-origin event must NOT evict peerCache.
            TaskCompletionSource selfSeen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (IDisposable observer = bus.Subscribe<CacheTagInvalidatedEvent>((evt, cancellationToken) =>
            {
                if (evt.OriginInstanceId == "web-pod-2")
                {
                    _ = selfSeen.TrySetResult();
                }

                return ValueTask.CompletedTask;
            }))
            {
                await bus.PublishAsync(new CacheTagInvalidatedEvent("tag:shared", "web-pod-2", DateTimeOffset.UtcNow), ct);
                await selfSeen.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }

            string stillCached = await peerCache.GetOrCreateAsync(
                "item",
                _ =>
                {
                    factoryCalls++;
                    return ValueTask.FromResult("unexpected-reload");
                },
                tags: ["tag:shared"],
                cancellationToken: ct);
            _ = stillCached.Should().Be("cached-1");
            _ = factoryCalls.Should().Be(1);

            // Remote-origin event MUST evict peerCache.
            await bus.PublishAsync(new CacheTagInvalidatedEvent("tag:shared", "sink-pod-1", DateTimeOffset.UtcNow), ct);

            string reloaded = "cached-1";
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                reloaded = await peerCache.GetOrCreateAsync(
                    "item",
                    _ =>
                    {
                        factoryCalls++;
                        return ValueTask.FromResult("cached-2");
                    },
                    tags: ["tag:shared"],
                    cancellationToken: ct);

                if (reloaded == "cached-2")
                {
                    break;
                }

                await Task.Delay(25, ct);
            }

            _ = reloaded.Should().Be("cached-2");
        }
        finally
        {
            await hostedService.StopAsync(ct);
        }
    }

    #endregion
}
