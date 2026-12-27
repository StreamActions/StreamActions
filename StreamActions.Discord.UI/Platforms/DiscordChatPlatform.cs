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
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Discord.Gateway;
using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Discord.UI.Services;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Discord.UI.Platforms;

/// <summary>
/// Implements <see cref="IChatPlatform"/> for dual-mode Discord (standalone community bot and streaming add-on),
/// coordinating sharded Gateway sessions (<c>(guild_id &gt;&gt; 22) % num_shards</c>) for the shared root bot,
/// isolated per-workspace Gateway sessions for custom bots, and rate-limited Discord REST operations.
/// </summary>
public sealed partial class DiscordChatPlatform : IChatPlatform, IAsyncDisposable
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Human-readable platform display name.
    /// </summary>
    private const string _discordDisplayName = "Discord";

    /// <summary>
    /// Maximum character length permitted per Discord chat message.
    /// </summary>
    private const int _maxMessageLength = 2000;

    /// <summary>
    /// Maximum Discord member timeout duration in seconds (28 days).
    /// </summary>
    private const int _maxTimeoutSeconds = 2_419_200;

    /// <summary>
    /// Base non-presence Gateway intents subscribed to by Discord sessions (never includes <see cref="DiscordGatewayIntents.GuildPresences"/>).
    /// </summary>
    private const DiscordGatewayIntents _baseIntents =
        DiscordGatewayIntents.Guilds
        | DiscordGatewayIntents.GuildMembers
        | DiscordGatewayIntents.GuildModeration
        | DiscordGatewayIntents.GuildVoiceStates
        | DiscordGatewayIntents.GuildMessages
        | DiscordGatewayIntents.GuildMessageReactions
        | DiscordGatewayIntents.AutoModerationExecution;

    /// <summary>
    /// System actor used to check workspace-level <see cref="BuiltInPermissionKeys.FeatureDiscordMessageCache"/>.
    /// </summary>
    private static readonly PlatformUserIdentity _workspaceSystemActor = new(
        "core",
        "workspace-feature-check",
        "workspace-feature-check",
        PlatformUserDesignations.Broadcaster);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional service scope factory for resolving scoped services cleanly.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Workspace platform registry used to map incoming <c>guild_id</c> dispatches to <c>WorkspaceId</c>.
    /// </summary>
    private readonly IWorkspacePlatformRegistry _platformRegistry;

    /// <summary>
    /// Optional node topology governing whether Gateway sources run on this host node.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router governing workspace ownership.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Message cache service gated by <c>feature.discord.message_cache</c>.
    /// </summary>
    private readonly DiscordMessageCacheService _messageCache;

    /// <summary>
    /// Audit log routing and deletion correlation service.
    /// </summary>
    private readonly DiscordAuditLogService _auditLogService;

    /// <summary>
    /// Community automation service (moderation, AutoMod, welcome/leave, sticky messages).
    /// </summary>
    private readonly DiscordCommunityAutomationService _communityAutomation;

    /// <summary>
    /// Interaction router handling slash commands, autocomplete, and interactive components.
    /// </summary>
    private readonly DiscordInteractionRouterService _interactionRouter;

    /// <summary>
    /// Role panel service handling reaction-mode role panels.
    /// </summary>
    private readonly DiscordRolePanelService _rolePanelService;

    /// <summary>
    /// Role mapping service translating Discord roles and permissions onto <see cref="PlatformUserDesignations"/>.
    /// </summary>
    private readonly DiscordRoleMappingService _roleMappingService;

    /// <summary>
    /// Optional chat relay service forwarding Discord messages to streaming chat.
    /// </summary>
    private readonly DiscordChatRelayService? _chatRelayService;

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IInboundChatMessageIngress"/> and
    /// <see cref="IPlatformEventCoordinator"/> lazily, breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional core inbound chat message ingress.
    /// </summary>
    private readonly IInboundChatMessageIngress? _inboundIngress;

    /// <summary>
    /// Optional core platform event coordinator for normalized guild trigger emission.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Optional permission service for evaluating <see cref="BuiltInPermissionKeys.FeatureDiscordMessageCache"/>.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Endpoint options supplying optional Gateway URI overrides.
    /// </summary>
    private readonly DiscordOAuthEndpointOptions _endpoints;

    /// <summary>
    /// Plugin options governing default Gateway intents.
    /// </summary>
    private readonly DiscordPluginOptions _pluginOptions;

    /// <summary>
    /// Time provider passed to Gateway coordinators and timestamp calculations.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for Discord Gateway and REST lifecycle diagnostics.
    /// </summary>
    private readonly ILogger<DiscordChatPlatform> _logger;

    /// <summary>
    /// Connected workspace identifiers mapped to a flag indicating whether they use a custom bot session.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, bool> _connectedWorkspaces = new();

    /// <summary>
    /// Isolated per-workspace Gateway coordinators for workspaces using <c>feature.custom_bot_account</c>.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, DiscordGatewayShardCoordinator> _customBotCoordinators = new();

    /// <summary>
    /// Cached guild display names observed from <c>GUILD_CREATE</c> dispatches.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _guildNames = new(StringComparer.Ordinal);

    /// <summary>
    /// Synchronization lock protecting shared root bot Gateway coordinator lifecycle.
    /// </summary>
    private readonly SemaphoreSlim _gatewayLock = new(1, 1);

    /// <summary>
    /// Shared coordinated Gateway shard coordinator used by the root bot token.
    /// </summary>
    private DiscordGatewayShardCoordinator? _rootBotCoordinator;

    /// <summary>
    /// Bot token currently used by <see cref="_rootBotCoordinator"/>.
    /// </summary>
    private string? _rootBotToken;

    /// <summary>
    /// Tracks whether <see cref="DisposeAsync"/> has already run (<c>1</c>) to keep disposal idempotent.
    /// </summary>
    private int _disposed;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatPlatform"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of core pipeline singletons.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="platformRegistry">The workspace platform attachment registry.</param>
    /// <param name="messageCache">The bounded Discord message cache.</param>
    /// <param name="auditLogService">The Discord audit log service.</param>
    /// <param name="communityAutomation">The Discord community automation service.</param>
    /// <param name="interactionRouter">The Discord interaction router service.</param>
    /// <param name="rolePanelService">The Discord role panel service.</param>
    /// <param name="roleMappingService">The Discord role mapping service.</param>
    /// <param name="chatRelayService">Optional chat relay service.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    /// <param name="shardRouter">Optional workspace shard router.</param>
    /// <param name="endpointOptions">Optional endpoint overrides.</param>
    /// <param name="pluginOptions">Optional plugin options.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordChatPlatform(
        IServiceProvider serviceProvider,
        IServiceScopeFactory scopeFactory,
        IWorkspacePlatformRegistry platformRegistry,
        DiscordMessageCacheService messageCache,
        DiscordAuditLogService auditLogService,
        DiscordCommunityAutomationService communityAutomation,
        DiscordInteractionRouterService interactionRouter,
        DiscordRolePanelService rolePanelService,
        DiscordRoleMappingService roleMappingService,
        DiscordChatRelayService? chatRelayService = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        IOptions<DiscordOAuthEndpointOptions>? endpointOptions = null,
        IOptions<DiscordPluginOptions>? pluginOptions = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordChatPlatform>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(platformRegistry);
        ArgumentNullException.ThrowIfNull(messageCache);
        ArgumentNullException.ThrowIfNull(auditLogService);
        ArgumentNullException.ThrowIfNull(communityAutomation);
        ArgumentNullException.ThrowIfNull(interactionRouter);
        ArgumentNullException.ThrowIfNull(rolePanelService);
        ArgumentNullException.ThrowIfNull(roleMappingService);

        this._serviceProvider = serviceProvider;
        this._scopeFactory = scopeFactory;
        this._platformRegistry = platformRegistry;
        this._messageCache = messageCache;
        this._auditLogService = auditLogService;
        this._communityAutomation = communityAutomation;
        this._interactionRouter = interactionRouter;
        this._rolePanelService = rolePanelService;
        this._roleMappingService = roleMappingService;
        this._chatRelayService = chatRelayService;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._endpoints = endpointOptions?.Value ?? new DiscordOAuthEndpointOptions();
        this._pluginOptions = pluginOptions?.Value ?? new DiscordPluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordChatPlatform>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatPlatform"/> class with explicit test doubles.
    /// </summary>
    internal DiscordChatPlatform(
        IDiscordWorkspaceSessionProvider sessionProvider,
        IWorkspacePlatformRegistry platformRegistry,
        DiscordMessageCacheService messageCache,
        DiscordAuditLogService auditLogService,
        DiscordCommunityAutomationService communityAutomation,
        DiscordInteractionRouterService interactionRouter,
        DiscordRolePanelService rolePanelService,
        DiscordRoleMappingService roleMappingService,
        DiscordChatRelayService? chatRelayService = null,
        IInboundChatMessageIngress? inboundIngress = null,
        IPlatformEventCoordinator? eventCoordinator = null,
        IPermissionService? permissionService = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        DiscordOAuthEndpointOptions? endpointOptions = null,
        DiscordPluginOptions? pluginOptions = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordChatPlatform>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(platformRegistry);
        ArgumentNullException.ThrowIfNull(messageCache);
        ArgumentNullException.ThrowIfNull(auditLogService);
        ArgumentNullException.ThrowIfNull(communityAutomation);
        ArgumentNullException.ThrowIfNull(interactionRouter);
        ArgumentNullException.ThrowIfNull(rolePanelService);
        ArgumentNullException.ThrowIfNull(roleMappingService);

        this._sessionProvider = sessionProvider;
        this._platformRegistry = platformRegistry;
        this._messageCache = messageCache;
        this._auditLogService = auditLogService;
        this._communityAutomation = communityAutomation;
        this._interactionRouter = interactionRouter;
        this._rolePanelService = rolePanelService;
        this._roleMappingService = roleMappingService;
        this._chatRelayService = chatRelayService;
        this._inboundIngress = inboundIngress;
        this._eventCoordinator = eventCoordinator;
        this._permissionService = permissionService;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._endpoints = endpointOptions ?? new DiscordOAuthEndpointOptions();
        this._pluginOptions = pluginOptions ?? new DiscordPluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordChatPlatform>.Instance;
    }

    #endregion Internal Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => _discordPlatformId;

    /// <inheritdoc/>
    public string DisplayName => _discordDisplayName;

    /// <inheritdoc/>
    public PlatformCapabilities Capabilities =>
        PlatformCapabilities.PrimaryWorkspace
        | PlatformCapabilities.WorkspaceAddon
        | PlatformCapabilities.Chat
        | PlatformCapabilities.SlashCommands
        | PlatformCapabilities.Moderation;

    /// <inheritdoc/>
    public int MaxMessageLength => _maxMessageLength;

    /// <inheritdoc/>
    public bool SupportsDuplicateMessagesAsNonModerator => true;

    #endregion Public Properties

    #region Public Methods - IChatPlatform

    /// <inheritdoc/>
    public async ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        if (this._nodeTopology is not null && !this._nodeTopology.RunsPlatformSources)
        {
            LogSkippingGatewayNonSourceNode(this._logger, workspaceId, this._nodeTopology.Mode);
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            bool isCustomBot = lease.IsCustomBotAccount;
            if (isCustomBot && this._shardRouter is not null && !this._shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))
            {
                return;
            }

            (DiscordGatewayIntents intents, bool allowMessageContent) = await this
                .ComputeWorkspaceIntentsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (isCustomBot)
                {
                    if (!this._customBotCoordinators.ContainsKey(workspaceId))
                    {
                        Uri gatewayUri = await this.ResolveGatewayUriAsync(lease, cancellationToken).ConfigureAwait(false);
                        DiscordGatewayShardCoordinator coordinator = new(new DiscordGatewayShardOptions
                        {
                            Token = lease.BotToken,
                            GatewayUri = gatewayUri,
                            NumShards = 1,
                            Intents = intents,
                            AllowMessageContentIntent = allowMessageContent,
                            TimeProvider = this._timeProvider,
                            OnDispatch = (evt, ct) => this.HandleGatewayDispatchAsync(workspaceId, evt, ct),
                        });

                        await coordinator.StartAllAsync(cancellationToken).ConfigureAwait(false);
                        this._customBotCoordinators[workspaceId] = coordinator;
                    }
                }
                else
                {
                    if (this._rootBotCoordinator is null || !string.Equals(this._rootBotToken, lease.BotToken, StringComparison.Ordinal))
                    {
                        if (this._rootBotCoordinator is not null)
                        {
                            await this._rootBotCoordinator.StopAllAsync(cancellationToken).ConfigureAwait(false);
                            await this._rootBotCoordinator.DisposeAsync().ConfigureAwait(false);
                        }

                        (Uri gatewayUri, int numShards) = await this.ResolveGatewayTopologyAsync(lease, cancellationToken).ConfigureAwait(false);
                        DiscordGatewayShardCoordinator coordinator = new(new DiscordGatewayShardOptions
                        {
                            Token = lease.BotToken,
                            GatewayUri = gatewayUri,
                            NumShards = numShards,
                            Intents = intents,
                            AllowMessageContentIntent = allowMessageContent,
                            TimeProvider = this._timeProvider,
                            OnDispatch = (evt, ct) => this.HandleGatewayDispatchAsync(knownWorkspaceId: null, evt, ct),
                        });

                        await coordinator.StartAllAsync(cancellationToken).ConfigureAwait(false);
                        this._rootBotCoordinator = coordinator;
                        this._rootBotToken = lease.BotToken;
                    }
                }

                this._connectedWorkspaces[workspaceId] = isCustomBot;
            }
            finally
            {
                _ = this._gatewayLock.Release();
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return;
        }

        await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _ = this._connectedWorkspaces.TryRemove(workspaceId, out _);

            if (this._customBotCoordinators.TryRemove(workspaceId, out DiscordGatewayShardCoordinator? customCoordinator))
            {
                await customCoordinator.StopAllAsync(cancellationToken).ConfigureAwait(false);
                await customCoordinator.DisposeAsync().ConfigureAwait(false);
            }

            bool anySharedWorkspacesRemaining = this._connectedWorkspaces.Values.Any(static isCustom => !isCustom);
            if (!anySharedWorkspacesRemaining && this._rootBotCoordinator is not null)
            {
                await this._rootBotCoordinator.StopAllAsync(cancellationToken).ConfigureAwait(false);
                await this._rootBotCoordinator.DisposeAsync().ConfigureAwait(false);
                this._rootBotCoordinator = null;
                this._rootBotToken = null;
            }
        }
        finally
        {
            _ = this._gatewayLock.Release();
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
        if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            DiscordCreateMessageRequest request = new()
            {
                Content = message.Length <= _maxMessageLength ? message : message[.._maxMessageLength],
                MessageReference = !string.IsNullOrWhiteSpace(replyToMessageId) && DiscordSnowflake.IsValid(replyToMessageId)
                    ? new DiscordMessageReference { MessageId = replyToMessageId.Trim(), ChannelId = channelId.Trim() }
                    : null,
            };

            _ = await lease.RestClient
                .SendMessageAsync(channelId.Trim(), request, lease.WorkspaceRateLimitKey, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DeleteMessageAsync(
        Guid workspaceId,
        string channelId,
        string messageId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(messageId))
        {
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            await lease.RestClient
                .DeleteMessageAsync(channelId.Trim(), messageId.Trim(), auditLogReason: null, lease.WorkspaceRateLimitKey, cancellationToken)
                .ConfigureAwait(false);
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
        if (string.IsNullOrWhiteSpace(platformUserId))
        {
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null || string.IsNullOrWhiteSpace(lease.GuildId))
        {
            if (lease is not null)
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }

            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            int clampedSeconds = (int)Math.Clamp(Math.Ceiling(duration.TotalSeconds), 1, _maxTimeoutSeconds);
            DateTimeOffset until = this._timeProvider.GetUtcNow().AddSeconds(clampedSeconds);
            _ = await lease.RestClient
                .TimeoutGuildMemberAsync(lease.GuildId, platformUserId.Trim(), until, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                .ConfigureAwait(false);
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
        if (string.IsNullOrWhiteSpace(platformUserId))
        {
            return;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null || string.IsNullOrWhiteSpace(lease.GuildId))
        {
            if (lease is not null)
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }

            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            await lease.RestClient
                .BanGuildMemberAsync(lease.GuildId, platformUserId.Trim(), deleteMessageSeconds: null, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets whether <paramref name="workspaceId"/> currently has an active connected Gateway session.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns><see langword="true"/> if connected; otherwise, <see langword="false"/>.</returns>
    public bool IsWorkspaceConnected(Guid workspaceId) =>
        this._connectedWorkspaces.ContainsKey(workspaceId);

    /// <summary>
    /// Gets the cached guild display name observed from <c>GUILD_CREATE</c>, if available.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <returns>The guild name, or <see langword="null"/>.</returns>
    public string? GetCachedGuildName(string? guildId) =>
        !string.IsNullOrWhiteSpace(guildId) && this._guildNames.TryGetValue(guildId.Trim(), out string? name)
            ? name
            : null;

    /// <summary>
    /// Gets the active shard index assigned to <paramref name="guildId"/> on the shared root bot coordinator, or <c>0</c>.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <returns>The computed zero-based shard index.</returns>
    public int GetShardIndexForGuild(string guildId)
    {
        int numShards = this._rootBotCoordinator?.NumShards ?? Math.Max(1, this._nodeTopology?.TotalShards ?? 1);
        return DiscordSnowflake.ComputeShardId(guildId, numShards);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this._gatewayLock.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (DiscordGatewayShardCoordinator coordinator in this._customBotCoordinators.Values)
            {
                await coordinator.StopAllAsync().ConfigureAwait(false);
                await coordinator.DisposeAsync().ConfigureAwait(false);
            }

            this._customBotCoordinators.Clear();

            if (this._rootBotCoordinator is not null)
            {
                await this._rootBotCoordinator.StopAllAsync().ConfigureAwait(false);
                await this._rootBotCoordinator.DisposeAsync().ConfigureAwait(false);
                this._rootBotCoordinator = null;
                this._rootBotToken = null;
            }

            this._connectedWorkspaces.Clear();
        }
        finally
        {
            _ = this._gatewayLock.Release();
            this._gatewayLock.Dispose();
        }
    }

    #endregion Public Methods - IChatPlatform

    #region Internal Dispatch Routing

    /// <summary>
    /// Routes a received <see cref="DiscordGatewayDispatchEvent"/> to the owning workspace's Discord subsystems,
    /// core chat ingress, and normalized guild triggers.
    /// </summary>
    /// <param name="knownWorkspaceId">Explicit workspace ID for custom bot sessions, or <see langword="null"/> to resolve from <c>guild_id</c>.</param>
    /// <param name="dispatchEvent">The Gateway dispatch event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch handling.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Gateway dispatch handlers must isolate per-event errors without crashing the WebSocket read loop.")]
    internal async ValueTask HandleGatewayDispatchAsync(
        Guid? knownWorkspaceId,
        DiscordGatewayDispatchEvent dispatchEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dispatchEvent);

        try
        {
            if (dispatchEvent.ParsedEvent is DiscordGuildCreateEvent guildCreate && !string.IsNullOrWhiteSpace(guildCreate.Id))
            {
                if (!string.IsNullOrWhiteSpace(guildCreate.Name))
                {
                    this._guildNames[guildCreate.Id] = guildCreate.Name;
                }

                return;
            }

            if (dispatchEvent.ParsedEvent is DiscordGuildAuditLogEntryCreateEvent auditEntry)
            {
                this._auditLogService.RecordAuditLogEntry(auditEntry);
                return;
            }

            string? guildId = ExtractGuildId(dispatchEvent.ParsedEvent);
            (Guid WorkspaceId, PlatformRole Role)? target = await this
                .ResolveDispatchTargetAsync(knownWorkspaceId, guildId, cancellationToken)
                .ConfigureAwait(false);

            if (target is null)
            {
                return;
            }

            Guid workspaceId = target.Value.WorkspaceId;
            PlatformEventOrigin origin = target.Value.Role == PlatformRole.Primary
                ? PlatformEventOrigin.Primary
                : PlatformEventOrigin.Addon;

            if (this._shardRouter is not null && !this._shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))
            {
                return;
            }

            switch (dispatchEvent.EventName)
            {
                case "INTERACTION_CREATE" when dispatchEvent.ParsedEvent is DiscordInteraction interaction:
                    await this._interactionRouter.HandleInteractionAsync(workspaceId, interaction, cancellationToken).ConfigureAwait(false);
                    break;

                case "MESSAGE_CREATE" when dispatchEvent.ParsedEvent is DiscordMessage createdMsg:
                    await this.HandleMessageCreateAsync(workspaceId, createdMsg, cancellationToken).ConfigureAwait(false);
                    break;

                case "MESSAGE_UPDATE" when dispatchEvent.ParsedEvent is DiscordMessage updatedMsg:
                    await this.HandleMessageUpdateAsync(workspaceId, origin, updatedMsg, cancellationToken).ConfigureAwait(false);
                    break;

                case "MESSAGE_DELETE" when dispatchEvent.ParsedEvent is DiscordMessageDeleteEvent deleteEvent:
                    await this.HandleMessageDeleteAsync(workspaceId, origin, deleteEvent, cancellationToken).ConfigureAwait(false);
                    break;

                case "MESSAGE_DELETE_BULK" when dispatchEvent.ParsedEvent is DiscordMessageDeleteBulkEvent bulkEvent:
                    await this.HandleMessageBulkDeleteAsync(workspaceId, origin, bulkEvent, cancellationToken).ConfigureAwait(false);
                    break;

                case "GUILD_MEMBER_ADD" when dispatchEvent.ParsedEvent is DiscordGuildMemberEvent memberAdded:
                    await this.HandleGuildMemberAddedAsync(workspaceId, origin, memberAdded, cancellationToken).ConfigureAwait(false);
                    break;

                case "GUILD_MEMBER_REMOVE" when dispatchEvent.ParsedEvent is DiscordGuildMemberRemoveEvent memberRemoved:
                    await this.HandleGuildMemberRemovedAsync(workspaceId, origin, memberRemoved, cancellationToken).ConfigureAwait(false);
                    break;

                case "GUILD_MEMBER_UPDATE" when dispatchEvent.ParsedEvent is DiscordGuildMemberUpdateEvent memberUpdated:
                    await this.HandleGuildMemberUpdatedAsync(workspaceId, origin, memberUpdated, cancellationToken).ConfigureAwait(false);
                    break;

                case "MESSAGE_REACTION_ADD" when dispatchEvent.ParsedEvent is DiscordMessageReactionAddEvent reactionAdded:
                    await this.HandleReactionChangedAsync(workspaceId, origin, reactionAdded.GuildId, reactionAdded.ChannelId, reactionAdded.MessageId, reactionAdded.UserId, reactionAdded.Emoji, added: true, cancellationToken).ConfigureAwait(false);
                    break;

                case "MESSAGE_REACTION_REMOVE" when dispatchEvent.ParsedEvent is DiscordMessageReactionRemoveEvent reactionRemoved:
                    await this.HandleReactionChangedAsync(workspaceId, origin, reactionRemoved.GuildId, reactionRemoved.ChannelId, reactionRemoved.MessageId, reactionRemoved.UserId, reactionRemoved.Emoji, added: false, cancellationToken).ConfigureAwait(false);
                    break;

                case "THREAD_CREATE" when dispatchEvent.ParsedEvent is DiscordChannel threadCreated:
                    await this.EmitNormalizedTriggerAsync(
                        workspaceId,
                        origin,
                        DiscordTriggerIds.ThreadCreated,
                        threadCreated.Id ?? string.Empty,
                        threadCreated.Name ?? "thread",
                        threadCreated.Id ?? Guid.NewGuid().ToString("N"),
                        threadCreated.OwnerId,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["guild_id"] = threadCreated.GuildId ?? string.Empty,
                            ["channel_id"] = threadCreated.Id ?? string.Empty,
                            ["parent_id"] = threadCreated.ParentId ?? string.Empty,
                            ["thread_name"] = threadCreated.Name ?? string.Empty,
                            ["owner_id"] = threadCreated.OwnerId ?? string.Empty,
                        },
                        cancellationToken).ConfigureAwait(false);
                    break;

                case "VOICE_STATE_UPDATE" when dispatchEvent.ParsedEvent is DiscordVoiceState voiceState:
                    await this.EmitNormalizedTriggerAsync(
                        workspaceId,
                        origin,
                        DiscordTriggerIds.VoiceStateUpdated,
                        voiceState.ChannelId ?? string.Empty,
                        voiceState.GuildId ?? "discord",
                        $"{voiceState.SessionId ?? "voice"}:{voiceState.UserId}",
                        voiceState.UserId,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["guild_id"] = voiceState.GuildId ?? string.Empty,
                            ["channel_id"] = voiceState.ChannelId ?? string.Empty,
                            ["user_id"] = voiceState.UserId ?? string.Empty,
                            ["self_mute"] = voiceState.SelfMute == true ? "true" : "false",
                            ["self_deaf"] = voiceState.SelfDeaf == true ? "true" : "false",
                        },
                        cancellationToken).ConfigureAwait(false);
                    break;

                case "AUTO_MODERATION_ACTION_EXECUTION" when dispatchEvent.ParsedEvent is DiscordAutoModerationActionExecutionEvent autoModEvent:
                    _ = await this._communityAutomation.IngestAutoModExecutionAsync(workspaceId, autoModEvent, cancellationToken).ConfigureAwait(false);
                    break;

                default:
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogDispatchError(this._logger, dispatchEvent.EventName ?? "(unknown)", ex);
        }
    }

    /// <summary>
    /// Computes the Gateway intents and <c>MessageContent</c> opt-in flag for <paramref name="workspaceId"/>
    /// without ever requesting <see cref="DiscordGatewayIntents.GuildPresences"/>.
    /// </summary>
    internal async ValueTask<(DiscordGatewayIntents Intents, bool AllowMessageContent)> ComputeWorkspaceIntentsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        DiscordModerationConfig modConfig = await this._communityAutomation
            .GetModerationConfigAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        bool cacheAllowed;
        AsyncServiceScope? scope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IPermissionService? permissionService = this._permissionService
                ?? scope?.ServiceProvider.GetService<IPermissionService>();

            cacheAllowed = permissionService is not null
                && await permissionService
                    .IsAllowedAsync(workspaceId, _workspaceSystemActor, BuiltInPermissionKeys.FeatureDiscordMessageCache, cancellationToken)
                    .ConfigureAwait(false);
        }
        finally
        {
            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        bool needsMessageContent = this._pluginOptions.AllowMessageContentIntentByDefault
            || modConfig.Enabled
            || cacheAllowed;

        DiscordGatewayIntents intents = _baseIntents;
        if (needsMessageContent)
        {
            intents |= DiscordGatewayIntents.MessageContent;
        }

        // Enforce strict prohibition of GuildPresences.
        intents &= ~DiscordGatewayIntents.GuildPresences;
        return (intents, needsMessageContent);
    }

    #endregion Internal Dispatch Routing

    #region Private Event Handlers

    /// <summary>
    /// Handles an inbound <c>MESSAGE_CREATE</c> event across cache, moderation/sticky automation,
    /// chat relay, and core <see cref="IInboundChatMessageIngress"/>.
    /// </summary>
    private async ValueTask HandleMessageCreateAsync(
        Guid workspaceId,
        DiscordMessage message,
        CancellationToken cancellationToken)
    {
        DiscordAuditLogConfig auditConfig = await this._auditLogService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        _ = await this._messageCache
            .CacheMessageAsync(workspaceId, message, auditConfig.ExcludedCacheChannelIds, cancellationToken)
            .ConfigureAwait(false);

        if (message.Author?.Bot == true || !string.IsNullOrWhiteSpace(message.WebhookId))
        {
            return;
        }

        string userId = message.Author?.Id ?? string.Empty;
        string username = message.Author?.Username ?? userId;
        string displayName = message.Member?.Nick ?? message.Author?.GlobalName ?? username;

        PlatformUserDesignations designations = await this._roleMappingService
            .SyncMemberDesignationsAsync(
                workspaceId,
                userId,
                username,
                message.Member?.Roles,
                message.Member?.Permissions ?? DiscordPermissions.None,
                isGuildOwner: false,
                cancellationToken)
            .ConfigureAwait(false);

        bool deleted = await this._communityAutomation
            .ProcessMessageCreatedAsync(workspaceId, message, designations, cancellationToken)
            .ConfigureAwait(false);

        if (deleted)
        {
            return;
        }

        if (this._chatRelayService is not null)
        {
            _ = await this._chatRelayService
                .RelayDiscordMessageToStreamAsync(workspaceId, message, designations, cancellationToken)
                .ConfigureAwait(false);
        }

        IInboundChatMessageIngress? inboundIngress = this._inboundIngress
            ?? this._serviceProvider?.GetService<IInboundChatMessageIngress>();
        if (inboundIngress is not null && !string.IsNullOrWhiteSpace(message.Content))
        {
            ChatUser sender = new(_discordPlatformId, userId, username, displayName, designations);
            ChatChannel channel = new(workspaceId, _discordPlatformId, message.ChannelId ?? string.Empty, message.GuildId ?? "discord");
            ChatMessage inbound = new(
                WorkspaceId: workspaceId,
                PlatformId: _discordPlatformId,
                MessageId: message.Id ?? string.Empty,
                Sender: sender,
                Channel: channel,
                RawText: message.Content,
                ReceivedAtUtc: message.Timestamp ?? this._timeProvider.GetUtcNow(),
                ReplyToMessageId: message.MessageReference?.MessageId);

            await inboundIngress.ProcessInboundMessageAsync(inbound, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles a <c>MESSAGE_UPDATE</c> dispatch across message cache, audit log, and <c>discord.message.edited</c>.
    /// </summary>
    private async ValueTask HandleMessageUpdateAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        DiscordMessage updatedMsg,
        CancellationToken cancellationToken)
    {
        DiscordAuditLogConfig auditConfig = await this._auditLogService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        CachedDiscordMessage? previous = await this._messageCache
            .UpdateAndGetPreviousAsync(workspaceId, updatedMsg, auditConfig.ExcludedCacheChannelIds, cancellationToken)
            .ConfigureAwait(false);

        await this._auditLogService.LogMessageEditedAsync(workspaceId, updatedMsg, previous, cancellationToken).ConfigureAwait(false);

        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            DiscordTriggerIds.MessageEdited,
            updatedMsg.ChannelId ?? string.Empty,
            updatedMsg.GuildId ?? "discord",
            updatedMsg.Id ?? Guid.NewGuid().ToString("N"),
            updatedMsg.Author?.Id ?? previous?.AuthorId,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = updatedMsg.GuildId ?? string.Empty,
                ["channel_id"] = updatedMsg.ChannelId ?? string.Empty,
                ["message_id"] = updatedMsg.Id ?? string.Empty,
                ["user_id"] = updatedMsg.Author?.Id ?? previous?.AuthorId ?? string.Empty,
                ["previous_content"] = previous?.Content ?? string.Empty,
                ["content"] = updatedMsg.Content ?? string.Empty,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a <c>MESSAGE_DELETE</c> dispatch across message cache, audit log, and <c>discord.message.deleted</c>.
    /// </summary>
    private async ValueTask HandleMessageDeleteAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        DiscordMessageDeleteEvent deleteEvent,
        CancellationToken cancellationToken)
    {
        CachedDiscordMessage? peeked = !string.IsNullOrWhiteSpace(deleteEvent.Id)
            ? this._messageCache.TryGetMessage(workspaceId, deleteEvent.Id)
            : null;

        await this._auditLogService.LogMessageDeletedAsync(workspaceId, deleteEvent, cancellationToken).ConfigureAwait(false);

        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            DiscordTriggerIds.MessageDeleted,
            deleteEvent.ChannelId ?? string.Empty,
            deleteEvent.GuildId ?? "discord",
            deleteEvent.Id ?? Guid.NewGuid().ToString("N"),
            peeked?.AuthorId,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = deleteEvent.GuildId ?? string.Empty,
                ["channel_id"] = deleteEvent.ChannelId ?? string.Empty,
                ["message_id"] = deleteEvent.Id ?? string.Empty,
                ["user_id"] = peeked?.AuthorId ?? string.Empty,
                ["cached_content"] = peeked?.Content ?? string.Empty,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a <c>MESSAGE_DELETE_BULK</c> dispatch across message cache, audit log, and <c>discord.message.bulk_deleted</c>.
    /// </summary>
    private async ValueTask HandleMessageBulkDeleteAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        DiscordMessageDeleteBulkEvent bulkEvent,
        CancellationToken cancellationToken)
    {
        await this._auditLogService.LogBulkMessageDeletedAsync(workspaceId, bulkEvent, cancellationToken).ConfigureAwait(false);

        int count = bulkEvent.Ids?.Count ?? 0;
        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            DiscordTriggerIds.MessageBulkDeleted,
            bulkEvent.ChannelId ?? string.Empty,
            bulkEvent.GuildId ?? "discord",
            bulkEvent.Ids is { Count: > 0 } ? bulkEvent.Ids[0] : Guid.NewGuid().ToString("N"),
            actorUserId: null,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = bulkEvent.GuildId ?? string.Empty,
                ["channel_id"] = bulkEvent.ChannelId ?? string.Empty,
                ["deleted_count"] = count.ToString(CultureInfo.InvariantCulture),
                ["message_ids"] = bulkEvent.Ids is not null ? string.Join(',', bulkEvent.Ids) : string.Empty,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a <c>GUILD_MEMBER_ADD</c> dispatch across welcome automation, audit log, and <c>discord.member.joined</c>.
    /// </summary>
    private async ValueTask HandleGuildMemberAddedAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        DiscordGuildMemberEvent memberAdded,
        CancellationToken cancellationToken)
    {
        string? guildName = this.GetCachedGuildName(memberAdded.GuildId);
        await this._communityAutomation.HandleMemberJoinedAsync(workspaceId, memberAdded, guildName, cancellationToken).ConfigureAwait(false);
        await this._auditLogService
            .LogMemberEventAsync(workspaceId, "Member Joined", memberAdded.User?.Id, memberAdded.User?.Username, $"Joined guild `{memberAdded.GuildId}`.", isRemoval: false, cancellationToken)
            .ConfigureAwait(false);

        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            DiscordTriggerIds.MemberJoined,
            memberAdded.GuildId ?? string.Empty,
            guildName ?? memberAdded.GuildId ?? "discord",
            $"join:{memberAdded.User?.Id}:{this._timeProvider.GetUtcNow().ToUnixTimeMilliseconds()}",
            memberAdded.User?.Id,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = memberAdded.GuildId ?? string.Empty,
                ["user_id"] = memberAdded.User?.Id ?? string.Empty,
                ["username"] = memberAdded.User?.Username ?? string.Empty,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a <c>GUILD_MEMBER_REMOVE</c> dispatch across leave automation, audit log, and <c>discord.member.left</c>.
    /// </summary>
    private async ValueTask HandleGuildMemberRemovedAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        DiscordGuildMemberRemoveEvent memberRemoved,
        CancellationToken cancellationToken)
    {
        string? guildName = this.GetCachedGuildName(memberRemoved.GuildId);
        await this._communityAutomation.HandleMemberLeftAsync(workspaceId, memberRemoved, guildName, cancellationToken).ConfigureAwait(false);
        await this._auditLogService
            .LogMemberEventAsync(workspaceId, "Member Left", memberRemoved.User?.Id, memberRemoved.User?.Username, $"Left or removed from guild `{memberRemoved.GuildId}`.", isRemoval: true, cancellationToken)
            .ConfigureAwait(false);

        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            DiscordTriggerIds.MemberLeft,
            memberRemoved.GuildId ?? string.Empty,
            guildName ?? memberRemoved.GuildId ?? "discord",
            $"leave:{memberRemoved.User?.Id}:{this._timeProvider.GetUtcNow().ToUnixTimeMilliseconds()}",
            memberRemoved.User?.Id,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = memberRemoved.GuildId ?? string.Empty,
                ["user_id"] = memberRemoved.User?.Id ?? string.Empty,
                ["username"] = memberRemoved.User?.Username ?? string.Empty,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a <c>GUILD_MEMBER_UPDATE</c> dispatch across role roster sync, audit log, and <c>discord.member.role_changed</c>.
    /// </summary>
    private async ValueTask HandleGuildMemberUpdatedAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        DiscordGuildMemberUpdateEvent memberUpdated,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(memberUpdated.User?.Id))
        {
            _ = await this._roleMappingService
                .SyncMemberDesignationsAsync(
                    workspaceId,
                    memberUpdated.User.Id,
                    memberUpdated.User.Username,
                    memberUpdated.Roles,
                    DiscordPermissions.None,
                    isGuildOwner: false,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        string roleList = memberUpdated.Roles is not null ? string.Join(',', memberUpdated.Roles) : string.Empty;
        await this._auditLogService
            .LogMemberEventAsync(workspaceId, "Member Updated", memberUpdated.User?.Id, memberUpdated.User?.Username, $"Roles: {roleList}", isRemoval: false, cancellationToken)
            .ConfigureAwait(false);

        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            DiscordTriggerIds.MemberRoleChanged,
            memberUpdated.GuildId ?? string.Empty,
            memberUpdated.GuildId ?? "discord",
            $"role:{memberUpdated.User?.Id}:{this._timeProvider.GetUtcNow().ToUnixTimeMilliseconds()}",
            memberUpdated.User?.Id,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = memberUpdated.GuildId ?? string.Empty,
                ["user_id"] = memberUpdated.User?.Id ?? string.Empty,
                ["username"] = memberUpdated.User?.Username ?? string.Empty,
                ["role_ids"] = roleList,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a <c>MESSAGE_REACTION_ADD</c> or <c>MESSAGE_REACTION_REMOVE</c> dispatch across reaction role panels
    /// and <c>discord.reaction.added</c> / <c>discord.reaction.removed</c>.
    /// </summary>
    private async ValueTask HandleReactionChangedAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        string? guildId,
        string? channelId,
        string? messageId,
        string? userId,
        DiscordEmoji? emoji,
        bool added,
        CancellationToken cancellationToken)
    {
        string emojiText = emoji?.Id is not null
            ? $"{emoji.Name}:{emoji.Id}"
            : emoji?.Name ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(channelId)
            && !string.IsNullOrWhiteSpace(messageId)
            && !string.IsNullOrWhiteSpace(userId)
            && !string.IsNullOrWhiteSpace(emojiText))
        {
            _ = await this._rolePanelService
                .TryHandleReactionAsync(workspaceId, channelId, messageId, userId, emojiText, added, cancellationToken)
                .ConfigureAwait(false);
        }

        string triggerId = added ? DiscordTriggerIds.ReactionAdded : DiscordTriggerIds.ReactionRemoved;
        await this.EmitNormalizedTriggerAsync(
            workspaceId,
            origin,
            triggerId,
            channelId ?? string.Empty,
            guildId ?? "discord",
            $"react:{messageId}:{userId}:{emojiText}:{(added ? "add" : "rem")}",
            userId,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = guildId ?? string.Empty,
                ["channel_id"] = channelId ?? string.Empty,
                ["message_id"] = messageId ?? string.Empty,
                ["user_id"] = userId ?? string.Empty,
                ["emoji"] = emojiText,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a normalized Discord event to <see cref="IPlatformEventCoordinator"/> if registered.
    /// </summary>
    private async ValueTask EmitNormalizedTriggerAsync(
        Guid workspaceId,
        PlatformEventOrigin origin,
        string triggerId,
        string channelId,
        string channelLogin,
        string messageId,
        string? actorUserId,
        IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken)
    {
        IPlatformEventCoordinator? eventCoordinator = this._eventCoordinator
            ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();
        if (eventCoordinator is null)
        {
            return;
        }

        NormalizedPlatformEvent normalized = new(
            WorkspaceId: workspaceId,
            PlatformId: _discordPlatformId,
            PlatformOrigin: origin,
            ChannelId: channelId,
            ChannelLogin: channelLogin,
            MessageId: messageId,
            EventType: triggerId,
            ActorUserId: actorUserId,
            OccurredAtUtc: this._timeProvider.GetUtcNow(),
            Metadata: metadata);

        _ = await eventCoordinator.ProcessEventAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    #endregion Private Event Handlers

    #region Private Helpers

    /// <summary>
    /// Resolves the target workspace and platform role for a Gateway dispatch event.
    /// </summary>
    private async ValueTask<(Guid WorkspaceId, PlatformRole Role)?> ResolveDispatchTargetAsync(
        Guid? knownWorkspaceId,
        string? guildId,
        CancellationToken cancellationToken)
    {
        if (knownWorkspaceId.HasValue && knownWorkspaceId.Value != Guid.Empty)
        {
            if (!string.IsNullOrWhiteSpace(guildId))
            {
                WorkspacePlatformAttachment? bound = await this._platformRegistry
                    .FindWorkspaceByChannelAsync(_discordPlatformId, guildId, cancellationToken)
                    .ConfigureAwait(false);
                if (bound is not null && bound.WorkspaceId == knownWorkspaceId.Value)
                {
                    return (bound.WorkspaceId, bound.Role);
                }
            }

            return (knownWorkspaceId.Value, PlatformRole.Primary);
        }

        if (string.IsNullOrWhiteSpace(guildId))
        {
            return null;
        }

        WorkspacePlatformAttachment? attachment = await this._platformRegistry
            .FindWorkspaceByChannelAsync(_discordPlatformId, guildId, cancellationToken)
            .ConfigureAwait(false);

        return attachment is null ? null : (attachment.WorkspaceId, attachment.Role);
    }

    /// <summary>
    /// Extracts the <c>guild_id</c> snowflake from a strongly typed Gateway dispatch payload.
    /// </summary>
    private static string? ExtractGuildId(object? parsedEvent) => parsedEvent switch
    {
        DiscordInteraction interaction => interaction.GuildId ?? interaction.Data?.GuildId,
        DiscordMessage msg => msg.GuildId,
        DiscordMessageDeleteEvent del => del.GuildId,
        DiscordMessageDeleteBulkEvent bulk => bulk.GuildId,
        DiscordGuildMemberEvent memberAdd => memberAdd.GuildId,
        DiscordGuildMemberRemoveEvent memberRemove => memberRemove.GuildId,
        DiscordGuildMemberUpdateEvent memberUpdate => memberUpdate.GuildId,
        DiscordMessageReactionAddEvent reactAdd => reactAdd.GuildId,
        DiscordMessageReactionRemoveEvent reactRemove => reactRemove.GuildId,
        DiscordChannel channel => channel.GuildId,
        DiscordVoiceState voice => voice.GuildId,
        DiscordAutoModerationActionExecutionEvent autoMod => autoMod.GuildId,
        DiscordGuildCreateEvent guildCreate => guildCreate.Id,
        _ => null,
    };

    /// <summary>
    /// Resolves the Gateway WebSocket URI for custom bot sessions.
    /// </summary>
    private async ValueTask<Uri> ResolveGatewayUriAsync(
        DiscordWorkspaceSessionLease lease,
        CancellationToken cancellationToken)
    {
        if (this._endpoints.GatewayUri is not null)
        {
            return this._endpoints.GatewayUri;
        }

        DiscordGatewayBotInfo info = await lease.RestClient
            .GetGatewayBotAsync(lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        return info.Url ?? new Uri("wss://gateway.discord.gg/");
    }

    /// <summary>
    /// Resolves the Gateway WebSocket URI and shard count for the shared root bot coordinator.
    /// </summary>
    private async ValueTask<(Uri GatewayUri, int NumShards)> ResolveGatewayTopologyAsync(
        DiscordWorkspaceSessionLease lease,
        CancellationToken cancellationToken)
    {
        if (this._endpoints.GatewayUri is not null)
        {
            int fallbackShards = Math.Max(1, this._nodeTopology?.TotalShards ?? 1);
            return (this._endpoints.GatewayUri, fallbackShards);
        }

        DiscordGatewayBotInfo info = await lease.RestClient
            .GetGatewayBotAsync(lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        Uri uri = info.Url ?? new Uri("wss://gateway.discord.gg/");
        int shards = Math.Max(1, this._nodeTopology?.TotalShards ?? info.Shards ?? 1);
        return (uri, shards);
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

    #endregion Private Helpers

    #region Logging

    /// <summary>
    /// Logs a debug message when skipping Gateway connection on a non-source cluster node.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping Discord Gateway connection for workspace {WorkspaceId} because node mode {NodeMode} does not run platform sources.")]
    private static partial void LogSkippingGatewayNonSourceNode(ILogger logger, Guid workspaceId, NodeMode nodeMode);

    /// <summary>
    /// Logs a warning when handling a Gateway dispatch event throws an unexpected exception.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Unhandled exception processing Discord Gateway event '{EventName}'.")]
    private static partial void LogDispatchError(ILogger logger, string eventName, Exception exception);

    #endregion Logging
}
