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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.Models;
using System.Collections.Concurrent;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Represents a bounded cached Discord message snapshot retained for edit/delete audit logging.
/// </summary>
/// <param name="MessageId">The Discord message snowflake ID.</param>
/// <param name="ChannelId">The Discord channel snowflake ID.</param>
/// <param name="GuildId">The Discord guild snowflake ID.</param>
/// <param name="AuthorId">The message author's user snowflake ID.</param>
/// <param name="AuthorName">The message author's display name or username.</param>
/// <param name="Content">The message text content.</param>
/// <param name="CachedAtUtc">The UTC timestamp when the message was cached.</param>
/// <param name="ExpiresAtUtc">The UTC expiration timestamp derived from workspace quota TTL.</param>
public sealed record CachedDiscordMessage(
    string MessageId,
    string ChannelId,
    string GuildId,
    string? AuthorId,
    string? AuthorName,
    string Content,
    DateTimeOffset CachedAtUtc,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// Provides a feature-gated, quota-bounded, TTL-enforced in-memory Discord message cache per workspace.
/// </summary>
public sealed class DiscordMessageCacheService
{
    #region Private Constants

    /// <summary>
    /// System actor used when evaluating workspace-level Tier 1 feature gates.
    /// </summary>
    private static readonly PlatformUserIdentity _workspaceSystemActor = new(
        "core",
        "workspace-feature-check",
        "workspace-feature-check",
        PlatformUserDesignations.Broadcaster);

    #endregion Private Constants

    #region Private Classes

    /// <summary>
    /// Thread-safe FIFO/TTL-bounded per-workspace message cache partition.
    /// </summary>
    private sealed class WorkspaceCachePartition
    {
        /// <summary>
        /// Synchronization lock protecting this workspace's cache partition.
        /// </summary>
        public Lock SyncLock { get; } = new();

        /// <summary>
        /// Cached messages indexed by message snowflake ID.
        /// </summary>
        public Dictionary<string, CachedDiscordMessage> Messages { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Insertion-order queue used for O(1) eviction when capacity is exceeded.
        /// </summary>
        public Queue<string> Order { get; } = new();
    }

    #endregion Private Classes

    #region Private Fields

    /// <summary>
    /// Optional service scope factory for resolving scoped <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct permission service override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Time provider driving TTL expiration.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Per-workspace bounded cache partitions.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceCachePartition> _partitions = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordMessageCacheService"/> class for dependency injection.
    /// </summary>
    /// <param name="scopeFactory">The DI scope factory used to resolve scoped <see cref="IPermissionService"/>.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> override.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordMessageCacheService(
        IServiceScopeFactory scopeFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordMessageCacheService"/> class with an explicit <see cref="IPermissionService"/>.
    /// </summary>
    /// <param name="permissionService">The permission service used for feature gating and quota lookup.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> override.</param>
    internal DiscordMessageCacheService(
        IPermissionService permissionService,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(permissionService);

        this._permissionService = permissionService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <summary>
    /// Caches <paramref name="message"/> if <see cref="BuiltInPermissionKeys.FeatureDiscordMessageCache"/> is allowed
    /// and the channel is not excluded, enforcing workspace capacity and TTL limits.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="message">The Discord message to cache.</param>
    /// <param name="excludedChannelIds">Optional excluded channel snowflake IDs.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the message was cached; otherwise, <see langword="false"/>.</returns>
    public async ValueTask<bool> CacheMessageAsync(
        Guid workspaceId,
        DiscordMessage message,
        IReadOnlyCollection<string>? excludedChannelIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (workspaceId == Guid.Empty
            || string.IsNullOrWhiteSpace(message.Id)
            || string.IsNullOrWhiteSpace(message.ChannelId))
        {
            return false;
        }

        if (excludedChannelIds is not null
            && excludedChannelIds.Contains(message.ChannelId, StringComparer.Ordinal))
        {
            return false;
        }

        bool allowed;
        WorkspaceResourceQuotas quotas;
        AsyncServiceScope? scope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IPermissionService? permissionService = this._permissionService
                ?? scope?.ServiceProvider.GetService<IPermissionService>();
            if (permissionService is null)
            {
                return false;
            }

            allowed = await permissionService
                .IsAllowedAsync(workspaceId, _workspaceSystemActor, BuiltInPermissionKeys.FeatureDiscordMessageCache, cancellationToken)
                .ConfigureAwait(false);

            if (!allowed)
            {
                return false;
            }

            quotas = await permissionService
                .GetEffectiveResourceQuotasAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        int maxMessages = quotas.EffectiveMaxDiscordCachedMessages;
        int ttlSeconds = quotas.EffectiveDiscordMessageCacheTtlSeconds;

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        CachedDiscordMessage entry = new(
            MessageId: message.Id,
            ChannelId: message.ChannelId,
            GuildId: message.GuildId ?? string.Empty,
            AuthorId: message.Author?.Id,
            AuthorName: message.Author?.GlobalName ?? message.Author?.Username,
            Content: message.Content ?? string.Empty,
            CachedAtUtc: now,
            ExpiresAtUtc: now.AddSeconds(ttlSeconds));

        WorkspaceCachePartition partition = this._partitions.GetOrAdd(workspaceId, static _ => new WorkspaceCachePartition());
        lock (partition.SyncLock)
        {
            PruneExpiredUnsafe(partition, now);

            if (!partition.Messages.ContainsKey(entry.MessageId))
            {
                partition.Order.Enqueue(entry.MessageId);
            }

            partition.Messages[entry.MessageId] = entry;

            while (partition.Messages.Count > maxMessages && partition.Order.Count > 0)
            {
                string oldestId = partition.Order.Dequeue();
                _ = partition.Messages.Remove(oldestId);
            }
        }

        return true;
    }

    /// <summary>
    /// Updates the cached content for an edited message and returns the previous cached snapshot, if available and unexpired.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="updatedMessage">The updated message payload.</param>
    /// <param name="excludedChannelIds">Optional excluded channel snowflake IDs.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The previous <see cref="CachedDiscordMessage"/> before the edit, or <see langword="null"/> if not cached.</returns>
    public async ValueTask<CachedDiscordMessage?> UpdateAndGetPreviousAsync(
        Guid workspaceId,
        DiscordMessage updatedMessage,
        IReadOnlyCollection<string>? excludedChannelIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedMessage);

        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(updatedMessage.Id))
        {
            return null;
        }

        CachedDiscordMessage? previous = this.TryGetMessage(workspaceId, updatedMessage.Id);
        _ = await this.CacheMessageAsync(workspaceId, updatedMessage, excludedChannelIds, cancellationToken).ConfigureAwait(false);
        return previous;
    }

    /// <summary>
    /// Retrieves an unexpired cached message without removing it.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="messageId">The message snowflake ID.</param>
    /// <returns>The cached message if present and unexpired; otherwise, <see langword="null"/>.</returns>
    public CachedDiscordMessage? TryGetMessage(Guid workspaceId, string messageId)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(messageId))
        {
            return null;
        }

        if (!this._partitions.TryGetValue(workspaceId, out WorkspaceCachePartition? partition))
        {
            return null;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (partition.SyncLock)
        {
            PruneExpiredUnsafe(partition, now);
            return partition.Messages.TryGetValue(messageId.Trim(), out CachedDiscordMessage? entry) && entry.ExpiresAtUtc > now
                ? entry
                : null;
        }
    }

    /// <summary>
    /// Retrieves and removes an unexpired cached message (used when handling <c>MESSAGE_DELETE</c>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="messageId">The deleted message snowflake ID.</param>
    /// <returns>The cached message if present and unexpired; otherwise, <see langword="null"/>.</returns>
    public CachedDiscordMessage? TryTakeMessage(Guid workspaceId, string messageId)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(messageId))
        {
            return null;
        }

        if (!this._partitions.TryGetValue(workspaceId, out WorkspaceCachePartition? partition))
        {
            return null;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (partition.SyncLock)
        {
            PruneExpiredUnsafe(partition, now);
            return !partition.Messages.Remove(messageId.Trim(), out CachedDiscordMessage? entry) ? null : entry.ExpiresAtUtc > now ? entry : null;
        }
    }

    /// <summary>
    /// Gets the current count of unexpired cached messages for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The active cached message count.</returns>
    public int GetCachedCount(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty || !this._partitions.TryGetValue(workspaceId, out WorkspaceCachePartition? partition))
        {
            return 0;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (partition.SyncLock)
        {
            PruneExpiredUnsafe(partition, now);
            return partition.Messages.Count;
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Removes expired entries from the front of the partition queue and dictionary while holding <see cref="WorkspaceCachePartition.SyncLock"/>.
    /// </summary>
    /// <param name="partition">The workspace cache partition.</param>
    /// <param name="now">The current UTC timestamp.</param>
    private static void PruneExpiredUnsafe(WorkspaceCachePartition partition, DateTimeOffset now)
    {
        List<string> expiredKeys = [];
        foreach ((string id, CachedDiscordMessage item) in partition.Messages)
        {
            if (item.ExpiresAtUtc <= now)
            {
                expiredKeys.Add(id);
            }
        }

        foreach (string key in expiredKeys)
        {
            _ = partition.Messages.Remove(key);
        }

        while (partition.Order.Count > 0 && !partition.Messages.ContainsKey(partition.Order.Peek()))
        {
            _ = partition.Order.Dequeue();
        }
    }

    #endregion Private Methods
}
