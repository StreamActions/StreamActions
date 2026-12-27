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
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Handles standalone Discord community automation: multi-channel moderation with per-channel and per-role exemptions,
/// native AutoMod event ingestion (unified strike tracking without duplicating native blocks),
/// welcome/leave message templates, and <see cref="TimeProvider"/> + message-count channel sticky messages.
/// </summary>
public sealed partial class DiscordCommunityAutomationService
{
    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord community settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value table storing unified user moderation strike counters.
    /// </summary>
    private const string _strikesTable = "discord_strikes";

    /// <summary>
    /// Key-value table storing active sticky message IDs.
    /// </summary>
    private const string _stickyTable = "discord_sticky";

    /// <summary>
    /// Key-value section for moderation settings.
    /// </summary>
    private const string _moderationSection = "moderation";

    /// <summary>
    /// Key-value section for welcome/leave settings.
    /// </summary>
    private const string _welcomeLeaveSection = "welcome_leave";

    /// <summary>
    /// Key-value section for sticky message settings.
    /// </summary>
    private const string _stickySection = "sticky";

    /// <summary>
    /// Key-value section for user strike counts.
    /// </summary>
    private const string _usersSection = "users";

    /// <summary>
    /// Key-value section for last posted sticky message IDs.
    /// </summary>
    private const string _lastMessageSection = "last_message";

    /// <summary>
    /// Variable key for JSON settings payloads.
    /// </summary>
    private const string _configVariable = "config";

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Classes

    /// <summary>
    /// Tracks message count and last sticky post time per workspace channel.
    /// </summary>
    private sealed class StickyChannelState
    {
        /// <summary>
        /// Synchronization lock protecting this channel's sticky state.
        /// </summary>
        public Lock SyncLock { get; } = new();

        /// <summary>
        /// Number of non-bot messages observed since the last sticky post.
        /// </summary>
        public int MessagesSincePost { get; set; }

        /// <summary>
        /// UTC timestamp when the sticky message was last posted.
        /// </summary>
        public DateTimeOffset LastPostedAtUtc { get; set; } = DateTimeOffset.MinValue;
    }

    #endregion Private Classes

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting configs, strikes, and sticky message IDs.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Audit log service for recording moderation and AutoMod actions.
    /// </summary>
    private readonly DiscordAuditLogService _auditLogService;

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IPlatformModerationEvaluator"/> and
    /// <see cref="IPlatformEventCoordinator"/> lazily, breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional core message moderation evaluator.
    /// </summary>
    private readonly IPlatformModerationEvaluator? _moderationEvaluator;

    /// <summary>
    /// Optional platform event coordinator for normalized AutoMod trigger emission.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Optional service scope factory for resolving workspace sessions.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Time provider driving sticky message cooldowns and timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for community automation diagnostics.
    /// </summary>
    private readonly ILogger<DiscordCommunityAutomationService> _logger;

    /// <summary>
    /// In-memory per-channel sticky message counters and timestamps.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string ChannelId), StickyChannelState> _stickyStates = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordCommunityAutomationService"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of moderation and event coordinator singletons.</param>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="auditLogService">The Discord audit log service.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordCommunityAutomationService(
        IServiceProvider serviceProvider,
        IWorkspaceKeyValueStore kvStore,
        DiscordAuditLogService auditLogService,
        IServiceScopeFactory scopeFactory,
        TimeProvider? timeProvider = null,
        ILogger<DiscordCommunityAutomationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(auditLogService);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._serviceProvider = serviceProvider;
        this._kvStore = kvStore;
        this._auditLogService = auditLogService;
        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordCommunityAutomationService>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordCommunityAutomationService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="auditLogService">The Discord audit log service.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="moderationEvaluator">Optional core moderation evaluator.</param>
    /// <param name="eventCoordinator">Optional platform event coordinator.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordCommunityAutomationService(
        IWorkspaceKeyValueStore kvStore,
        DiscordAuditLogService auditLogService,
        IDiscordWorkspaceSessionProvider sessionProvider,
        IPlatformModerationEvaluator? moderationEvaluator = null,
        IPlatformEventCoordinator? eventCoordinator = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordCommunityAutomationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(auditLogService);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._auditLogService = auditLogService;
        this._sessionProvider = sessionProvider;
        this._moderationEvaluator = moderationEvaluator;
        this._eventCoordinator = eventCoordinator;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordCommunityAutomationService>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods - Configuration

    /// <summary>
    /// Loads the <see cref="DiscordModerationConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordModerationConfig"/>.</returns>
    public async ValueTask<DiscordModerationConfig> GetModerationConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _moderationSection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? new DiscordModerationConfig()
            : JsonSerializer.Deserialize<DiscordModerationConfig>(json, _jsonOptions) ?? new DiscordModerationConfig();
    }

    /// <summary>
    /// Saves the <see cref="DiscordModerationConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The moderation config.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveModerationConfigAsync(
        Guid workspaceId,
        DiscordModerationConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _moderationSection, _configVariable, JsonSerializer.Serialize(config, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Loads the <see cref="DiscordWelcomeLeaveConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordWelcomeLeaveConfig"/>.</returns>
    public async ValueTask<DiscordWelcomeLeaveConfig> GetWelcomeLeaveConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _welcomeLeaveSection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? new DiscordWelcomeLeaveConfig()
            : JsonSerializer.Deserialize<DiscordWelcomeLeaveConfig>(json, _jsonOptions) ?? new DiscordWelcomeLeaveConfig();
    }

    /// <summary>
    /// Saves the <see cref="DiscordWelcomeLeaveConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The welcome and leave config.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveWelcomeLeaveConfigAsync(
        Guid workspaceId,
        DiscordWelcomeLeaveConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _welcomeLeaveSection, _configVariable, JsonSerializer.Serialize(config, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Loads all configured <see cref="DiscordStickyMessageConfig"/> entries for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted sticky message configurations.</returns>
    public async ValueTask<IReadOnlyList<DiscordStickyMessageConfig>> GetStickyConfigsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _stickySection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<List<DiscordStickyMessageConfig>>(json, _jsonOptions) ?? [];
    }

    /// <summary>
    /// Saves sticky message configurations for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="configs">The sticky message configurations.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveStickyConfigsAsync(
        Guid workspaceId,
        IReadOnlyList<DiscordStickyMessageConfig> configs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configs);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _stickySection, _configVariable, JsonSerializer.Serialize(configs, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Retrieves the unified moderation strike count accumulated for <paramref name="userId"/> in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="userId">The Discord user snowflake ID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total strike count.</returns>
    public ValueTask<long> GetUserStrikeCountAsync(
        Guid workspaceId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return this._kvStore.GetLongAsync(workspaceId, _strikesTable, _usersSection, userId.Trim(), defaultValue: 0L, cancellationToken);
    }

    #endregion Public Methods - Configuration

    #region Public Methods - Event Processing

    /// <summary>
    /// Evaluates an inbound Discord message against multi-channel targeting and channel/role exemptions,
    /// optionally deleting flagged messages, and advances channel sticky message intervals.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="message">The inbound <see cref="DiscordMessage"/>.</param>
    /// <param name="designations">The sender's mapped <see cref="PlatformUserDesignations"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the message was flagged and deleted by moderation; otherwise, <see langword="false"/>.</returns>
    public async ValueTask<bool> ProcessMessageCreatedAsync(
        Guid workspaceId,
        DiscordMessage message,
        PlatformUserDesignations designations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Author?.Bot == true || !string.IsNullOrWhiteSpace(message.WebhookId))
        {
            return false;
        }

        string channelId = message.ChannelId ?? string.Empty;
        string userId = message.Author?.Id ?? string.Empty;
        string username = message.Author?.Username ?? userId;

        bool wasFlaggedAndDeleted = false;
        DiscordModerationConfig modConfig = await this.GetModerationConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IPlatformModerationEvaluator? moderationEvaluator = this._moderationEvaluator
            ?? this._serviceProvider?.GetService<IPlatformModerationEvaluator>();
        if (moderationEvaluator is not null
            && modConfig.Enabled
            && ShouldModerateMessage(modConfig, channelId, message.Member?.Roles)
            && !string.IsNullOrWhiteSpace(message.Content))
        {
            (bool isFlagged, string? reason) = await moderationEvaluator
                .EvaluateMessageAsync(
                    workspaceId,
                    _discordPlatformId,
                    channelId,
                    userId,
                    username,
                    message.Content,
                    designations,
                    cancellationToken)
                .ConfigureAwait(false);

            if (isFlagged)
            {
                if (!string.IsNullOrWhiteSpace(userId))
                {
                    _ = await this._kvStore
                        .IncrementLongAsync(workspaceId, _strikesTable, _usersSection, userId, 1L, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (modConfig.DeleteFlaggedMessages && !string.IsNullOrWhiteSpace(message.Id))
                {
                    await this.DeleteMessageSafeAsync(workspaceId, channelId, message.Id, reason ?? "Moderation filter", cancellationToken).ConfigureAwait(false);
                    wasFlaggedAndDeleted = true;
                }

                await this._auditLogService
                    .LogModerationOrAutoModAsync(
                        workspaceId,
                        "Discord Message Moderated",
                        channelId,
                        userId,
                        reason ?? "Matched workspace moderation rule",
                        message.Content,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (!wasFlaggedAndDeleted && !string.IsNullOrWhiteSpace(channelId))
        {
            await this.EvaluateStickyMessageAsync(workspaceId, channelId, cancellationToken).ConfigureAwait(false);
        }

        return wasFlaggedAndDeleted;
    }

    /// <summary>
    /// Ingests a native Discord <c>AUTO_MODERATION_ACTION_EXECUTION</c> event into unified strike tracking,
    /// audit logging, and normalized trigger dispatch without duplicating Discord's native block or deletion.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="autoModEvent">The Auto Moderation execution event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated unified strike count for the offending user.</returns>
    public async ValueTask<long> IngestAutoModExecutionAsync(
        Guid workspaceId,
        DiscordAutoModerationActionExecutionEvent autoModEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(autoModEvent);

        DiscordModerationConfig config = await this.GetModerationConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.IngestAutoModEvents)
        {
            return 0L;
        }

        long strikes = 0L;
        if (!string.IsNullOrWhiteSpace(autoModEvent.UserId))
        {
            strikes = await this._kvStore
                .IncrementLongAsync(workspaceId, _strikesTable, _usersSection, autoModEvent.UserId.Trim(), 1L, cancellationToken)
                .ConfigureAwait(false);
        }

        string reason = $"Native AutoMod rule `{autoModEvent.RuleId}` matched `{autoModEvent.MatchedKeyword ?? "content"}` (total strikes: {strikes.ToString(CultureInfo.InvariantCulture)})";

        await this._auditLogService
            .LogModerationOrAutoModAsync(
                workspaceId,
                "Discord AutoMod Executed",
                autoModEvent.ChannelId,
                autoModEvent.UserId,
                reason,
                autoModEvent.Content,
                cancellationToken)
            .ConfigureAwait(false);

        IPlatformEventCoordinator? eventCoordinator = this._eventCoordinator
            ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();
        if (eventCoordinator is not null)
        {
            Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
            {
                ["guild_id"] = autoModEvent.GuildId ?? string.Empty,
                ["channel_id"] = autoModEvent.ChannelId ?? string.Empty,
                ["user_id"] = autoModEvent.UserId ?? string.Empty,
                ["rule_id"] = autoModEvent.RuleId ?? string.Empty,
                ["matched_keyword"] = autoModEvent.MatchedKeyword ?? string.Empty,
                ["content"] = autoModEvent.Content ?? string.Empty,
                ["strikes"] = strikes.ToString(CultureInfo.InvariantCulture),
            };

            NormalizedPlatformEvent normalized = new(
                WorkspaceId: workspaceId,
                PlatformId: _discordPlatformId,
                PlatformOrigin: PlatformEventOrigin.Primary,
                ChannelId: autoModEvent.ChannelId ?? string.Empty,
                ChannelLogin: autoModEvent.GuildId ?? string.Empty,
                MessageId: autoModEvent.MessageId ?? autoModEvent.AlertSystemMessageId ?? Guid.NewGuid().ToString("N"),
                EventType: DiscordTriggerIds.AutoModExecuted,
                ActorUserId: autoModEvent.UserId,
                ViewerMessageText: autoModEvent.Content,
                OccurredAtUtc: this._timeProvider.GetUtcNow(),
                Metadata: metadata);

            _ = await eventCoordinator.ProcessEventAsync(normalized, cancellationToken).ConfigureAwait(false);
        }

        return strikes;
    }

    /// <summary>
    /// Sends a configured welcome message when a member joins the guild.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="memberEvent">The <c>GUILD_MEMBER_ADD</c> event.</param>
    /// <param name="guildName">Optional guild name for template substitution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask HandleMemberJoinedAsync(
        Guid workspaceId,
        DiscordGuildMemberEvent memberEvent,
        string? guildName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(memberEvent);

        DiscordWelcomeLeaveConfig config = await this.GetWelcomeLeaveConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.WelcomeEnabled || string.IsNullOrWhiteSpace(config.WelcomeChannelId) || string.IsNullOrWhiteSpace(config.WelcomeTemplate))
        {
            return;
        }

        string rendered = RenderMemberTemplate(
            config.WelcomeTemplate,
            memberEvent.User?.Id,
            memberEvent.Nick ?? memberEvent.User?.GlobalName ?? memberEvent.User?.Username,
            guildName ?? memberEvent.GuildId);

        await this.SendChannelMessageSafeAsync(workspaceId, config.WelcomeChannelId, rendered, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a configured leave message when a member leaves or is removed from the guild.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="removeEvent">The <c>GUILD_MEMBER_REMOVE</c> event.</param>
    /// <param name="guildName">Optional guild name for template substitution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask HandleMemberLeftAsync(
        Guid workspaceId,
        DiscordGuildMemberRemoveEvent removeEvent,
        string? guildName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(removeEvent);

        DiscordWelcomeLeaveConfig config = await this.GetWelcomeLeaveConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.LeaveEnabled || string.IsNullOrWhiteSpace(config.LeaveChannelId) || string.IsNullOrWhiteSpace(config.LeaveTemplate))
        {
            return;
        }

        string rendered = RenderMemberTemplate(
            config.LeaveTemplate,
            removeEvent.User?.Id,
            removeEvent.User?.GlobalName ?? removeEvent.User?.Username,
            guildName ?? removeEvent.GuildId);

        await this.SendChannelMessageSafeAsync(workspaceId, config.LeaveChannelId, rendered, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods - Event Processing

    #region Private Methods

    /// <summary>
    /// Evaluates whether a message in <paramref name="channelId"/> by a member with <paramref name="memberRoleIds"/>
    /// is subject to standalone moderation under <paramref name="config"/>.
    /// </summary>
    private static bool ShouldModerateMessage(
        DiscordModerationConfig config,
        string channelId,
        IReadOnlyList<string>? memberRoleIds)
    {
        if (config.ExemptChannelIds is { Count: > 0 }
            && config.ExemptChannelIds.Contains(channelId, StringComparer.Ordinal))
        {
            return false;
        }

        if (config.TargetChannelIds is { Count: > 0 }
            && !config.TargetChannelIds.Contains(channelId, StringComparer.Ordinal))
        {
            return false;
        }

        if (config.ExemptRoleIds is { Count: > 0 } && memberRoleIds is { Count: > 0 })
        {
            foreach (string roleId in memberRoleIds)
            {
                if (config.ExemptRoleIds.Contains(roleId, StringComparer.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Evaluates sticky message message-count and <see cref="TimeProvider"/> cooldown thresholds for <paramref name="channelId"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Deleting an old sticky message is best-effort and must not abort posting the new sticky message.")]
    private async ValueTask EvaluateStickyMessageAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<DiscordStickyMessageConfig> configs = await this.GetStickyConfigsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordStickyMessageConfig? sticky = configs.FirstOrDefault(s =>
            s.Enabled && string.Equals(s.ChannelId, channelId, StringComparison.Ordinal));

        if (sticky is null || string.IsNullOrWhiteSpace(sticky.Content))
        {
            return;
        }

        StickyChannelState state = this._stickyStates.GetOrAdd((workspaceId, channelId), static _ => new StickyChannelState());
        bool shouldRepost = false;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (state.SyncLock)
        {
            state.MessagesSincePost++;
            bool countMet = state.MessagesSincePost >= Math.Max(1, sticky.MessageInterval);
            bool cooldownMet = now - state.LastPostedAtUtc >= TimeSpan.FromSeconds(Math.Max(0, sticky.CooldownSeconds));

            if (countMet && cooldownMet)
            {
                state.MessagesSincePost = 0;
                state.LastPostedAtUtc = now;
                shouldRepost = true;
            }
        }

        if (!shouldRepost)
        {
            return;
        }

        string? previousMessageId = await this._kvStore
            .GetStringAsync(workspaceId, _stickyTable, _lastMessageSection, channelId, ct: cancellationToken)
            .ConfigureAwait(false);

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return;
        }

        await using (lease.ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(previousMessageId) && DiscordSnowflake.IsValid(previousMessageId))
            {
                try
                {
                    await lease.RestClient
                        .DeleteMessageAsync(channelId, previousMessageId, "Replacing sticky message", lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogStickyDeleteFailed(this._logger, workspaceId, channelId, previousMessageId, ex);
                }
            }

            DiscordMessage posted = await lease.RestClient
                .SendMessageAsync(
                    channelId,
                    new DiscordCreateMessageRequest { Content = sticky.Content },
                    lease.WorkspaceRateLimitKey,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(posted.Id))
            {
                await this._kvStore
                    .SetAsync(workspaceId, _stickyTable, _lastMessageSection, channelId, posted.Id, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Renders welcome/leave template placeholders.
    /// </summary>
    private static string RenderMemberTemplate(
        string template,
        string? userId,
        string? username,
        string? guildName) =>
        template
            .Replace("{user}", string.IsNullOrWhiteSpace(userId) ? (username ?? "member") : $"<@{userId}>", StringComparison.OrdinalIgnoreCase)
            .Replace("{username}", username ?? userId ?? "member", StringComparison.OrdinalIgnoreCase)
            .Replace("{guild}", guildName ?? "server", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Deletes a flagged message safely without throwing on transient REST errors.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Moderation delete failures are logged and must not crash message processing.")]
    private async ValueTask DeleteMessageSafeAsync(
        Guid workspaceId,
        string channelId,
        string messageId,
        string reason,
        CancellationToken cancellationToken)
    {
        try
        {
            DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (lease is null)
            {
                return;
            }

            await using (lease.ConfigureAwait(false))
            {
                await lease.RestClient
                    .DeleteMessageAsync(channelId, messageId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogModerationDeleteFailed(this._logger, workspaceId, channelId, messageId, ex);
        }
    }

    /// <summary>
    /// Sends a message to a guild channel safely.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Welcome/leave delivery failures are logged and must not crash Gateway event handling.")]
    private async ValueTask SendChannelMessageSafeAsync(
        Guid workspaceId,
        string channelId,
        string content,
        CancellationToken cancellationToken)
    {
        if (!DiscordSnowflake.IsValid(channelId))
        {
            return;
        }

        try
        {
            DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (lease is null)
            {
                return;
            }

            await using (lease.ConfigureAwait(false))
            {
                _ = await lease.RestClient
                    .SendMessageAsync(
                        channelId.Trim(),
                        new DiscordCreateMessageRequest { Content = content },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogChannelSendFailed(this._logger, workspaceId, channelId, ex);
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
    /// Logs a warning when deleting a previous sticky message fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed deleting previous sticky message {MessageId} in channel {ChannelId} for workspace {WorkspaceId}.")]
    private static partial void LogStickyDeleteFailed(ILogger logger, Guid workspaceId, string channelId, string messageId, Exception exception);

    /// <summary>
    /// Logs a warning when deleting a moderated message fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed deleting flagged Discord message {MessageId} in channel {ChannelId} for workspace {WorkspaceId}.")]
    private static partial void LogModerationDeleteFailed(ILogger logger, Guid workspaceId, string channelId, string messageId, Exception exception);

    /// <summary>
    /// Logs a warning when delivering a welcome or leave message fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed delivering Discord automation message to channel {ChannelId} for workspace {WorkspaceId}.")]
    private static partial void LogChannelSendFailed(ILogger logger, Guid workspaceId, string channelId, Exception exception);

    #endregion Logging
}
