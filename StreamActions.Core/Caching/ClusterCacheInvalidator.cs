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

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Caching;

/// <summary>
/// Invalidates local <see cref="HybridCache"/> entries by tag and publishes <see cref="CacheTagInvalidatedEvent"/> notifications to peer cluster nodes.
/// </summary>
public sealed class ClusterCacheInvalidator : IClusterCacheInvalidator
{
    /// <summary>
    /// Local hybrid cache instance.
    /// </summary>
    private readonly HybridCache _cache;

    /// <summary>
    /// Event bus used to broadcast tag invalidations across nodes.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Active node topology providing the origin instance identifier.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Time provider used to stamp invalidation events.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClusterCacheInvalidator"/> class.
    /// </summary>
    /// <param name="cache">The local hybrid cache instance.</param>
    /// <param name="eventBus">The event bus used to broadcast tag invalidations.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
    public ClusterCacheInvalidator(
        HybridCache cache,
        IEventBus eventBus,
        INodeTopology nodeTopology,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(nodeTopology);

        this._cache = cache;
        this._eventBus = eventBus;
        this._nodeTopology = nodeTopology;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async ValueTask InvalidateTagAsync(string tag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);

        await this._cache.RemoveByTagAsync(tag, cancellationToken).ConfigureAwait(false);
        await this._eventBus.PublishAsync(
            new CacheTagInvalidatedEvent(
                tag,
                this._nodeTopology.InstanceId,
                this._timeProvider.GetUtcNow()),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask InvalidateTagsAsync(IEnumerable<string> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);

        HashSet<string> distinctTags = new(StringComparer.Ordinal);
        foreach (string tag in tags)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tag);
            if (distinctTags.Add(tag))
            {
                await this.InvalidateTagAsync(tag, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// Hosted service subscribing to <see cref="CacheTagInvalidatedEvent"/> notifications from peer nodes to evict local <see cref="HybridCache"/> tags.
/// </summary>
public sealed partial class ClusterCacheInvalidationHostedService : IHostedService, IDisposable
{
    /// <summary>
    /// Local hybrid cache instance.
    /// </summary>
    private readonly HybridCache _cache;

    /// <summary>
    /// Event bus delivering cross-node cache invalidation events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Active node topology used to suppress self-origin invalidation loops.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Logger for remote cache invalidation diagnostics.
    /// </summary>
    private readonly ILogger<ClusterCacheInvalidationHostedService> _logger;

    /// <summary>
    /// Active <see cref="CacheTagInvalidatedEvent"/> subscription token.
    /// </summary>
    private IDisposable? _subscription;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClusterCacheInvalidationHostedService"/> class.
    /// </summary>
    /// <param name="cache">The local hybrid cache instance.</param>
    /// <param name="eventBus">The event bus delivering cache invalidation notifications.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="logger">Optional logger instance.</param>
    public ClusterCacheInvalidationHostedService(
        HybridCache cache,
        IEventBus eventBus,
        INodeTopology nodeTopology,
        ILogger<ClusterCacheInvalidationHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(nodeTopology);

        this._cache = cache;
        this._eventBus = eventBus;
        this._nodeTopology = nodeTopology;
        this._logger = logger ?? NullLogger<ClusterCacheInvalidationHostedService>.Instance;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        this._subscription ??= this._eventBus.Subscribe<CacheTagInvalidatedEvent>(this.OnCacheTagInvalidatedAsync);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref this._subscription, null)?.Dispose();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._subscription?.Dispose();
        this._subscription = null;
    }

    /// <summary>
    /// Handles remote <see cref="CacheTagInvalidatedEvent"/> notifications while ignoring events originated by this node.
    /// </summary>
    /// <param name="evt">The invalidation event payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the local cache eviction.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Cache invalidation failures from peer events are logged without crashing the event bus dispatch loop.")]
    private async ValueTask OnCacheTagInvalidatedAsync(CacheTagInvalidatedEvent evt, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(evt.Tag)
            || string.Equals(evt.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await this._cache.RemoveByTagAsync(evt.Tag, cancellationToken).ConfigureAwait(false);
            LogRemoteCacheTagInvalidated(this._logger, evt.Tag, evt.OriginInstanceId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogRemoteCacheInvalidationError(this._logger, evt.Tag, evt.OriginInstanceId, ex);
        }
    }

    /// <summary>
    /// Logs successful eviction of a cache tag originated on a peer node.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="tag">The evicted cache tag.</param>
    /// <param name="originInstanceId">The peer instance identifier.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Evicted local cache tag {Tag} invalidated by peer node {OriginInstanceId}.")]
    private static partial void LogRemoteCacheTagInvalidated(ILogger logger, string tag, string originInstanceId);

    /// <summary>
    /// Logs a failure while evicting a cache tag originated on a peer node.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="tag">The cache tag.</param>
    /// <param name="originInstanceId">The peer instance identifier.</param>
    /// <param name="exception">The exception encountered during eviction.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to evict local cache tag {Tag} invalidated by peer node {OriginInstanceId}.")]
    private static partial void LogRemoteCacheInvalidationError(ILogger logger, string tag, string originInstanceId, Exception exception);
}
