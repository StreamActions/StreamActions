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
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LiveChatBans;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.LiveChat;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Services;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace StreamActions.YouTube.UI.Platforms;

/// <summary>
/// Implements <see cref="IChatPlatform"/> for YouTube Live chat streaming, outbound messaging, and moderation operations.
/// </summary>
public sealed partial class YouTubeChatPlatform : IChatPlatform, IAsyncDisposable
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for YouTube.
    /// </summary>
    private const string _youtubePlatformId = "youtube";

    /// <summary>
    /// Human-readable display name for YouTube Live.
    /// </summary>
    private const string _youtubeDisplayName = "YouTube Live";

    /// <summary>
    /// Maximum character length permitted by YouTube Live chat messages.
    /// </summary>
    private const int _maxMessageLength = 200;

    /// <summary>
    /// Minimum timeout duration in seconds.
    /// </summary>
    private const ulong _minTimeoutSeconds = 1UL;

    /// <summary>
    /// Maximum timeout duration in seconds supported by YouTube temporary bans (24 hours).
    /// </summary>
    private const ulong _maxTimeoutSeconds = 86_400UL;

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional service scope factory used to resolve scoped <see cref="IYouTubeWorkspaceSessionProvider"/> instances safely.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IYouTubeWorkspaceSessionProvider"/> used primarily in unit tests.
    /// </summary>
    private readonly IYouTubeWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Normalizer converting inbound <see cref="LiveChatMessage"/> items to chat and platform events.
    /// </summary>
    private readonly YouTubeLiveChatEventNormalizer _normalizer;

    /// <summary>
    /// Logger for live chat listener lifecycle and API diagnostics.
    /// </summary>
    private readonly ILogger<YouTubeChatPlatform> _logger;

    /// <summary>
    /// Optional node topology governing whether platform source connections run on this node.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router governing per-workspace ownership on source shards.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Delegate used to stream live chat pages, defaulting to <see cref="YouTubeLiveChatStreamClient.StreamMessagesAsync"/>.
    /// </summary>
    private readonly Func<YouTubeSession, string, CancellationToken, IAsyncEnumerable<LiveChatMessageListResponse>> _streamFactory;

    /// <summary>
    /// Workspaces currently connected via <see cref="ConnectWorkspaceAsync"/>.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _connectedWorkspaces = new();

    /// <summary>
    /// Active live chat stream listener loops keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, ActiveListenerState> _activeListeners = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeChatPlatform"/> class using <see cref="IServiceScopeFactory"/>.
    /// </summary>
    /// <param name="scopeFactory">The DI scope factory used to resolve scoped workspace session providers.</param>
    /// <param name="normalizer">The live chat message and event normalizer.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="nodeTopology">Optional node topology for source/shard gating.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeChatPlatform(
        IServiceScopeFactory scopeFactory,
        YouTubeLiveChatEventNormalizer normalizer,
        ILogger<YouTubeChatPlatform>? logger = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(normalizer);

        this._scopeFactory = scopeFactory;
        this._normalizer = normalizer;
        this._logger = logger ?? NullLogger<YouTubeChatPlatform>.Instance;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._streamFactory = static (session, liveChatId, ct) =>
            YouTubeLiveChatStreamClient.StreamMessagesAsync(session, liveChatId, cancellationToken: ct);
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeChatPlatform"/> class with explicit test doubles.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="normalizer">The live chat message and event normalizer.</param>
    /// <param name="streamFactory">Optional custom live chat stream factory for offline testing.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="nodeTopology">Optional node topology for source/shard gating.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    internal YouTubeChatPlatform(
        IYouTubeWorkspaceSessionProvider sessionProvider,
        YouTubeLiveChatEventNormalizer normalizer,
        Func<YouTubeSession, string, CancellationToken, IAsyncEnumerable<LiveChatMessageListResponse>>? streamFactory = null,
        ILogger<YouTubeChatPlatform>? logger = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(normalizer);

        this._sessionProvider = sessionProvider;
        this._normalizer = normalizer;
        this._logger = logger ?? NullLogger<YouTubeChatPlatform>.Instance;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._streamFactory = streamFactory ?? (static (session, liveChatId, ct) =>
            YouTubeLiveChatStreamClient.StreamMessagesAsync(session, liveChatId, cancellationToken: ct));
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _youtubePlatformId;

    /// <inheritdoc/>
    public string DisplayName => _youtubeDisplayName;

    /// <inheritdoc/>
    public PlatformCapabilities Capabilities =>
        PlatformCapabilities.PrimaryWorkspace
        | PlatformCapabilities.WorkspaceAddon
        | PlatformCapabilities.Chat
        | PlatformCapabilities.Loyalty
        | PlatformCapabilities.EventSub
        | PlatformCapabilities.SlashCommands
        | PlatformCapabilities.Moderation
        | PlatformCapabilities.Streaming;

    /// <inheritdoc/>
    public int MaxMessageLength => _maxMessageLength;

    /// <inheritdoc/>
    public bool SupportsDuplicateMessagesAsNonModerator => false;

    /// <inheritdoc/>
    public bool SupportsNativeWarnings => false;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (!this.ShouldConnectWorkspace(workspaceId))
        {
            LogWorkspaceSkippedForTopology(
                this._logger,
                workspaceId,
                this._nodeTopology?.Mode ?? NodeMode.AllInOne);
            return;
        }

        _ = this._connectedWorkspaces.TryAdd(workspaceId, 0);

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                if (scope.ServiceProvider.GetService<IYouTubeBroadcastResolver>() is { } resolver)
                {
                    await resolver.RegisterWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        _ = this._connectedWorkspaces.TryRemove(workspaceId, out _);
        await this.StopListeningAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                if (scope.ServiceProvider.GetService<IYouTubeBroadcastResolver>() is { } resolver)
                {
                    await resolver.UnregisterWorkspaceAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                }
            }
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

            string liveChatId = this.ResolveLiveChatId(workspaceId, channelId, lease);
            if (string.IsNullOrWhiteSpace(liveChatId))
            {
                LogMissingLiveChatId(this._logger, workspaceId, nameof(SendMessageAsync));
                return;
            }

            LiveChatMessage? response = await LiveChatMessage
                .InsertAsync(lease.YouTubeSession, liveChatId, message)
                .ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogApiFailure(this._logger, workspaceId, nameof(SendMessageAsync), response?.Status);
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
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(DeleteMessageAsync));
                return;
            }

            JsonApiResponse? response = await LiveChatMessage
                .DeleteAsync(lease.YouTubeSession, messageId.Trim())
                .ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogApiFailure(this._logger, workspaceId, nameof(DeleteMessageAsync), response?.Status);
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
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(TimeoutUserAsync));
                return;
            }

            string liveChatId = this.ResolveLiveChatId(workspaceId, channelId, lease);
            if (string.IsNullOrWhiteSpace(liveChatId))
            {
                LogMissingLiveChatId(this._logger, workspaceId, nameof(TimeoutUserAsync));
                return;
            }

            ulong durationSeconds = ClampTimeoutSeconds(duration);
            LiveChatBan? response = await LiveChatBan.InsertAsync(
                lease.YouTubeSession,
                liveChatId,
                platformUserId.Trim(),
                LiveChatBanTypes.Temporary,
                durationSeconds).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogApiFailure(this._logger, workspaceId, nameof(TimeoutUserAsync), response?.Status);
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
            if (acquired.Lease is not { } lease)
            {
                LogMissingSession(this._logger, workspaceId, nameof(BanUserAsync));
                return;
            }

            string liveChatId = this.ResolveLiveChatId(workspaceId, channelId, lease);
            if (string.IsNullOrWhiteSpace(liveChatId))
            {
                LogMissingLiveChatId(this._logger, workspaceId, nameof(BanUserAsync));
                return;
            }

            LiveChatBan? response = await LiveChatBan.InsertAsync(
                lease.YouTubeSession,
                liveChatId,
                platformUserId.Trim(),
                LiveChatBanTypes.Permanent).ConfigureAwait(false);

            if (response is null || !response.IsSuccessStatusCode)
            {
                LogApiFailure(this._logger, workspaceId, nameof(BanUserAsync), response?.Status);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Guid[] keys = [.. this._activeListeners.Keys];
        foreach (Guid workspaceId in keys)
        {
            await this.StopListeningAsync(workspaceId).ConfigureAwait(false);
        }
    }

    #endregion Public Methods

    #region Internal Methods

    /// <summary>
    /// Determines whether the current node should connect to YouTube sources for <paramref name="workspaceId"/>.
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
    /// Returns whether <paramref name="workspaceId"/> is currently connected via <see cref="ConnectWorkspaceAsync"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns><see langword="true"/> if connected; otherwise, <see langword="false"/>.</returns>
    internal bool IsWorkspaceConnected(Guid workspaceId) =>
        this._connectedWorkspaces.ContainsKey(workspaceId);

    /// <summary>
    /// Returns whether an active live chat stream listener is bound for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns><see langword="true"/> if a listener is active; otherwise, <see langword="false"/>.</returns>
    internal bool IsListening(Guid workspaceId) =>
        this._activeListeners.ContainsKey(workspaceId);

    /// <summary>
    /// Returns the active <c>liveChatId</c> bound to <paramref name="workspaceId"/>, if any.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The bound live chat ID, or <see langword="null"/> if not listening.</returns>
    internal string? GetActiveLiveChatId(Guid workspaceId) =>
        this._activeListeners.TryGetValue(workspaceId, out ActiveListenerState? state)
            ? state.LiveChatId
            : null;

    /// <summary>
    /// Starts or updates the background live chat listener loop bound to <paramref name="liveChatId"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="liveChatId">The YouTube live chat identifier.</param>
    /// <param name="channelId">The workspace's YouTube channel identifier.</param>
    /// <param name="channelHandle">The workspace's YouTube channel handle or title.</param>
    /// <param name="currentGame">Optional active category/game label.</param>
    /// <param name="currentTitle">Optional active broadcast title.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the binding operation.</returns>
    internal async ValueTask StartListeningAsync(
        Guid workspaceId,
        string liveChatId,
        string channelId,
        string channelHandle,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.ShouldConnectWorkspace(workspaceId) || string.IsNullOrWhiteSpace(liveChatId))
        {
            return;
        }

        string trimmedChatId = liveChatId.Trim();
        if (this._activeListeners.TryGetValue(workspaceId, out ActiveListenerState? existing))
        {
            if (string.Equals(existing.LiveChatId, trimmedChatId, StringComparison.Ordinal))
            {
                existing.CurrentGame = currentGame;
                existing.CurrentTitle = currentTitle;
                return;
            }

            await this.StopListeningAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        CancellationTokenSource? cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            ActiveListenerState state = new(trimmedChatId, cts)
            {
                CurrentGame = currentGame,
                CurrentTitle = currentTitle,
            };

            if (!this._activeListeners.TryAdd(workspaceId, state))
            {
                return;
            }

            CancellationToken linkedToken = cts.Token;
            cts = null;
            state.PumpTask = Task.Run(
                () => this.PumpChatAsync(workspaceId, state, channelId, channelHandle, linkedToken),
                CancellationToken.None);
        }
        finally
        {
            cts?.Dispose();
        }
    }

    /// <summary>
    /// Stops and cleans up any active live chat listener loop for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">Optional cancellation token for waiting briefly on shutdown.</param>
    /// <returns>A <see cref="ValueTask"/> representing the stop operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Stopping background chat loops must never throw during disconnect or stream-end cleanup.")]
    internal async ValueTask StopListeningAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (!this._activeListeners.TryRemove(workspaceId, out ActiveListenerState? state))
        {
            return;
        }

        try
        {
            await state.Cts.CancelAsync().ConfigureAwait(false);
            if (state.PumpTask is not null)
            {
                await state.PumpTask.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Ignore cancellation/timeout during listener teardown.
        }
        finally
        {
            state.Cts.Dispose();
        }
    }

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Streams live chat message batches for <paramref name="workspaceId"/> and dispatches each item to <see cref="YouTubeLiveChatEventNormalizer"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background live chat stream loop isolates transport faults from the host process.")]
    private async Task PumpChatAsync(
        Guid workspaceId,
        ActiveListenerState state,
        string channelId,
        string channelHandle,
        CancellationToken cancellationToken)
    {
        try
        {
            AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            await using (acquired.ConfigureAwait(false))
            {
                if (acquired.Lease is not { } lease)
                {
                    LogMissingSession(this._logger, workspaceId, nameof(PumpChatAsync));
                    return;
                }

                string effectiveChannelId = string.IsNullOrWhiteSpace(channelId) ? lease.ChannelId : channelId;
                string effectiveHandle = string.IsNullOrWhiteSpace(channelHandle) ? lease.ChannelHandle : channelHandle;

                await foreach (LiveChatMessageListResponse page in this._streamFactory(lease.YouTubeSession, state.LiveChatId, cancellationToken).ConfigureAwait(false))
                {
                    if (page.Items is null)
                    {
                        continue;
                    }

                    foreach (LiveChatMessage item in page.Items)
                    {
                        await this._normalizer.ProcessMessageAsync(
                            workspaceId,
                            effectiveChannelId,
                            effectiveHandle,
                            item,
                            PlatformEventOrigin.Primary,
                            state.CurrentGame,
                            state.CurrentTitle,
                            cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on stop/disconnect.
        }
        catch (Exception ex)
        {
            LogStreamLoopFailed(this._logger, workspaceId, state.LiveChatId, ex);
        }
    }

    /// <summary>
    /// Resolves the target <c>liveChatId</c> from active listener state or caller-supplied <paramref name="channelId"/>.
    /// </summary>
    private string ResolveLiveChatId(Guid workspaceId, string channelId, YouTubeWorkspaceSessionLease lease)
    {
        if (this._activeListeners.TryGetValue(workspaceId, out ActiveListenerState? active)
            && !string.IsNullOrWhiteSpace(active.LiveChatId))
        {
            if (string.IsNullOrWhiteSpace(channelId)
                || string.Equals(channelId.Trim(), lease.ChannelId, StringComparison.OrdinalIgnoreCase))
            {
                return active.LiveChatId;
            }
        }

        return string.IsNullOrWhiteSpace(channelId)
            ? active?.LiveChatId ?? string.Empty
            : channelId.Trim();
    }

    /// <summary>
    /// Acquires a workspace session lease and optional DI service scope that are disposed together.
    /// </summary>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            YouTubeWorkspaceSessionLease? directLease = await this._sessionProvider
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
            IYouTubeWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            YouTubeWorkspaceSessionLease? lease = await provider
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
    /// Converts a <see cref="TimeSpan"/> timeout duration into whole seconds clamped to <c>[1, 86400]</c>.
    /// </summary>
    private static ulong ClampTimeoutSeconds(TimeSpan duration)
    {
        double totalSeconds = duration.TotalSeconds;
        return totalSeconds <= _minTimeoutSeconds
            ? _minTimeoutSeconds
            : totalSeconds >= _maxTimeoutSeconds
                ? _maxTimeoutSeconds
                : (ulong)Math.Ceiling(totalSeconds);
    }

    /// <summary>
    /// Logs a warning when no YouTube session lease is available for a workspace operation.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube session lease is unavailable for workspace {WorkspaceId} during {Operation}.")]
    private static partial void LogMissingSession(ILogger logger, Guid workspaceId, string operation);

    /// <summary>
    /// Logs a warning when no active live chat ID is available for a workspace chat or moderation operation.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Active YouTube liveChatId is unavailable for workspace {WorkspaceId} during {Operation}.")]
    private static partial void LogMissingLiveChatId(ILogger logger, Guid workspaceId, string operation);

    /// <summary>
    /// Logs a warning when a YouTube API call returns a non-success HTTP status code.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube API {Operation} for workspace {WorkspaceId} failed with status {StatusCode}.")]
    private static partial void LogApiFailure(ILogger logger, Guid workspaceId, string operation, HttpStatusCode? statusCode);

    /// <summary>
    /// Logs when workspace connection is skipped because this node does not own platform sources for the workspace.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped YouTube chat connection for workspace {WorkspaceId} under node mode {Mode}.")]
    private static partial void LogWorkspaceSkippedForTopology(ILogger logger, Guid workspaceId, NodeMode mode);

    /// <summary>
    /// Logs an unexpected failure in a workspace's background live chat stream loop.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube live chat stream loop for workspace {WorkspaceId} (liveChatId={LiveChatId}) terminated with an error.")]
    private static partial void LogStreamLoopFailed(ILogger logger, Guid workspaceId, string liveChatId, Exception exception);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Mutable state for an active workspace live chat listener loop.
    /// </summary>
    /// <param name="liveChatId">The bound YouTube live chat ID.</param>
    /// <param name="cts">The cancellation source stopping this listener.</param>
    private sealed class ActiveListenerState(string liveChatId, CancellationTokenSource cts)
    {
        /// <summary>
        /// Gets the bound YouTube live chat ID.
        /// </summary>
        public string LiveChatId { get; } = liveChatId;

        /// <summary>
        /// Gets the cancellation token source controlling this listener.
        /// </summary>
        public CancellationTokenSource Cts { get; } = cts;

        /// <summary>
        /// Gets or sets the current stream category/game label.
        /// </summary>
        public string? CurrentGame { get; set; }

        /// <summary>
        /// Gets or sets the current broadcast title.
        /// </summary>
        public string? CurrentTitle { get; set; }

        /// <summary>
        /// Gets or sets the background pump task.
        /// </summary>
        public Task? PumpTask { get; set; }
    }

    /// <summary>
    /// Holds an acquired <see cref="YouTubeWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, YouTubeWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="IYouTubeWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="YouTubeWorkspaceSessionLease"/>, if available.
        /// </summary>
        public YouTubeWorkspaceSessionLease? Lease { get; } = lease;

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
