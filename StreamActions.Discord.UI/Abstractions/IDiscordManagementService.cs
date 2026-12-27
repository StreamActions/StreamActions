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

namespace StreamActions.Discord.UI.Abstractions;

/// <summary>
/// Provides a decoupled management facade consumed by Discord Blazor pages and dashboard widgets.
/// </summary>
public interface IDiscordManagementService
{
    /// <summary>
    /// Loads the complete Discord workspace summary for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The current <see cref="DiscordWorkspaceSummary"/>.</returns>
    ValueTask<DiscordWorkspaceSummary> GetSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Binds a Discord guild to <paramref name="workspaceId"/> under the specified <paramref name="role"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="role">The target <see cref="PlatformRole"/>.</param>
    /// <param name="guildId">The Discord guild snowflake ID.</param>
    /// <param name="guildName">Optional guild display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="DiscordGuildOnboardingResult"/>.</returns>
    ValueTask<DiscordGuildOnboardingResult> BindGuildAsync(
        Guid workspaceId,
        PlatformRole role,
        string guildId,
        string? guildName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves guild role-to-designation mappings for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The role mapping configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask SaveRoleMappingsAsync(Guid workspaceId, DiscordRoleMappingConfig config, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves standalone slash commands and immediately syncs guild commands to Discord.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="commands">The standalone slash commands.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The synced <see cref="DiscordApplicationCommand"/> list.</returns>
    ValueTask<IReadOnlyList<DiscordApplicationCommand>> SaveAndSyncSlashCommandsAsync(
        Guid workspaceId,
        IReadOnlyList<DiscordSlashCommandDefinition> commands,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves and publishes a self-assignable Discord role panel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="panel">The role panel configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="DiscordRolePanelConfig"/> containing the published message ID.</returns>
    ValueTask<DiscordRolePanelConfig> SaveAndPublishRolePanelAsync(
        Guid workspaceId,
        DiscordRolePanelConfig panel,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves moderation, welcome/leave, sticky message, and audit log configuration for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="moderation">Moderation configuration.</param>
    /// <param name="welcomeLeave">Welcome and leave template configuration.</param>
    /// <param name="stickyMessages">Sticky message configurations.</param>
    /// <param name="auditLog">Audit log configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask SaveCommunitySettingsAsync(
        Guid workspaceId,
        DiscordModerationConfig moderation,
        DiscordWelcomeLeaveConfig welcomeLeave,
        IReadOnlyList<DiscordStickyMessageConfig> stickyMessages,
        DiscordAuditLogConfig auditLog,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves Discord add-on synchronization configuration for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="roleSync">Role sync configuration.</param>
    /// <param name="liveAnnouncement">Live stream announcement configuration.</param>
    /// <param name="contentFeed">Content feed poster configuration.</param>
    /// <param name="chatRelay">Chat relay configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask SaveAddonSettingsAsync(
        Guid workspaceId,
        DiscordRoleSyncConfig roleSync,
        DiscordLiveAnnouncementConfig liveAnnouncement,
        DiscordContentFeedConfig contentFeed,
        DiscordChatRelayConfig chatRelay,
        CancellationToken cancellationToken = default);
}
