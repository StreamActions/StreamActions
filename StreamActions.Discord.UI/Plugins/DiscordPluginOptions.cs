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

namespace StreamActions.Discord.UI.Plugins;

/// <summary>
/// Configures Discord plugin background polling cadences, Gateway intent defaults, and grace-period checks.
/// </summary>
public sealed class DiscordPluginOptions
{
    /// <summary>
    /// Gets or sets whether hosted background tasks (content feed polling and expiration timers) run automatically.
    /// </summary>
    public bool EnableBackgroundServices { get; set; } = true;

    /// <summary>
    /// Gets or sets the polling cadence for Twitch clips and YouTube latest-video feed posting. Defaults to 5 minutes.
    /// </summary>
    public TimeSpan ContentFeedPollInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets the cadence for checking expired role-sync grace periods and temporary roles. Defaults to 1 minute.
    /// </summary>
    public TimeSpan ExpirationCheckInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets whether <c>MessageContent</c> intent is enabled globally when a workspace activates chat, moderation, or message caching.
    /// </summary>
    public bool AllowMessageContentIntentByDefault { get; set; } = true;

    /// <summary>
    /// Gets or sets the time window used to correlate <c>MESSAGE_DELETE</c> events with <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> entries.
    /// </summary>
    public TimeSpan AuditLogCorrelationWindow { get; set; } = TimeSpan.FromSeconds(5);
}
