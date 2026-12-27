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

using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Platforms;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Default <see cref="IDiscordManagementService"/> facade coordinating Discord configuration stores,
/// onboarding, slash command synchronization, and role panel publishing for Blazor pages and widgets.
/// </summary>
public sealed class DiscordManagementService : IDiscordManagementService
{
    #region Private Fields

    /// <summary>
    /// Guild onboarding service.
    /// </summary>
    private readonly DiscordGuildOnboardingService _onboardingService;

    /// <summary>
    /// Workspace session provider.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider _sessionProvider;

    /// <summary>
    /// Discord chat platform instance for live connection status and guild name cache.
    /// </summary>
    private readonly DiscordChatPlatform _chatPlatform;

    /// <summary>
    /// Bounded Discord message cache.
    /// </summary>
    private readonly DiscordMessageCacheService _messageCache;

    /// <summary>
    /// Role mapping service.
    /// </summary>
    private readonly DiscordRoleMappingService _roleMappingService;

    /// <summary>
    /// Slash command synchronization service.
    /// </summary>
    private readonly IDiscordSlashCommandSyncService _slashCommandSyncService;

    /// <summary>
    /// Role panel management service.
    /// </summary>
    private readonly DiscordRolePanelService _rolePanelService;

    /// <summary>
    /// Community automation service.
    /// </summary>
    private readonly DiscordCommunityAutomationService _communityAutomation;

    /// <summary>
    /// Audit log service.
    /// </summary>
    private readonly DiscordAuditLogService _auditLogService;

    /// <summary>
    /// Role sync service.
    /// </summary>
    private readonly DiscordRoleSyncService _roleSyncService;

    /// <summary>
    /// Live announcement service.
    /// </summary>
    private readonly DiscordLiveAnnouncementService _liveAnnouncementService;

    /// <summary>
    /// Content feed poster service.
    /// </summary>
    private readonly DiscordContentFeedPosterService _contentFeedPosterService;

    /// <summary>
    /// Chat relay service.
    /// </summary>
    private readonly DiscordChatRelayService _chatRelayService;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordManagementService"/> class.
    /// </summary>
    public DiscordManagementService(
        DiscordGuildOnboardingService onboardingService,
        IDiscordWorkspaceSessionProvider sessionProvider,
        DiscordChatPlatform chatPlatform,
        DiscordMessageCacheService messageCache,
        DiscordRoleMappingService roleMappingService,
        IDiscordSlashCommandSyncService slashCommandSyncService,
        DiscordRolePanelService rolePanelService,
        DiscordCommunityAutomationService communityAutomation,
        DiscordAuditLogService auditLogService,
        DiscordRoleSyncService roleSyncService,
        DiscordLiveAnnouncementService liveAnnouncementService,
        DiscordContentFeedPosterService contentFeedPosterService,
        DiscordChatRelayService chatRelayService)
    {
        ArgumentNullException.ThrowIfNull(onboardingService);
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(chatPlatform);
        ArgumentNullException.ThrowIfNull(messageCache);
        ArgumentNullException.ThrowIfNull(roleMappingService);
        ArgumentNullException.ThrowIfNull(slashCommandSyncService);
        ArgumentNullException.ThrowIfNull(rolePanelService);
        ArgumentNullException.ThrowIfNull(communityAutomation);
        ArgumentNullException.ThrowIfNull(auditLogService);
        ArgumentNullException.ThrowIfNull(roleSyncService);
        ArgumentNullException.ThrowIfNull(liveAnnouncementService);
        ArgumentNullException.ThrowIfNull(contentFeedPosterService);
        ArgumentNullException.ThrowIfNull(chatRelayService);

        this._onboardingService = onboardingService;
        this._sessionProvider = sessionProvider;
        this._chatPlatform = chatPlatform;
        this._messageCache = messageCache;
        this._roleMappingService = roleMappingService;
        this._slashCommandSyncService = slashCommandSyncService;
        this._rolePanelService = rolePanelService;
        this._communityAutomation = communityAutomation;
        this._auditLogService = auditLogService;
        this._roleSyncService = roleSyncService;
        this._liveAnnouncementService = liveAnnouncementService;
        this._contentFeedPosterService = contentFeedPosterService;
        this._chatRelayService = chatRelayService;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask<DiscordWorkspaceSummary> GetSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspacePlatformAttachment? attachment = await this._onboardingService
            .GetGuildAttachmentAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        DiscordWorkspaceSessionLease? lease = await this._sessionProvider
            .GetSessionAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        bool isCustomBot = false;
        if (lease is not null)
        {
            isCustomBot = lease.IsCustomBotAccount;
            await lease.DisposeAsync().ConfigureAwait(false);
        }

        string? guildId = attachment?.PlatformChannelId;
        string? guildName = null;
        if (attachment?.ExtraSettings is not null
            && attachment.ExtraSettings.TryGetValue("guild_name", out string? storedName)
            && !string.IsNullOrWhiteSpace(storedName))
        {
            guildName = storedName;
        }
        else if (!string.IsNullOrWhiteSpace(guildId))
        {
            guildName = this._chatPlatform.GetCachedGuildName(guildId);
        }

        DiscordRoleMappingConfig roleMappings = await this._roleMappingService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DiscordSlashCommandDefinition> slashCommands = await this._slashCommandSyncService.GetStandaloneCommandsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DiscordRolePanelConfig> rolePanels = await this._rolePanelService.GetPanelsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordModerationConfig moderation = await this._communityAutomation.GetModerationConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordWelcomeLeaveConfig welcomeLeave = await this._communityAutomation.GetWelcomeLeaveConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DiscordStickyMessageConfig> stickyMessages = await this._communityAutomation.GetStickyConfigsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordAuditLogConfig auditLog = await this._auditLogService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordRoleSyncConfig roleSync = await this._roleSyncService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordLiveAnnouncementConfig liveAnnouncement = await this._liveAnnouncementService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordContentFeedConfig contentFeed = await this._contentFeedPosterService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        DiscordChatRelayConfig chatRelay = await this._chatRelayService.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        return new DiscordWorkspaceSummary(
            IsConnected: attachment is not null && !string.IsNullOrWhiteSpace(guildId),
            ActiveRole: attachment?.Role ?? PlatformRole.Primary,
            GuildId: guildId,
            GuildName: guildName,
            BotConnected: this._chatPlatform.IsWorkspaceConnected(workspaceId),
            IsCustomBot: isCustomBot,
            CachedMessageCount: this._messageCache.GetCachedCount(workspaceId),
            RoleMappings: roleMappings,
            SlashCommands: slashCommands,
            RolePanels: rolePanels,
            Moderation: moderation,
            WelcomeLeave: welcomeLeave,
            StickyMessages: stickyMessages,
            AuditLog: auditLog,
            RoleSync: roleSync,
            LiveAnnouncement: liveAnnouncement,
            ContentFeed: contentFeed,
            ChatRelay: chatRelay);
    }

    /// <inheritdoc/>
    public ValueTask<DiscordGuildOnboardingResult> BindGuildAsync(
        Guid workspaceId,
        PlatformRole role,
        string guildId,
        string? guildName = null,
        CancellationToken cancellationToken = default) =>
        this._onboardingService.BindGuildAsync(workspaceId, role, guildId, guildName, extraSettings: null, cancellationToken);

    /// <inheritdoc/>
    public ValueTask SaveRoleMappingsAsync(
        Guid workspaceId,
        DiscordRoleMappingConfig config,
        CancellationToken cancellationToken = default) =>
        this._roleMappingService.SaveConfigAsync(workspaceId, config, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<DiscordApplicationCommand>> SaveAndSyncSlashCommandsAsync(
        Guid workspaceId,
        IReadOnlyList<DiscordSlashCommandDefinition> commands,
        CancellationToken cancellationToken = default)
    {
        await this._slashCommandSyncService.SaveStandaloneCommandsAsync(workspaceId, commands, cancellationToken).ConfigureAwait(false);
        return await this._slashCommandSyncService.SyncGuildCommandsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<DiscordRolePanelConfig> SaveAndPublishRolePanelAsync(
        Guid workspaceId,
        DiscordRolePanelConfig panel,
        CancellationToken cancellationToken = default) =>
        this._rolePanelService.PublishPanelAsync(workspaceId, panel, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask SaveCommunitySettingsAsync(
        Guid workspaceId,
        DiscordModerationConfig moderation,
        DiscordWelcomeLeaveConfig welcomeLeave,
        IReadOnlyList<DiscordStickyMessageConfig> stickyMessages,
        DiscordAuditLogConfig auditLog,
        CancellationToken cancellationToken = default)
    {
        await this._communityAutomation.SaveModerationConfigAsync(workspaceId, moderation, cancellationToken).ConfigureAwait(false);
        await this._communityAutomation.SaveWelcomeLeaveConfigAsync(workspaceId, welcomeLeave, cancellationToken).ConfigureAwait(false);
        await this._communityAutomation.SaveStickyConfigsAsync(workspaceId, stickyMessages, cancellationToken).ConfigureAwait(false);
        await this._auditLogService.SaveConfigAsync(workspaceId, auditLog, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask SaveAddonSettingsAsync(
        Guid workspaceId,
        DiscordRoleSyncConfig roleSync,
        DiscordLiveAnnouncementConfig liveAnnouncement,
        DiscordContentFeedConfig contentFeed,
        DiscordChatRelayConfig chatRelay,
        CancellationToken cancellationToken = default)
    {
        await this._roleSyncService.SaveConfigAsync(workspaceId, roleSync, cancellationToken).ConfigureAwait(false);
        await this._liveAnnouncementService.SaveConfigAsync(workspaceId, liveAnnouncement, cancellationToken).ConfigureAwait(false);
        await this._contentFeedPosterService.SaveConfigAsync(workspaceId, contentFeed, cancellationToken).ConfigureAwait(false);
        await this._chatRelayService.SaveConfigAsync(workspaceId, chatRelay, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
