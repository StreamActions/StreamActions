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
public sealed partial class DiscordChatPlatform : IChatPlatform, IPlatformShardParticipant, IAsyncDisposable
{
    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Scope key used for shared root bot Gateway shard leases in <see cref="IPlatformShardLeaseStore"/>.
    /// </summary>
    private const string _rootScopeKey = "root";

    /// <summary>
    /// Partition role name governing dynamic custom bot ownership transitions.
    /// </summary>
    private const string _sourcePartitionRole = "source";

    /// <summary>
    /// Relative load score weight assigned to each owned shared root bot Gateway shard.
    /// </summary>
    private const double _rootShardLoadWeight = 1.0d;

    /// <summary>
    /// Relative load score weight assigned to each active custom bot Gateway coordinator.
    /// </summary>
    private const double _customBotLoadWeight = 1.0d;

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
    /// Optional platform shard lease store coordinating shared root bot Gateway shards across source nodes.
    /// </summary>
    private readonly IPlatformShardLeaseStore? _platformShardLeaseStore;

    /// <summary>
    /// Optional dynamic partition lease coordinator governing custom bot workspace ownership transitions.
    /// </summary>
    private readonly IPartitionLeaseCoordinator? _partitionLeaseCoordinator;

    /// <summary>
    /// Lock guarding lazy resolution and subscription to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/>.
    /// </summary>
    private readonly Lock _subscriptionLock = new();

    /// <summary>
    /// Partition lease coordinator instance currently subscribed to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/>.
    /// </summary>
    private IPartitionLeaseCoordinator? _subscribedLeaseCoordinator;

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
    /// Desired custom bot workspace identifiers tracked while dynamic partition leasing is active.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _desiredCustomBotWorkspaces = new();

    /// <summary>
    /// Owned shared root bot Gateway shard indices mapped to their active fencing tokens.
    /// </summary>
    private readonly Dictionary<int, long> _ownedRootShardFencingTokens = [];

    /// <summary>
    /// Cached guild display names observed from <c>GUILD_CREATE</c> dispatches.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _guildNames = new(StringComparer.Ordinal);

    /// <summary>
    /// Synchronization lock protecting shared root bot Gateway coordinator and shard lease lifecycle.
    /// </summary>
    private readonly SemaphoreSlim _gatewayLock = new(1, 1);

    /// <summary>
    /// Synchronization gate serializing dynamic partition ownership rebalance transitions.
    /// </summary>
    private readonly SemaphoreSlim _rebalanceGate = new(1, 1);

    /// <summary>
    /// Cancellation source signaled during <see cref="DisposeAsync"/> to abort pending rebalance operations.
    /// </summary>
    private readonly CancellationTokenSource _disposeCts = new();

    /// <summary>
    /// Stored event handler delegate subscribed to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/>.
    /// </summary>
    private EventHandler<PartitionOwnershipChangedEventArgs>? _ownershipChangedHandler;

    /// <summary>
    /// Shared coordinated Gateway shard coordinator used by the root bot token.
    /// </summary>
    private DiscordGatewayShardCoordinator? _rootBotCoordinator;

    /// <summary>
    /// Bot token currently used by <see cref="_rootBotCoordinator"/>.
    /// </summary>
    private string? _rootBotToken;

    /// <summary>
    /// Gateway WebSocket URI currently configured for <see cref="_rootBotCoordinator"/>.
    /// </summary>
    private Uri? _rootGatewayUri;

    /// <summary>
    /// Global shard count currently configured for the shared root bot Gateway topology.
    /// </summary>
    private int _rootNumShards;

    /// <summary>
    /// Gateway intents currently configured for <see cref="_rootBotCoordinator"/>.
    /// </summary>
    private DiscordGatewayIntents _rootIntents = _baseIntents;

    /// <summary>
    /// Whether the <c>MessageContent</c> intent is currently enabled for <see cref="_rootBotCoordinator"/>.
    /// </summary>
    private bool _rootAllowMessageContent;

    /// <summary>
    /// Whether <see cref="PrepareForDrainAsync"/> has marked this node as draining.
    /// </summary>
    private bool _isDraining;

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
    /// <param name="platformShardLeaseStore">Optional platform shard lease store for shared root bot sharding.</param>
    /// <param name="partitionLeaseCoordinator">Optional dynamic partition lease coordinator for custom bot ownership transitions.</param>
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
        ILogger<DiscordChatPlatform>? logger = null,
        IPlatformShardLeaseStore? platformShardLeaseStore = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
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
        this._platformShardLeaseStore = platformShardLeaseStore;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;

        this.SubscribeOwnershipChanged();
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
        ILogger<DiscordChatPlatform>? logger = null,
        IPlatformShardLeaseStore? platformShardLeaseStore = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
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
        this._platformShardLeaseStore = platformShardLeaseStore;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;

        this.SubscribeOwnershipChanged();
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
        | PlatformCapabilities.Moderation
        | PlatformCapabilities.PlatformManagedSharding;

    /// <inheritdoc/>
    public bool SupportsDynamicShardScaling => false;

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
            if (isCustomBot)
            {
                this.EnsureOwnershipChangedSubscribed();
                if (this.UsesDynamicLeasing)
                {
                    _ = this._desiredCustomBotWorkspaces.TryAdd(workspaceId, 0);
                }

                IWorkspaceShardRouter? shardRouter = this.ResolveShardRouter();
                if (shardRouter is not null && !shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))
                {
                    return;
                }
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
                        await this
                            .StartCustomBotCoordinatorLockedAsync(workspaceId, lease.BotToken, gatewayUri, intents, allowMessageContent, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else
                {
                    bool tokenChanged = !string.Equals(this._rootBotToken, lease.BotToken, StringComparison.Ordinal);
                    if (this._rootBotCoordinator is null || tokenChanged)
                    {
                        (Uri gatewayUri, int numShards) = await this.ResolveGatewayTopologyAsync(lease, cancellationToken).ConfigureAwait(false);
                        this._rootBotToken = lease.BotToken;
                        this._rootGatewayUri = gatewayUri;
                        this._rootNumShards = numShards;
                        this._rootIntents = intents;
                        this._rootAllowMessageContent = allowMessageContent;
                        this._connectedWorkspaces[workspaceId] = false;

                        if (this._platformShardLeaseStore is not null && this._nodeTopology is { Mode: NodeMode.Source })
                        {
                            IReadOnlyList<ActiveSourceNodeInfo> activeNodes = await this._platformShardLeaseStore
                                .GetActiveSourceNodesAsync(cancellationToken)
                                .ConfigureAwait(false);
                            bool isLeader = await this._platformShardLeaseStore
                                .IsSourceLeaderAsync(cancellationToken)
                                .ConfigureAwait(false);

                            PlatformShardReconcileContext context = new(
                                this._nodeTopology.InstanceId,
                                isLeader,
                                this._isDraining,
                                activeNodes,
                                WorkspaceThreshold: 1,
                                PublicWebhookBaseUrl: null);

                            if (this.ShouldCoordinateRootShards(context, numShards))
                            {
                                if (activeNodes.Count > 0)
                                {
                                    await this.ReconcileRootBotShardsLockedAsync(context, numShards, tokenChanged, cancellationToken).ConfigureAwait(false);
                                }
                                else if (this._ownedRootShardFencingTokens.Count > 0)
                                {
                                    int[] existingOwnedShards = [.. this._ownedRootShardFencingTokens.Keys.Order()];
                                    await this.SwapRootCoordinatorIfChangedLockedAsync(numShards, existingOwnedShards, tokenChanged, cancellationToken).ConfigureAwait(false);
                                }
                            }
                            else
                            {
                                await this.SwapRootCoordinatorIfChangedLockedAsync(numShards, ownedShardIds: null, tokenChanged, cancellationToken).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            await this.SwapRootCoordinatorIfChangedLockedAsync(numShards, ownedShardIds: null, tokenChanged, cancellationToken).ConfigureAwait(false);
                        }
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

        _ = this._desiredCustomBotWorkspaces.TryRemove(workspaceId, out _);

        await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.StopCustomBotCoordinatorLockedAsync(workspaceId, cancellationToken).ConfigureAwait(false);

            bool anySharedWorkspacesRemaining = this._connectedWorkspaces.Values.Any(static isCustom => !isCustom);
            if (!anySharedWorkspacesRemaining)
            {
                await this.StopAndReleaseRootCoordinatorLockedAsync(cancellationToken).ConfigureAwait(false);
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
        int numShards = this._rootBotCoordinator?.NumShards ?? this.ResolveConfiguredTotalShards();
        return DiscordSnowflake.ComputeShardId(guildId, numShards);
    }

    /// <inheritdoc/>
    public async ValueTask ReconcileShardsAsync(
        PlatformShardReconcileContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (Volatile.Read(ref this._disposed) != 0 || this._platformShardLeaseStore is null)
        {
            return;
        }

        this.EnsureOwnershipChangedSubscribed();

        await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            int numShards = this.ResolveConfiguredTotalShards();
            if (!this.ShouldCoordinateRootShards(context, numShards) && this._ownedRootShardFencingTokens.Count == 0)
            {
                return;
            }

            await this.ReconcileRootBotShardsLockedAsync(context, numShards, forceRestart: false, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = this._gatewayLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask PrepareForDrainAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this._isDraining = true;
            if (this._platformShardLeaseStore is null)
            {
                return;
            }

            int[] shardIds = this._ownedRootShardFencingTokens.Count > 0
                ? [.. this._ownedRootShardFencingTokens.Keys.Order()]
                : this._rootBotCoordinator is not null
                    ? [.. this._rootBotCoordinator.OwnedShardIds]
                    : [];

            foreach (int shardId in shardIds)
            {
                _ = await this._platformShardLeaseStore
                    .MarkShardHandingOffAsync(_discordPlatformId, _rootScopeKey, shardId, pendingOwnerInstanceId: null, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._gatewayLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return 0.0d;
        }

        int customBotCount = this._customBotCoordinators.Count;
        int ownedRootShardCount;
        await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ownedRootShardCount = this._ownedRootShardFencingTokens.Count > 0
                ? this._ownedRootShardFencingTokens.Count
                : this._rootBotCoordinator?.OwnedShardIds.Count ?? 0;
        }
        finally
        {
            _ = this._gatewayLock.Release();
        }

        return (ownedRootShardCount * _rootShardLoadWeight) + (customBotCount * _customBotLoadWeight);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.UnsubscribeOwnershipChanged();
        await this._disposeCts.CancelAsync().ConfigureAwait(false);

        await this._rebalanceGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await this._gatewayLock.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (DiscordGatewayShardCoordinator coordinator in this._customBotCoordinators.Values)
                {
                    await coordinator.StopAllAsync().ConfigureAwait(false);
                    await coordinator.DisposeAsync().ConfigureAwait(false);
                }

                this._customBotCoordinators.Clear();
                this._desiredCustomBotWorkspaces.Clear();

                if (this._rootBotCoordinator is not null)
                {
                    await this._rootBotCoordinator.StopAllAsync().ConfigureAwait(false);
                    await this._rootBotCoordinator.DisposeAsync().ConfigureAwait(false);
                    this._rootBotCoordinator = null;
                }

                this._rootBotToken = null;
                this._rootGatewayUri = null;
                this._rootNumShards = 0;
                this._ownedRootShardFencingTokens.Clear();
                this._connectedWorkspaces.Clear();
            }
            finally
            {
                _ = this._gatewayLock.Release();
                this._gatewayLock.Dispose();
            }
        }
        finally
        {
            _ = this._rebalanceGate.Release();
            this._rebalanceGate.Dispose();
            this._disposeCts.Dispose();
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

            // Shared root bot dispatches publish regardless of source workspace ownership so cluster sinks route by WorkspaceId.
            if (knownWorkspaceId.HasValue)
            {
                IWorkspaceShardRouter? shardRouter = this.ResolveShardRouter();
                if (shardRouter is not null && !shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))
                {
                    return;
                }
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
    /// Gets a value indicating whether dynamic partition lease rebalancing applies to custom bot sessions on this node.
    /// </summary>
    private bool UsesDynamicLeasing =>
        this.GetEffectivePartitionLeaseCoordinator() is { AssignmentMode: ShardAssignmentMode.DynamicLease }
        && (this._nodeTopology is null || this._nodeTopology.Mode == NodeMode.Source);

    /// <summary>
    /// Returns the injected or lazily resolved <see cref="IPartitionLeaseCoordinator"/> instance, if any.
    /// </summary>
    /// <returns>The active <see cref="IPartitionLeaseCoordinator"/>, or <see langword="null"/>.</returns>
    private IPartitionLeaseCoordinator? GetEffectivePartitionLeaseCoordinator()
    {
        if (this._partitionLeaseCoordinator is not null)
        {
            return this._partitionLeaseCoordinator;
        }

        lock (this._subscriptionLock)
        {
            return this._subscribedLeaseCoordinator;
        }
    }

    /// <summary>
    /// Returns the injected or lazily resolved <see cref="IWorkspaceShardRouter"/> instance, if any.
    /// </summary>
    /// <returns>The active <see cref="IWorkspaceShardRouter"/>, or <see langword="null"/>.</returns>
    private IWorkspaceShardRouter? ResolveShardRouter() =>
        this._shardRouter ?? this._serviceProvider?.GetService<IWorkspaceShardRouter>();

    /// <summary>
    /// Evaluates whether the local node runs platform sources.
    /// </summary>
    private bool IsNodeEligibleForSources() =>
        this._nodeTopology is null || this._nodeTopology.RunsPlatformSources;

    /// <summary>
    /// Determines whether shared root bot Gateway shard leasing should run for the specified <paramref name="context"/> and <paramref name="numShards"/>.
    /// </summary>
    /// <param name="context">The active shard reconciliation context.</param>
    /// <param name="numShards">The global shard count.</param>
    /// <returns><see langword="true"/> when coordinated shard leasing applies; otherwise, <see langword="false"/>.</returns>
    private bool ShouldCoordinateRootShards(PlatformShardReconcileContext context, int numShards) =>
        this._platformShardLeaseStore is not null
        && (context.ActiveSourceNodes.Count > 1
            || (this._nodeTopology is { Mode: NodeMode.Source } && numShards > 1));

    /// <summary>
    /// Resolves the global shard count from the active root bot topology or configured node topology.
    /// </summary>
    /// <returns>A positive shard count.</returns>
    private int ResolveConfiguredTotalShards() =>
        Math.Max(1, this._rootNumShards > 0 ? this._rootNumShards : this._nodeTopology?.TotalShards ?? 1);

    /// <summary>
    /// Subscribes to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> when explicitly injected and this node runs platform sources.
    /// </summary>
    private void SubscribeOwnershipChanged()
    {
        if (this._partitionLeaseCoordinator is null)
        {
            return;
        }

        this.EnsureOwnershipChangedSubscribed();
    }

    /// <summary>
    /// Lazily resolves <see cref="IPartitionLeaseCoordinator"/> when needed and attaches the ownership change handler once.
    /// </summary>
    private void EnsureOwnershipChangedSubscribed()
    {
        if (Volatile.Read(ref this._disposed) != 0 || !this.IsNodeEligibleForSources())
        {
            return;
        }

        IPartitionLeaseCoordinator? coordinator = this._partitionLeaseCoordinator
            ?? this._serviceProvider?.GetService<IPartitionLeaseCoordinator>();
        if (coordinator is null)
        {
            return;
        }

        lock (this._subscriptionLock)
        {
            if (this._ownershipChangedHandler is not null || Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            EventHandler<PartitionOwnershipChangedEventArgs> handler = this.OnLeaseOwnershipChanged;
            this._ownershipChangedHandler = handler;
            this._subscribedLeaseCoordinator = coordinator;
            coordinator.OwnershipChanged += handler;
        }
    }

    /// <summary>
    /// Unsubscribes any active <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> handler.
    /// </summary>
    private void UnsubscribeOwnershipChanged()
    {
        EventHandler<PartitionOwnershipChangedEventArgs>? handler;
        IPartitionLeaseCoordinator? coordinator;

        lock (this._subscriptionLock)
        {
            handler = this._ownershipChangedHandler;
            coordinator = this._subscribedLeaseCoordinator;
            this._ownershipChangedHandler = null;
            this._subscribedLeaseCoordinator = null;
        }

        if (handler is not null && coordinator is not null)
        {
            coordinator.OwnershipChanged -= handler;
        }
    }

    /// <summary>
    /// Handles <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> transitions for the <c>source</c> role.
    /// </summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The partition ownership transition details.</param>
    private void OnLeaseOwnershipChanged(object? sender, PartitionOwnershipChangedEventArgs args)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || !this.UsesDynamicLeasing
            || !string.Equals(args.Role, _sourcePartitionRole, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = this.RebalanceOwnershipAsync(args);
    }

    /// <summary>
    /// Serializes dynamic lease ownership transitions for custom bot workspaces on this source node.
    /// </summary>
    /// <param name="args">The partition ownership transition details.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous rebalance pass.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background rebalance transitions must not fault lease coordinator threads.")]
    private async Task RebalanceOwnershipAsync(PartitionOwnershipChangedEventArgs args)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        CancellationToken token;
        bool gateAcquired = false;
        try
        {
            token = this._disposeCts.Token;
            await this._rebalanceGate.WaitAsync(token).ConfigureAwait(false);
            gateAcquired = true;

            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            HashSet<int> releasedBuckets = [.. args.ReleasedBuckets];
            HashSet<int> acquiredBuckets = [.. args.AcquiredBuckets];
            Guid[] desiredWorkspaces = [.. this._desiredCustomBotWorkspaces.Keys];

            foreach (Guid workspaceId in desiredWorkspaces)
            {
                token.ThrowIfCancellationRequested();

                IWorkspaceShardRouter? shardRouter = this.ResolveShardRouter();
                int? bucketId = shardRouter?.GetShardForWorkspace(workspaceId);
                bool isReleased = bucketId.HasValue && releasedBuckets.Contains(bucketId.Value);
                bool isAcquired = bucketId.HasValue && acquiredBuckets.Contains(bucketId.Value);
                bool isOwned = shardRouter is null || shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId);

                if (isReleased || !isOwned)
                {
                    await this._gatewayLock.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        await this.StopCustomBotCoordinatorLockedAsync(workspaceId, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _ = this._gatewayLock.Release();
                    }
                }
                else if (isAcquired || !this._customBotCoordinators.ContainsKey(workspaceId))
                {
                    await this.ConnectCustomBotWorkspaceAsync(workspaceId, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (Volatile.Read(ref this._disposed) != 0)
        {
            // Normal shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Normal shutdown.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRebalanceFailed(this._logger, ex);
        }
        finally
        {
            if (gateAcquired)
            {
                _ = this._rebalanceGate.Release();
            }
        }
    }

    /// <summary>
    /// Connects a custom bot Gateway coordinator for <paramref name="workspaceId"/> when still desired and owned.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the connection operation.</returns>
    private async ValueTask ConnectCustomBotWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            if (!lease.IsCustomBotAccount)
            {
                return;
            }

            (DiscordGatewayIntents intents, bool allowMessageContent) = await this
                .ComputeWorkspaceIntentsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            Uri gatewayUri = await this.ResolveGatewayUriAsync(lease, cancellationToken).ConfigureAwait(false);

            await this._gatewayLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                IWorkspaceShardRouter? shardRouter = this.ResolveShardRouter();
                if (Volatile.Read(ref this._disposed) != 0
                    || !this._desiredCustomBotWorkspaces.ContainsKey(workspaceId)
                    || this._customBotCoordinators.ContainsKey(workspaceId)
                    || (shardRouter is not null && !shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId)))
                {
                    return;
                }

                await this
                    .StartCustomBotCoordinatorLockedAsync(workspaceId, lease.BotToken, gatewayUri, intents, allowMessageContent, cancellationToken)
                    .ConfigureAwait(false);
                this._connectedWorkspaces[workspaceId] = true;
            }
            finally
            {
                _ = this._gatewayLock.Release();
            }
        }
    }

    /// <summary>
    /// Starts and registers an isolated custom bot Gateway coordinator while <see cref="_gatewayLock"/> is held.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="botToken">The custom bot token.</param>
    /// <param name="gatewayUri">The Discord Gateway WebSocket URI.</param>
    /// <param name="intents">The computed Gateway intents.</param>
    /// <param name="allowMessageContent">Whether the <c>MessageContent</c> intent is enabled.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the startup operation.</returns>
    private async ValueTask StartCustomBotCoordinatorLockedAsync(
        Guid workspaceId,
        string botToken,
        Uri gatewayUri,
        DiscordGatewayIntents intents,
        bool allowMessageContent,
        CancellationToken cancellationToken)
    {
        DiscordGatewayShardCoordinator coordinator = new(new DiscordGatewayShardOptions
        {
            Token = botToken,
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

    /// <summary>
    /// Stops, disposes, and removes any active custom bot coordinator for <paramref name="workspaceId"/> while <see cref="_gatewayLock"/> is held.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the stop operation.</returns>
    private async ValueTask StopCustomBotCoordinatorLockedAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        _ = this._connectedWorkspaces.TryRemove(workspaceId, out _);

        if (this._customBotCoordinators.TryRemove(workspaceId, out DiscordGatewayShardCoordinator? customCoordinator))
        {
            await customCoordinator.StopAllAsync(cancellationToken).ConfigureAwait(false);
            await customCoordinator.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stops and disposes the shared root bot coordinator and releases any leased root shards while <see cref="_gatewayLock"/> is held.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the stop and release operation.</returns>
    private async ValueTask StopAndReleaseRootCoordinatorLockedAsync(CancellationToken cancellationToken)
    {
        if (this._rootBotCoordinator is not null)
        {
            await this._rootBotCoordinator.StopAllAsync(cancellationToken).ConfigureAwait(false);
            await this._rootBotCoordinator.DisposeAsync().ConfigureAwait(false);
            this._rootBotCoordinator = null;
        }

        if (this._platformShardLeaseStore is not null && this._ownedRootShardFencingTokens.Count > 0)
        {
            foreach (int shardId in this._ownedRootShardFencingTokens.Keys)
            {
                await this._platformShardLeaseStore
                    .ReleaseShardLeaseAsync(_discordPlatformId, _rootScopeKey, shardId, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        this._ownedRootShardFencingTokens.Clear();
        this._rootBotToken = null;
        this._rootGatewayUri = null;
        this._rootNumShards = 0;
    }

    /// <summary>
    /// Reconciles shared root bot shard leases and updates <see cref="_rootBotCoordinator"/> while <see cref="_gatewayLock"/> is held.
    /// </summary>
    /// <param name="context">The active cluster shard reconciliation context.</param>
    /// <param name="numShards">The global shard count.</param>
    /// <param name="forceRestart">Whether to rebuild the coordinator even when the owned shard set is unchanged.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the reconciliation operation.</returns>
    private async ValueTask ReconcileRootBotShardsLockedAsync(
        PlatformShardReconcileContext context,
        int numShards,
        bool forceRestart,
        CancellationToken cancellationToken)
    {
        IPlatformShardLeaseStore leaseStore = this._platformShardLeaseStore!;
        if (context.IsSourceLeader)
        {
            await leaseStore
                .EnsureShardSlotsAsync(
                    _discordPlatformId,
                    _rootScopeKey,
                    externalCoordinatorId: null,
                    desiredShardCount: numShards,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        IReadOnlyList<PlatformShardLease> leases = await leaseStore
            .GetShardLeasesAsync(_discordPlatformId, _rootScopeKey, cancellationToken)
            .ConfigureAwait(false);

        HashSet<int> targetShards = ComputeTargetRootShardIds(numShards, context.CurrentInstanceId, context.ActiveSourceNodes);
        bool isDraining = context.IsCurrentNodeDraining || this._isDraining;
        Dictionary<int, long> nextOwnedTokens = [];

        foreach (PlatformShardLease lease in leases.OrderBy(static item => item.ShardIndex))
        {
            if (lease.ShardIndex < 0 || lease.ShardIndex >= numShards)
            {
                continue;
            }

            bool isOwnedBySelf = string.Equals(lease.OwnerInstanceId, context.CurrentInstanceId, StringComparison.Ordinal);
            if (isDraining)
            {
                if (isOwnedBySelf)
                {
                    if (!lease.IsHandingOff)
                    {
                        _ = await leaseStore
                            .MarkShardHandingOffAsync(_discordPlatformId, _rootScopeKey, lease.ShardIndex, pendingOwnerInstanceId: null, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    nextOwnedTokens[lease.ShardIndex] = lease.FencingToken;
                }

                continue;
            }

            bool isTargetShard = targetShards.Contains(lease.ShardIndex);
            bool isHandingOffToUs = lease.IsHandingOff
                && !isOwnedBySelf
                && (string.IsNullOrWhiteSpace(lease.PendingOwnerInstanceId)
                    || string.Equals(lease.PendingOwnerInstanceId, context.CurrentInstanceId, StringComparison.Ordinal));

            if (isOwnedBySelf)
            {
                if (lease.IsHandingOff)
                {
                    nextOwnedTokens[lease.ShardIndex] = lease.FencingToken;
                }
                else if (!isTargetShard)
                {
                    await leaseStore
                        .ReleaseShardLeaseAsync(_discordPlatformId, _rootScopeKey, lease.ShardIndex, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    bool renewed = await leaseStore
                        .TryRenewShardLeaseAsync(_discordPlatformId, _rootScopeKey, lease.ShardIndex, lease.FencingToken, shardStatus: null, cancellationToken)
                        .ConfigureAwait(false);
                    if (renewed)
                    {
                        nextOwnedTokens[lease.ShardIndex] = lease.FencingToken;
                    }
                }
            }
            else if (isTargetShard || isHandingOffToUs)
            {
                long? acquiredToken = await leaseStore
                    .TryAcquireShardLeaseAsync(
                        _discordPlatformId,
                        _rootScopeKey,
                        lease.ShardIndex,
                        lease.FencingToken,
                        PlatformShardTransportKind.WebSocket,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (acquiredToken.HasValue)
                {
                    nextOwnedTokens[lease.ShardIndex] = acquiredToken.Value;
                }
            }
        }

        this._ownedRootShardFencingTokens.Clear();
        foreach (KeyValuePair<int, long> entry in nextOwnedTokens)
        {
            this._ownedRootShardFencingTokens[entry.Key] = entry.Value;
        }

        int[] ownedShardIds = [.. nextOwnedTokens.Keys.Order()];
        await this.SwapRootCoordinatorIfChangedLockedAsync(numShards, ownedShardIds, forceRestart, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Computes the deterministic disjoint subset of root Gateway shard indices assigned to <paramref name="currentInstanceId"/>.
    /// </summary>
    /// <param name="numShards">The global shard count.</param>
    /// <param name="currentInstanceId">The local source node instance identifier.</param>
    /// <param name="activeSourceNodes">The active source nodes observed in the cluster.</param>
    /// <returns>The set of zero-based shard indices targeted by the local node.</returns>
    private static HashSet<int> ComputeTargetRootShardIds(
        int numShards,
        string currentInstanceId,
        IReadOnlyList<ActiveSourceNodeInfo> activeSourceNodes)
    {
        List<string> eligibleNodeIds = [.. activeSourceNodes
            .Where(static node => !node.IsDraining && !string.IsNullOrWhiteSpace(node.InstanceId))
            .Select(static node => node.InstanceId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static id => id, StringComparer.Ordinal)];

        int nodeIndex = eligibleNodeIds.FindIndex(id => string.Equals(id, currentInstanceId, StringComparison.Ordinal));
        if (nodeIndex < 0)
        {
            return [];
        }

        HashSet<int> target = [];
        int nodeCount = eligibleNodeIds.Count;
        for (int shardId = 0; shardId < numShards; shardId++)
        {
            if (shardId % nodeCount == nodeIndex)
            {
                _ = target.Add(shardId);
            }
        }

        return target;
    }

    /// <summary>
    /// Replaces <see cref="_rootBotCoordinator"/> when its topology or owned shard subset changed while <see cref="_gatewayLock"/> is held.
    /// </summary>
    /// <param name="numShards">The global shard count.</param>
    /// <param name="ownedShardIds">The sorted shard identifiers owned by this node, or <see langword="null"/> for all shards.</param>
    /// <param name="forceRestart">Whether to recreate the coordinator even when the topology and owned shard list match.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the coordinator swap operation.</returns>
    private async ValueTask SwapRootCoordinatorIfChangedLockedAsync(
        int numShards,
        IReadOnlyList<int>? ownedShardIds,
        bool forceRestart,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<int>? effectiveShardIds = ownedShardIds;
        if (!forceRestart && this._rootBotCoordinator is not null && this._rootBotCoordinator.NumShards == numShards)
        {
            bool matches = effectiveShardIds is null
                ? this._rootBotCoordinator.OwnedShardIds.Count == numShards
                : this._rootBotCoordinator.OwnedShardIds.SequenceEqual(effectiveShardIds);
            if (matches)
            {
                return;
            }
        }

        if (this._rootBotCoordinator is not null)
        {
            await this._rootBotCoordinator.StopAllAsync(cancellationToken).ConfigureAwait(false);
            await this._rootBotCoordinator.DisposeAsync().ConfigureAwait(false);
            this._rootBotCoordinator = null;
        }

        bool hasSharedWorkspace = this._connectedWorkspaces.Values.Any(static isCustom => !isCustom);
        if (!hasSharedWorkspace || this._rootBotToken is null || this._rootGatewayUri is null)
        {
            return;
        }

        if (effectiveShardIds is { Count: 0 })
        {
            return;
        }

        DiscordGatewayShardCoordinator coordinator = new(
            new DiscordGatewayShardOptions
            {
                Token = this._rootBotToken,
                GatewayUri = this._rootGatewayUri,
                NumShards = numShards,
                Intents = this._rootIntents,
                AllowMessageContentIntent = this._rootAllowMessageContent,
                TimeProvider = this._timeProvider,
                OnDispatch = (evt, ct) => this.HandleGatewayDispatchAsync(knownWorkspaceId: null, evt, ct),
            },
            ownedShardIds: effectiveShardIds);

        await coordinator.StartAllAsync(cancellationToken).ConfigureAwait(false);
        this._rootBotCoordinator = coordinator;
    }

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

    /// <summary>
    /// Logs a warning when dynamic custom bot partition rebalancing fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to rebalance Discord custom bot sessions after partition ownership change.")]
    private static partial void LogRebalanceFailed(ILogger logger, Exception exception);

    #endregion Logging
}
