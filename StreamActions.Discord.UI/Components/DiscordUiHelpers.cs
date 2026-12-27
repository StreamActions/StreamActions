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

using StreamActions.Abstractions.Localization;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.UI.Abstractions;

namespace StreamActions.Discord.UI.Components;

/// <summary>
/// Shared localization, empty-state, and formatting helpers for Discord Blazor components.
/// </summary>
internal static class DiscordUiHelpers
{
    /// <summary>
    /// The localization catalog module name for the Discord plugin.
    /// </summary>
    private const string _localizationModule = "discord";

    /// <summary>
    /// Resolves a localized UI string from the <c>discord</c> catalog module with a literal fallback.
    /// </summary>
    /// <param name="localizer">Optional localizer service.</param>
    /// <param name="workspaceId">Optional active workspace identifier.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="fallback">The literal fallback string.</param>
    /// <returns>The localized string or <paramref name="fallback"/>.</returns>
    internal static async ValueTask<string> ResolveUiStringAsync(
        IStreamActionsLocalizer? localizer,
        Guid? workspaceId,
        string key,
        string fallback)
    {
        if (localizer is null || string.IsNullOrWhiteSpace(key))
        {
            return fallback;
        }

        string resolved = await localizer.GetUiStringAsync(workspaceId, _localizationModule, key).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(resolved) || string.Equals(resolved, key, StringComparison.Ordinal)
            ? fallback
            : resolved;
    }

    /// <summary>
    /// Creates an empty <see cref="DiscordWorkspaceSummary"/> snapshot prior to load.
    /// </summary>
    /// <returns>An empty summary instance.</returns>
    internal static DiscordWorkspaceSummary CreateEmptySummary() => new(
        IsConnected: false,
        ActiveRole: PlatformRole.Primary,
        GuildId: null,
        GuildName: null,
        BotConnected: false,
        IsCustomBot: false,
        CachedMessageCount: 0,
        RoleMappings: new DiscordRoleMappingConfig([]),
        SlashCommands: [],
        RolePanels: [],
        Moderation: new DiscordModerationConfig(),
        WelcomeLeave: new DiscordWelcomeLeaveConfig(),
        StickyMessages: [],
        AuditLog: new DiscordAuditLogConfig(),
        RoleSync: new DiscordRoleSyncConfig(),
        LiveAnnouncement: new DiscordLiveAnnouncementConfig(),
        ContentFeed: new DiscordContentFeedConfig(),
        ChatRelay: new DiscordChatRelayConfig());
}
