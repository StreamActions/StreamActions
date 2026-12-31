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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Chat;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.Api.Moderation;
using StreamActions.Twitch.Api.Moderation.Objects;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.EventSub;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using TwitchChannelChatMessage = StreamActions.Twitch.EventSub.Channel.Chat.Message;
using TwitchSuspiciousUserMessage = StreamActions.Twitch.EventSub.Channel.SuspiciousUser.MessageEvent;

namespace StreamActions.Twitch.UI.Platforms;

/// <summary>
/// Implements <see cref="IChatPlatform"/> for Twitch chat delivery and native Helix moderation operations.
/// </summary>
public sealed partial class TwitchChatPlatform : IChatPlatform, IDisposable
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    /// <summary>
    /// Human-readable display name for Twitch.
    /// </summary>
    private const string _twitchDisplayName = "Twitch";

    /// <summary>
    /// Maximum character length allowed by Twitch Helix moderation reason fields and chat messages.
    /// </summary>
    private const int _maxReasonLength = 500;

    /// <summary>
    /// Fallback warning reason used when a caller supplies an empty or whitespace warning reason.
    /// </summary>
    private const string _defaultWarningReason = "Moderation warning";

    /// <summary>
    /// Minimum inclusive Twitch Helix timeout duration in seconds.
    /// </summary>
    private const long _minTimeoutSeconds = 1L;

    /// <summary>
    /// Maximum inclusive Twitch Helix timeout duration in seconds (14 days).
    /// </summary>
    private const long _maxTimeoutSeconds = 1_209_600L;

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional service scope factory used to resolve scoped <see cref="ITwitchWorkspaceSessionProvider"/> instances safely from a singleton.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="ITwitchWorkspaceSessionProvider"/> used primarily in unit tests.
    /// </summary>
    private readonly ITwitchWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Logger for platform delivery and moderation fallback diagnostics.
    /// </summary>
    private readonly ILogger<TwitchChatPlatform> _logger;

    /// <summary>
    /// Optional node topology governing whether platform source connections are enabled on this node.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router governing per-workspace ownership on source shards.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Optional explicit <see cref="EventSubConnectionPool"/> used primarily in unit tests.
    /// </summary>
    private readonly EventSubConnectionPool? _eventSubPool;

    /// <summary>
    /// Optional partition lease coordinator emitting <c>source</c> ownership rebalance transitions.
    /// </summary>
    private readonly IPartitionLeaseCoordinator? _partitionLeaseCoordinator;

    /// <summary>
    /// Tracks workspaces currently connected via EventSub subscriptions to keep <see cref="ConnectWorkspaceAsync"/> idempotent.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _connectedWorkspaces = new();

    /// <summary>
    /// Tracks all workspaces requested via <see cref="ConnectWorkspaceAsync"/> so dynamic rebalances can connect newly acquired workspaces.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _knownWorkspaces = new();

    /// <summary>
    /// Disposal guard flag (<c>0</c> = active, <c>1</c> = disposed).
    /// </summary>
    private int _disposed;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchChatPlatform"/> class using <see cref="IServiceScopeFactory"/> to resolve workspace sessions.
    /// </summary>
    /// <param name="scopeFactory">The service scope factory used to create per-operation scopes for <see cref="ITwitchWorkspaceSessionProvider"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="nodeTopology">Optional node topology for source/shard gating.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    /// <param name="partitionLeaseCoordinator">Optional partition lease coordinator for dynamic rebalance transitions.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchChatPlatform(
        IServiceScopeFactory scopeFactory,
        ILogger<TwitchChatPlatform>? logger = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._scopeFactory = scopeFactory;
        this._logger = logger ?? NullLogger<TwitchChatPlatform>.Instance;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;

        this._partitionLeaseCoordinator?.OwnershipChanged += this.OnPartitionOwnershipChanged;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchChatPlatform"/> class with an explicit <see cref="ITwitchWorkspaceSessionProvider"/> for unit testing.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="nodeTopology">Optional node topology for source/shard gating.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    /// <param name="eventSubPool">Optional explicit EventSub connection pool for unit testing.</param>
    /// <param name="partitionLeaseCoordinator">Optional partition lease coordinator for dynamic rebalance transitions.</param>
    internal TwitchChatPlatform(
        ITwitchWorkspaceSessionProvider sessionProvider,
        ILogger<TwitchChatPlatform>? logger = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        EventSubConnectionPool? eventSubPool = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._sessionProvider = sessionProvider;
        this._logger = logger ?? NullLogger<TwitchChatPlatform>.Instance;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._eventSubPool = eventSubPool;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;

        this._partitionLeaseCoordinator?.OwnershipChanged += this.OnPartitionOwnershipChanged;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _twitchPlatformId;

    /// <inheritdoc/>
    public string DisplayName => _twitchDisplayName;

    /// <inheritdoc/>
    public PlatformCapabilities Capabilities =>
        PlatformCapabilities.PrimaryWorkspace
        | PlatformCapabilities.WorkspaceAddon
        | PlatformCapabilities.Chat
        | PlatformCapabilities.Loyalty
        | PlatformCapabilities.EventSub
        | PlatformCapabilities.Moderation
        | PlatformCapabilities.Streaming
        | PlatformCapabilities.PlatformManagedSharding
        | PlatformCapabilities.DynamicPlatformShardScaling
        | PlatformCapabilities.WebhookTransport;

    /// <inheritdoc/>
    public int MaxMessageLength => _maxReasonLength;

    /// <inheritdoc/>
    public bool SupportsNativeWarnings => true;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId != Guid.Empty)
        {
            this._knownWorkspaces[workspaceId] = 0;
        }

        if (!this.ShouldConnectWorkspace(workspaceId))
        {
            LogWorkspaceSkippedForTopology(
                this._logger,
                workspaceId,
                this._nodeTopology?.Mode ?? NodeMode.AllInOne);
            return;
        }

        EventSubConnectionPool? pool = this.ResolveEventSubPool();
        if (pool is null)
        {
            return;
        }

        if (!this._connectedWorkspaces.TryAdd(workspaceId, 0))
        {
            return;
        }

        try
        {
            AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            await using (acquired.ConfigureAwait(false))
            {
                if (acquired.Lease is not { } lease
                    || string.IsNullOrWhiteSpace(lease.BroadcasterId)
                    || lease.TwitchSession.Token is not { Type: TwitchToken.TokenType.User } token
                    || string.IsNullOrWhiteSpace(token.OAuth))
                {
                    _ = this._connectedWorkspaces.TryRemove(workspaceId, out _);
                    LogMissingSession(this._logger, workspaceId, nameof(ConnectWorkspaceAsync));
                    return;
                }

                string broadcasterId = lease.BroadcasterId.Trim();
                string channelLogin = !string.IsNullOrWhiteSpace(lease.BroadcasterLogin)
                    ? lease.BroadcasterLogin
                    : broadcasterId;
                string userId = !string.IsNullOrWhiteSpace(token.UserId)
                    ? token.UserId.Trim()
                    : broadcasterId;

                if (token.Scopes is null || ContainsScope(token.Scopes, Scope.UserReadChat))
                {
                    EventSubSubscriptionRequest chatRequest = new(
                        workspaceId,
                        PlatformEventOrigin.Primary,
                        broadcasterId,
                        channelLogin,
                        lease.TwitchSession,
                        TwitchChannelChatMessage.Type,
                        TwitchChannelChatMessage.Version,
                        new BroadcasterAndUserIdCondition
                        {
                            BroadcasterUserId = broadcasterId,
                            UserId = userId,
                        });
                    _ = await pool.SubscribeAsync(chatRequest, cancellationToken).ConfigureAwait(false);
                }

                if (token.Scopes is not null && ContainsScope(token.Scopes, Scope.ModeratorReadSuspiciousUsers))
                {
                    EventSubSubscriptionRequest suspiciousRequest = new(
                        workspaceId,
                        PlatformEventOrigin.Primary,
                        broadcasterId,
                        channelLogin,
                        lease.TwitchSession,
                        TwitchSuspiciousUserMessage.Type,
                        TwitchSuspiciousUserMessage.Version,
                        new BroadcasterAndModeratorUserIdCondition
                        {
                            BroadcasterUserId = broadcasterId,
                            ModeratorUserId = userId,
                        });
                    _ = await pool.SubscribeAsync(suspiciousRequest, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            _ = this._connectedWorkspaces.TryRemove(workspaceId, out _);
            throw;
        }
    }

    /// <summary>
    /// Determines whether the current node should connect to Twitch chat sources for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns><see langword="true"/> if this node runs platform sources and owns <paramref name="workspaceId"/>; otherwise, <see langword="false"/>.</returns>
    internal bool ShouldConnectWorkspace(Guid workspaceId) =>
        workspaceId != Guid.Empty
        && (this._nodeTopology is null
            || (this._nodeTopology.RunsPlatformSources
                && (this._nodeTopology.Mode != NodeMode.Source
                    || this._shardRouter is null
                    || this._shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))));

    /// <summary>
    /// Disconnects released workspaces and connects newly acquired workspaces when <c>source</c> partition ownership changes.
    /// </summary>
    /// <param name="args">The partition ownership change event arguments.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous rebalance operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Rebalance transitions must isolate per-workspace failures so remaining workspaces still update.")]
    internal async Task HandlePartitionOwnershipChangedAsync(
        PartitionOwnershipChangedEventArgs args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (!string.Equals(args.Role, "source", StringComparison.OrdinalIgnoreCase)
            || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        foreach (Guid workspaceId in this._connectedWorkspaces.Keys.ToList())
        {
            bool released = !this.ShouldConnectWorkspace(workspaceId)
                || (this._shardRouter is not null
                    && args.ReleasedBuckets.Contains(this._shardRouter.GetShardForWorkspace(workspaceId)));
            if (released)
            {
                try
                {
                    await this.DisconnectWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Continue disconnecting remaining released workspaces.
                }
            }
        }

        foreach (Guid workspaceId in this._knownWorkspaces.Keys.ToList())
        {
            if (this._connectedWorkspaces.ContainsKey(workspaceId))
            {
                continue;
            }

            bool acquired = this.ShouldConnectWorkspace(workspaceId)
                && (this._shardRouter is null
                    || args.AcquiredBuckets.Contains(this._shardRouter.GetShardForWorkspace(workspaceId)));
            if (acquired)
            {
                try
                {
                    await this.ConnectWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Continue connecting remaining acquired workspaces.
                }
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._partitionLeaseCoordinator?.OwnershipChanged -= this.OnPartitionOwnershipChanged;
    }

    /// <inheritdoc/>
    public async ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        _ = this._connectedWorkspaces.TryRemove(workspaceId, out _);
        if (this.ResolveEventSubPool() is { } pool)
        {
            await pool.DisconnectWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask SendMessageAsync(
        Guid workspaceId,
        string channelId,
        string message,
        string? replyToMessageId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(SendMessageAsync));
                return;
            }

            string broadcasterId = ResolveChannelOrBroadcasterId(channelId, lease);
            string senderId = !string.IsNullOrWhiteSpace(lease.BroadcasterId)
                ? lease.BroadcasterId
                : lease.TwitchSession.Token?.UserId ?? string.Empty;

            if (string.IsNullOrWhiteSpace(broadcasterId) || string.IsNullOrWhiteSpace(senderId))
            {
                LogMissingSession(this._logger, workspaceId, nameof(SendMessageAsync));
                return;
            }

            string? normalizedReplyId = string.IsNullOrWhiteSpace(replyToMessageId) ? null : replyToMessageId.Trim();

            ResponseData<SendChat>? response = await SendChat.SendChatMessage(
                lease.TwitchSession,
                new SendChatParameters
                {
                    BroadcasterId = broadcasterId,
                    SenderId = senderId,
                    Message = message,
                    ReplyParentMessageId = normalizedReplyId,
                }).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogHelixFailure(this._logger, workspaceId, nameof(SendMessageAsync), response?.Status);
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Native warning failures must degrade gracefully to false so callers can fall back to sending a chat warning message.")]
    public async ValueTask<bool> WarnUserAsync(
        Guid workspaceId,
        string channelId,
        string platformUserId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (!this.TryGetModerationTarget(acquired, channelId, workspaceId, nameof(WarnUserAsync), out TwitchWorkspaceSessionLease? lease, out string broadcasterId, out string moderatorId))
            {
                return false;
            }

            string clampedReason = ClampReason(reason, _defaultWarningReason)!;

            try
            {
                ResponseData<Warning>? response = await Warning.WarnChatUser(
                    lease.TwitchSession,
                    broadcasterId,
                    moderatorId,
                    new WarnChatUserParameters
                    {
                        Data = new WarnChatUserData
                        {
                            UserId = platformUserId.Trim(),
                            Reason = clampedReason,
                        },
                    }).ConfigureAwait(false);

                if (response is not null && response.IsSuccessStatusCode)
                {
                    return true;
                }

                LogHelixFailure(this._logger, workspaceId, nameof(WarnUserAsync), response?.Status);
                return false;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                LogWarnFallbackException(this._logger, workspaceId, ex);
                return false;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DeleteMessageAsync(
        Guid workspaceId,
        string channelId,
        string messageId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (!this.TryGetModerationTarget(acquired, channelId, workspaceId, nameof(DeleteMessageAsync), out TwitchWorkspaceSessionLease? lease, out string broadcasterId, out string moderatorId))
            {
                return;
            }

            JsonApiResponse? response = await ChatMessage.DeleteChatMessages(
                lease.TwitchSession,
                broadcasterId,
                moderatorId,
                messageId.Trim()).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogHelixFailure(this._logger, workspaceId, nameof(DeleteMessageAsync), response?.Status);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask TimeoutUserAsync(
        Guid workspaceId,
        string channelId,
        string platformUserId,
        TimeSpan duration,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (!this.TryGetModerationTarget(acquired, channelId, workspaceId, nameof(TimeoutUserAsync), out TwitchWorkspaceSessionLease? lease, out string broadcasterId, out string moderatorId))
            {
                return;
            }

            long durationSeconds = ClampTimeoutSeconds(duration);
            string? clampedReason = ClampReason(reason, fallback: null);

            ResponseData<Ban>? response = await Ban.BanUser(
                lease.TwitchSession,
                broadcasterId,
                moderatorId,
                new BanUserParameters
                {
                    Data = new BanUserData
                    {
                        UserId = platformUserId.Trim(),
                        DurationSeconds = durationSeconds,
                        Reason = clampedReason,
                    },
                }).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogHelixFailure(this._logger, workspaceId, nameof(TimeoutUserAsync), response?.Status);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask BanUserAsync(
        Guid workspaceId,
        string channelId,
        string platformUserId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (!this.TryGetModerationTarget(acquired, channelId, workspaceId, nameof(BanUserAsync), out TwitchWorkspaceSessionLease? lease, out string broadcasterId, out string moderatorId))
            {
                return;
            }

            string? clampedReason = ClampReason(reason, fallback: null);

            ResponseData<Ban>? response = await Ban.BanUser(
                lease.TwitchSession,
                broadcasterId,
                moderatorId,
                new BanUserParameters
                {
                    Data = new BanUserData
                    {
                        UserId = platformUserId.Trim(),
                        DurationSeconds = null,
                        Reason = clampedReason,
                    },
                }).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogHelixFailure(this._logger, workspaceId, nameof(BanUserAsync), response?.Status);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask SetShieldModeAsync(
        Guid workspaceId,
        string channelId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (!this.TryGetModerationTarget(acquired, channelId, workspaceId, nameof(SetShieldModeAsync), out TwitchWorkspaceSessionLease? lease, out string broadcasterId, out string moderatorId))
            {
                return;
            }

            ResponseData<ShieldMode>? response = await ShieldMode.UpdateShieldModeStatus(
                lease.TwitchSession,
                broadcasterId,
                moderatorId,
                new ShieldModeUpdateParameters
                {
                    IsActive = isActive,
                }).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogHelixFailure(this._logger, workspaceId, nameof(SetShieldModeAsync), response?.Status);
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Handles dynamic partition lease ownership changes for the <c>source</c> role on a background task.
    /// </summary>
    /// <param name="sender">The partition lease coordinator.</param>
    /// <param name="args">The ownership change event arguments.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event handler background tasks must isolate disposal and transient rebalance failures.")]
    private void OnPartitionOwnershipChanged(object? sender, PartitionOwnershipChangedEventArgs args)
    {
        if (!string.Equals(args.Role, "source", StringComparison.OrdinalIgnoreCase)
            || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await this.HandlePartitionOwnershipChangedAsync(args, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ignored during shutdown or transient rebalance failures.
            }
        });
    }

    /// <summary>
    /// Acquires a workspace session lease and optional DI service scope that are disposed together.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AcquiredSession"/> holding the lease and owning scope, if any.</returns>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            TwitchWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return new AcquiredSession(scope: null, directLease);
        }

        if (this._scopeFactory is null)
        {
            return default;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        try
        {
            ITwitchWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<ITwitchWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            TwitchWorkspaceSessionLease? lease = await provider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (lease is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Extracts the lease, target broadcaster ID, and moderator ID for moderation endpoints.
    /// </summary>
    /// <param name="acquired">The acquired session container.</param>
    /// <param name="channelId">The caller-supplied channel identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="operation">The calling operation name for logging.</param>
    /// <param name="lease">Receives the resolved session lease when available.</param>
    /// <param name="broadcasterId">Receives the target broadcaster ID.</param>
    /// <param name="moderatorId">Receives the moderator ID from the workspace lease.</param>
    /// <returns><see langword="true"/> if a valid lease and both IDs are available; otherwise, <see langword="false"/>.</returns>
    private bool TryGetModerationTarget(
        AcquiredSession acquired,
        string channelId,
        Guid workspaceId,
        string operation,
        [NotNullWhen(true)] out TwitchWorkspaceSessionLease? lease,
        out string broadcasterId,
        out string moderatorId)
    {
        if (acquired.Lease is not { } resolvedLease)
        {
            LogMissingSession(this._logger, workspaceId, operation);
            lease = null;
            broadcasterId = string.Empty;
            moderatorId = string.Empty;
            return false;
        }

        broadcasterId = ResolveChannelOrBroadcasterId(channelId, resolvedLease);
        moderatorId = resolvedLease.BroadcasterId;

        if (string.IsNullOrWhiteSpace(broadcasterId) || string.IsNullOrWhiteSpace(moderatorId))
        {
            LogMissingSession(this._logger, workspaceId, operation);
            lease = null;
            return false;
        }

        lease = resolvedLease;
        return true;
    }

    /// <summary>
    /// Resolves <see cref="EventSubConnectionPool"/> from the explicit test instance or root DI scope.
    /// </summary>
    /// <returns>The resolved <see cref="EventSubConnectionPool"/>, or <see langword="null"/> if unavailable.</returns>
    private EventSubConnectionPool? ResolveEventSubPool()
    {
        if (this._eventSubPool is not null)
        {
            return this._eventSubPool;
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        using IServiceScope scope = this._scopeFactory.CreateScope();
        return scope.ServiceProvider.GetService<EventSubConnectionPool>();
    }

    /// <summary>
    /// Checks whether <paramref name="scopes"/> contains <paramref name="target"/> using ordinal case-insensitive scope-name matching.
    /// </summary>
    /// <param name="scopes">The granted token scopes.</param>
    /// <param name="target">The required Twitch OAuth scope.</param>
    /// <returns><see langword="true"/> if <paramref name="target"/> is present; otherwise, <see langword="false"/>.</returns>
    private static bool ContainsScope(IReadOnlyList<Scope> scopes, Scope target)
    {
        foreach (Scope scope in scopes)
        {
            if (scope == target || string.Equals(scope.Name, target.Name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves the target broadcaster ID from <paramref name="channelId"/> or falls back to <see cref="TwitchWorkspaceSessionLease.BroadcasterId"/>.
    /// </summary>
    /// <param name="channelId">The caller-supplied channel identifier.</param>
    /// <param name="lease">The workspace session lease.</param>
    /// <returns>The resolved Twitch broadcaster ID.</returns>
    private static string ResolveChannelOrBroadcasterId(string channelId, TwitchWorkspaceSessionLease lease) =>
        string.IsNullOrWhiteSpace(channelId)
            ? lease.BroadcasterId
            : channelId.Trim();

    /// <summary>
    /// Trims and clamps a moderation reason to <see cref="_maxReasonLength"/> characters, or returns <paramref name="fallback"/> when empty.
    /// </summary>
    /// <param name="reason">The raw moderation reason.</param>
    /// <param name="fallback">The fallback value returned when <paramref name="reason"/> is <see langword="null"/> or whitespace.</param>
    /// <returns>The clamped reason or <paramref name="fallback"/>.</returns>
    private static string? ClampReason(string? reason, string? fallback)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return fallback;
        }

        string trimmed = reason.Trim();
        return trimmed.Length <= _maxReasonLength
            ? trimmed
            : trimmed[.._maxReasonLength];
    }

    /// <summary>
    /// Converts a <see cref="TimeSpan"/> timeout duration into whole seconds clamped to Twitch's <c>[1, 1_209_600]</c> bounds.
    /// </summary>
    /// <param name="duration">The requested timeout duration.</param>
    /// <returns>The clamped duration in seconds.</returns>
    private static long ClampTimeoutSeconds(TimeSpan duration)
    {
        double totalSeconds = duration.TotalSeconds;
        return totalSeconds <= _minTimeoutSeconds
            ? _minTimeoutSeconds
            : totalSeconds >= _maxTimeoutSeconds ? _maxTimeoutSeconds : (long)Math.Ceiling(totalSeconds);
    }

    /// <summary>
    /// Logs a warning when no Twitch session lease or broadcaster identity is available for the workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="operation">The platform operation name.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch session lease is unavailable for workspace {WorkspaceId} during {Operation}.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId, string operation);

    /// <summary>
    /// Logs a warning when a Twitch Helix chat or moderation call returns a non-success HTTP status.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="operation">The platform operation name.</param>
    /// <param name="statusCode">The HTTP status code returned by Helix, if available.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch Helix {Operation} for workspace {WorkspaceId} failed with status {StatusCode}.")]
    private static partial void LogHelixFailure(ILogger logger, Guid workspaceId, string operation, HttpStatusCode? statusCode);

    /// <summary>
    /// Logs a warning when native Twitch warning delivery fails with an exception so callers can fall back to chat warnings.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception raised during native warning delivery.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Twitch native warning failed for workspace {WorkspaceId}; falling back to chat warning.")]
    private static partial void LogWarnFallbackException(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Logs when workspace chat connection is skipped because this node does not own platform sources for the workspace.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="mode">The active node mode.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped Twitch chat connection for workspace {WorkspaceId} under node mode {Mode}.")]
    private static partial void LogWorkspaceSkippedForTopology(ILogger logger, Guid workspaceId, NodeMode mode);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Holds an acquired <see cref="TwitchWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    /// <remarks>
    /// Initializes a new instance of the <see cref="AcquiredSession"/> struct.
    /// </remarks>
    /// <param name="scope">The owning async service scope, if created.</param>
    /// <param name="lease">The acquired workspace session lease.</param>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, TwitchWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="ITwitchWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="TwitchWorkspaceSessionLease"/>, if available.
        /// </summary>
        public TwitchWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (this._scope.HasValue)
            {
                await this._scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Nested Types
}
