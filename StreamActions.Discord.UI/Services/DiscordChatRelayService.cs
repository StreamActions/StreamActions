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
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Relays messages one-way or bidirectionally between a Discord channel and streaming chat (Twitch/YouTube)
/// using guild-scoped Discord webhooks (<see cref="DiscordWebhookGuardService"/>), filtering <c>!*</c> commands,
/// blocked users, and moderation-flagged messages while preventing relay echo loops.
/// </summary>
public sealed partial class DiscordChatRelayService
{
    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing chat relay configuration.
    /// </summary>
    private const string _relaySection = "chat_relay";

    /// <summary>
    /// Key-value variable storing serialized <see cref="DiscordChatRelayConfig"/>.
    /// </summary>
    private const string _configVariable = "config";

    /// <summary>
    /// Metadata key marking relayed outbound messages so echo loops are prevented.
    /// </summary>
    private const string _relayedMetadataKey = "discord_relayed";

    /// <summary>
    /// Maximum number of recent relay echo fingerprints retained per workspace.
    /// </summary>
    private const int _maxRecentEchoKeys = 200;

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting relay configuration.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Guild webhook guard validating ownership before execution.
    /// </summary>
    private readonly DiscordWebhookGuardService _webhookGuard;

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IPlatformModerationEvaluator"/> and
    /// <see cref="IOutboundChatDispatcher"/> lazily, breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional moderation evaluator filtering flagged messages before relay.
    /// </summary>
    private readonly IPlatformModerationEvaluator? _moderationEvaluator;

    /// <summary>
    /// Optional outbound chat dispatcher used when relaying Discord messages to streaming chat.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundDispatcher;

    /// <summary>
    /// Optional service scope factory for resolving workspace sessions.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Logger for relay diagnostics.
    /// </summary>
    private readonly ILogger<DiscordChatRelayService> _logger;

    /// <summary>
    /// Recent relayed message fingerprints keyed by workspace to suppress echo loops.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, Queue<string>> _recentEchoFingerprints = new();

    /// <summary>
    /// Synchronization lock protecting <see cref="_recentEchoFingerprints"/> queues.
    /// </summary>
    private readonly Lock _echoLock = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatRelayService"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of moderation and outbound chat singletons.</param>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="webhookGuard">The guild webhook guard service.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordChatRelayService(
        IServiceProvider serviceProvider,
        IWorkspaceKeyValueStore kvStore,
        DiscordWebhookGuardService webhookGuard,
        IServiceScopeFactory scopeFactory,
        ILogger<DiscordChatRelayService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(webhookGuard);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._serviceProvider = serviceProvider;
        this._kvStore = kvStore;
        this._webhookGuard = webhookGuard;
        this._scopeFactory = scopeFactory;
        this._logger = logger ?? NullLogger<DiscordChatRelayService>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatRelayService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="webhookGuard">The guild webhook guard service.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="moderationEvaluator">Optional moderation evaluator.</param>
    /// <param name="outboundDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordChatRelayService(
        IWorkspaceKeyValueStore kvStore,
        DiscordWebhookGuardService webhookGuard,
        IDiscordWorkspaceSessionProvider sessionProvider,
        IPlatformModerationEvaluator? moderationEvaluator = null,
        IOutboundChatDispatcher? outboundDispatcher = null,
        ILogger<DiscordChatRelayService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(webhookGuard);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._webhookGuard = webhookGuard;
        this._sessionProvider = sessionProvider;
        this._moderationEvaluator = moderationEvaluator;
        this._outboundDispatcher = outboundDispatcher;
        this._logger = logger ?? NullLogger<DiscordChatRelayService>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Loads the <see cref="DiscordChatRelayConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordChatRelayConfig"/>.</returns>
    public async ValueTask<DiscordChatRelayConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _relaySection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? new DiscordChatRelayConfig()
            : JsonSerializer.Deserialize<DiscordChatRelayConfig>(json, _jsonOptions) ?? new DiscordChatRelayConfig();
    }

    /// <summary>
    /// Saves <paramref name="config"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The chat relay configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveConfigAsync(
        Guid workspaceId,
        DiscordChatRelayConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _relaySection, _configVariable, JsonSerializer.Serialize(config, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Relays an inbound streaming chat message (Twitch/YouTube) to Discord via a guild-validated webhook,
    /// impersonating the chatter's display name and optional avatar while filtering commands, blocked users,
    /// flagged content, and relay echoes.
    /// </summary>
    /// <param name="message">The inbound streaming <see cref="IChatMessage"/>.</param>
    /// <param name="avatarUrl">Optional avatar URL for webhook impersonation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the message was relayed to Discord; otherwise, <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Relay webhook errors are logged and must not disrupt inbound chat ingestion.")]
    public async ValueTask<bool> RelayStreamMessageToDiscordAsync(
        IChatMessage message,
        Uri? avatarUrl = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.Equals(message.PlatformId, "discord", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(message.RawText))
        {
            return false;
        }

        if (message.Metadata.TryGetValue(_relayedMetadataKey, out string? marker)
            && string.Equals(marker, "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string trimmed = message.RawText.Trim();
        if (trimmed.StartsWith('!'))
        {
            return false;
        }

        DiscordChatRelayConfig config = await this.GetConfigAsync(message.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled
            || !config.RelayStreamToDiscord
            || string.IsNullOrWhiteSpace(config.WebhookId)
            || string.IsNullOrWhiteSpace(config.WebhookToken))
        {
            return false;
        }

        if (IsUserBlocked(config.BlockedUserIds, message.Sender.PlatformUserId, message.Sender.Username))
        {
            return false;
        }

        string echoKey = $"s2d:{trimmed}";
        if (this.IsRecentEcho(message.WorkspaceId, echoKey))
        {
            return false;
        }

        IPlatformModerationEvaluator? moderationEvaluator = this._moderationEvaluator
            ?? this._serviceProvider?.GetService<IPlatformModerationEvaluator>();
        if (moderationEvaluator is not null)
        {
            (bool isFlagged, _) = await moderationEvaluator
                .EvaluateMessageAsync(
                    message.WorkspaceId,
                    message.PlatformId,
                    message.Channel.ChannelId,
                    message.Sender.PlatformUserId,
                    message.Sender.Username,
                    trimmed,
                    message.Sender.Designations,
                    cancellationToken)
                .ConfigureAwait(false);

            if (isFlagged)
            {
                return false;
            }
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(message.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return false;
        }

        await using (lease.ConfigureAwait(false))
        {
            try
            {
                string displayName = string.IsNullOrWhiteSpace(message.Sender.DisplayName)
                    ? message.Sender.Username
                    : message.Sender.DisplayName;

                string webhookUsername = $"[{message.PlatformId}] {displayName}";
                if (webhookUsername.Length > 80)
                {
                    webhookUsername = webhookUsername[..80];
                }

                this.RecordEcho(message.WorkspaceId, $"d2s:{trimmed}");

                _ = await this._webhookGuard
                    .ExecuteGuildScopedWebhookAsync(
                        lease,
                        new DiscordExecuteWebhookRequest
                        {
                            Content = trimmed,
                            Username = webhookUsername,
                            AvatarUrl = avatarUrl,
                        },
                        webhookId: config.WebhookId,
                        webhookToken: config.WebhookToken,
                        wait: false,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogRelayFailed(this._logger, message.WorkspaceId, ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Relays an inbound Discord message to the workspace's streaming chat via <see cref="IOutboundChatDispatcher"/>,
    /// ignoring bots, webhooks (echo prevention), <c>!*</c> commands, blocked users, and moderation-flagged text.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="message">The inbound <see cref="DiscordMessage"/>.</param>
    /// <param name="designations">The sender's mapped <see cref="PlatformUserDesignations"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the message was queued for relay to streaming chat; otherwise, <see langword="false"/>.</returns>
    public async ValueTask<bool> RelayDiscordMessageToStreamAsync(
        Guid workspaceId,
        DiscordMessage message,
        PlatformUserDesignations designations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        IOutboundChatDispatcher? outboundDispatcher = this._outboundDispatcher
            ?? this._serviceProvider?.GetService<IOutboundChatDispatcher>();
        if (outboundDispatcher is null
            || message.Author?.Bot == true
            || !string.IsNullOrWhiteSpace(message.WebhookId)
            || string.IsNullOrWhiteSpace(message.Content))
        {
            return false;
        }

        string trimmed = message.Content.Trim();
        if (trimmed.StartsWith('!'))
        {
            return false;
        }

        DiscordChatRelayConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled
            || !config.RelayDiscordToStream
            || string.IsNullOrWhiteSpace(config.DiscordChannelId)
            || !string.Equals(config.DiscordChannelId.Trim(), message.ChannelId, StringComparison.Ordinal))
        {
            return false;
        }

        if (config.WebhookId is not null && string.Equals(message.WebhookId, config.WebhookId, StringComparison.Ordinal))
        {
            return false;
        }

        string userId = message.Author?.Id ?? string.Empty;
        string username = message.Author?.Username ?? userId;
        if (IsUserBlocked(config.BlockedUserIds, userId, username))
        {
            return false;
        }

        if (this.IsRecentEcho(workspaceId, $"d2s:{trimmed}"))
        {
            return false;
        }

        IPlatformModerationEvaluator? moderationEvaluator = this._moderationEvaluator
            ?? this._serviceProvider?.GetService<IPlatformModerationEvaluator>();
        if (moderationEvaluator is not null)
        {
            (bool isFlagged, _) = await moderationEvaluator
                .EvaluateMessageAsync(
                    workspaceId,
                    "discord",
                    message.ChannelId ?? string.Empty,
                    userId,
                    username,
                    trimmed,
                    designations,
                    cancellationToken)
                .ConfigureAwait(false);

            if (isFlagged)
            {
                return false;
            }
        }

        string displayName = message.Member?.Nick ?? message.Author?.GlobalName ?? username;
        string relayedText = $"[Discord] {displayName}: {trimmed}";
        this.RecordEcho(workspaceId, $"s2d:{relayedText}");

        string targetPlatform = string.IsNullOrWhiteSpace(config.TargetStreamPlatformId)
            ? "twitch"
            : config.TargetStreamPlatformId.Trim();

        OutboundTargetScope targetScope = string.IsNullOrWhiteSpace(config.TargetStreamPlatformId)
            ? OutboundTargetScope.AllActiveStreamPlatforms
            : OutboundTargetScope.SpecificPlatform;

        await outboundDispatcher
            .EnqueueAsync(
                new OutboundChatMessage(
                    WorkspaceId: workspaceId,
                    PlatformId: targetPlatform,
                    ChannelId: string.Empty,
                    Message: relayedText,
                    Priority: OutboundChatPriority.EventAnnouncement,
                    TargetScope: targetScope,
                    Source: OutboundChatMessageSource.General),
                cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Determines whether a user ID or username is listed in <paramref name="blockedUserIds"/>.
    /// </summary>
    private static bool IsUserBlocked(IReadOnlyList<string>? blockedUserIds, string? userId, string? username)
    {
        if (blockedUserIds is not { Count: > 0 })
        {
            return false;
        }

        foreach (string blocked in blockedUserIds)
        {
            if ((!string.IsNullOrWhiteSpace(userId) && string.Equals(blocked, userId, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(username) && string.Equals(blocked, username, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Records an echo fingerprint for loop suppression.
    /// </summary>
    private void RecordEcho(Guid workspaceId, string fingerprint)
    {
        Queue<string> queue = this._recentEchoFingerprints.GetOrAdd(workspaceId, static _ => new Queue<string>());
        lock (this._echoLock)
        {
            queue.Enqueue(fingerprint);
            while (queue.Count > _maxRecentEchoKeys)
            {
                _ = queue.Dequeue();
            }
        }
    }

    /// <summary>
    /// Checks whether <paramref name="fingerprint"/> was recently emitted by this relay service.
    /// </summary>
    private bool IsRecentEcho(Guid workspaceId, string fingerprint)
    {
        if (!this._recentEchoFingerprints.TryGetValue(workspaceId, out Queue<string>? queue))
        {
            return false;
        }

        lock (this._echoLock)
        {
            return queue.Contains(fingerprint, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Acquires a <see cref="DiscordWorkspaceSessionLease"/> for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<DiscordWorkspaceSessionLease?> AcquireLeaseAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            return await this._sessionProvider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IDiscordWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            return provider is not null
                ? await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                : null;
        }
    }

    #endregion Private Methods

    #region Logging

    /// <summary>
    /// Logs a warning when relaying a streaming chat message to a Discord webhook fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed relaying streaming chat message to Discord webhook for workspace {WorkspaceId}.")]
    private static partial void LogRelayFailed(ILogger logger, Guid workspaceId, Exception exception);

    #endregion Logging
}
