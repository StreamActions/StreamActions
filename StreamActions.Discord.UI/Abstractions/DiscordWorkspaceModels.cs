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
using StreamActions.Discord.Permissions;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.Rest;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Discord.UI.Abstractions;

/// <summary>
/// Represents an active Discord REST and Interaction client lease scoped to a workspace's bound guild and rate-limit bucket.
/// </summary>
public sealed class DiscordWorkspaceSessionLease : IAsyncDisposable
{
    /// <summary>
    /// Indicates whether <see cref="RestClient"/> is owned by this lease and should be disposed with it.
    /// </summary>
    private readonly bool _ownsRestClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWorkspaceSessionLease"/> class.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="guildId">The bound Discord guild snowflake ID.</param>
    /// <param name="applicationId">The Discord application snowflake ID, if known.</param>
    /// <param name="botToken">The resolved Discord bot token.</param>
    /// <param name="scopeWorkspaceId">The credential owner workspace identifier, or <see langword="null"/> for the shared root bot.</param>
    /// <param name="resolvedRole">The resolved <see cref="TokenRole"/>.</param>
    /// <param name="restClient">The configured <see cref="DiscordRestClient"/>.</param>
    /// <param name="interactionsClient">The configured <see cref="DiscordInteractionsClient"/>.</param>
    /// <param name="rateLimiter">The shared <see cref="DiscordRateLimiter"/>.</param>
    /// <param name="extraSettings">Additional workspace platform extra settings.</param>
    /// <param name="ownsRestClient">Whether disposing this lease disposes <paramref name="restClient"/>.</param>
    public DiscordWorkspaceSessionLease(
        Guid workspaceId,
        string guildId,
        string? applicationId,
        string botToken,
        Guid? scopeWorkspaceId,
        TokenRole resolvedRole,
        DiscordRestClient restClient,
        DiscordInteractionsClient interactionsClient,
        DiscordRateLimiter rateLimiter,
        IReadOnlyDictionary<string, string>? extraSettings = null,
        bool ownsRestClient = true)
    {
        ArgumentNullException.ThrowIfNull(restClient);
        ArgumentNullException.ThrowIfNull(interactionsClient);
        ArgumentNullException.ThrowIfNull(rateLimiter);

        this.WorkspaceId = workspaceId;
        this.GuildId = guildId;
        this.ApplicationId = applicationId;
        this.BotToken = botToken;
        this.ScopeWorkspaceId = scopeWorkspaceId;
        this.ResolvedRole = resolvedRole;
        this.RestClient = restClient;
        this.InteractionsClient = interactionsClient;
        this.RateLimiter = rateLimiter;
        this.ExtraSettings = extraSettings ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        this._ownsRestClient = ownsRestClient;
    }

    /// <summary>
    /// Gets the workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// Gets the bound Discord guild snowflake ID.
    /// </summary>
    public string GuildId { get; }

    /// <summary>
    /// Gets the Discord application snowflake ID, if configured.
    /// </summary>
    public string? ApplicationId { get; }

    /// <summary>
    /// Gets the resolved bot token.
    /// </summary>
    public string BotToken { get; }

    /// <summary>
    /// Gets the credential scope workspace identifier, or <see langword="null"/> when using the shared instance root bot.
    /// </summary>
    public Guid? ScopeWorkspaceId { get; }

    /// <summary>
    /// Gets a value indicating whether this lease uses a workspace-specific custom bot override.
    /// </summary>
    public bool IsCustomBotAccount => this.ScopeWorkspaceId.HasValue;

    /// <summary>
    /// Gets the resolved token role.
    /// </summary>
    public TokenRole ResolvedRole { get; }

    /// <summary>
    /// Gets the rate-limited Discord REST client.
    /// </summary>
    public DiscordRestClient RestClient { get; }

    /// <summary>
    /// Gets the Discord Interactions REST client.
    /// </summary>
    public DiscordInteractionsClient InteractionsClient { get; }

    /// <summary>
    /// Gets the shared <see cref="DiscordRateLimiter"/>.
    /// </summary>
    public DiscordRateLimiter RateLimiter { get; }

    /// <summary>
    /// Gets additional extra settings stored on the workspace platform attachment.
    /// </summary>
    public IReadOnlyDictionary<string, string> ExtraSettings { get; }

    /// <summary>
    /// Gets the workspace rate-limit key passed to <see cref="DiscordRestClient"/> operations.
    /// </summary>
    public string WorkspaceRateLimitKey => this.WorkspaceId.ToString("D");

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        if (this._ownsRestClient)
        {
            this.RestClient.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Outcome of binding a Discord guild to a workspace.
/// </summary>
/// <param name="Succeeded">Whether the binding succeeded.</param>
/// <param name="ErrorReason">Optional error message when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Attachment">The persisted <see cref="WorkspacePlatformAttachment"/> when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
public sealed record DiscordGuildOnboardingResult(
    bool Succeeded,
    string? ErrorReason = null,
    WorkspacePlatformAttachment? Attachment = null);

/// <summary>
/// Defines a workspace-configured Discord role mapping rule onto <see cref="PlatformUserDesignations"/>.
/// </summary>
/// <param name="DiscordRoleId">The Discord guild role snowflake ID.</param>
/// <param name="RoleName">Optional human-readable Discord role name.</param>
/// <param name="MappedDesignations">The <see cref="PlatformUserDesignations"/> granted when a member holds this role.</param>
public sealed record DiscordRoleMappingEntry(
    string DiscordRoleId,
    string? RoleName,
    PlatformUserDesignations MappedDesignations);

/// <summary>
/// Defines workspace configuration for mapping Discord guild roles and permission bitfields to StreamActions designations.
/// </summary>
/// <param name="RoleMappings">Explicit role ID mappings.</param>
/// <param name="MapAdminToBroadcaster">Whether <see cref="DiscordPermissions.Administrator"/> maps to <see cref="PlatformUserDesignations.Broadcaster"/>.</param>
/// <param name="MapModPermissionsToModerator">Whether <see cref="DiscordPermissions.ManageGuild"/> or <see cref="DiscordPermissions.ModerateMembers"/> maps to <see cref="PlatformUserDesignations.Moderator"/>.</param>
public sealed record DiscordRoleMappingConfig(
    IReadOnlyList<DiscordRoleMappingEntry> RoleMappings,
    bool MapAdminToBroadcaster = true,
    bool MapModPermissionsToModerator = true);

/// <summary>
/// Defines a typed option, subcommand, or subcommand group on a standalone Discord slash command.
/// </summary>
/// <param name="Name">The lowercase option name.</param>
/// <param name="Description">The option description.</param>
/// <param name="OptionType">The Discord option type.</param>
/// <param name="IsRequired">Whether the option is required.</param>
/// <param name="EnableAutocomplete">Whether autocomplete is enabled for this option.</param>
/// <param name="Choices">Optional static choices.</param>
/// <param name="NestedOptions">Optional nested options for subcommands and subcommand groups.</param>
public sealed record DiscordSlashCommandOptionDefinition(
    string Name,
    string Description,
    DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes OptionType,
    bool IsRequired = false,
    bool EnableAutocomplete = false,
    IReadOnlyList<DiscordApplicationCommandOptionChoice>? Choices = null,
    IReadOnlyList<DiscordSlashCommandOptionDefinition>? NestedOptions = null);

/// <summary>
/// Defines a standalone Discord guild slash command configuration.
/// </summary>
/// <param name="Name">The lowercase slash command name (1 to 32 characters).</param>
/// <param name="Description">The command description.</param>
/// <param name="IsEnabled">Whether the command is active and synced to Discord.</param>
/// <param name="IsEphemeral">Whether replies default to ephemeral visibility.</param>
/// <param name="ResponseTemplate">Optional static or templated reply text.</param>
/// <param name="ActionBlockTriggerId">Optional Action Block trigger ID invoked when this slash command runs.</param>
/// <param name="DefaultMemberPermissions">Optional Discord default member permission bitmask.</param>
/// <param name="Options">Typed command options, subcommands, or subcommand groups.</param>
public sealed record DiscordSlashCommandDefinition(
    string Name,
    string Description,
    bool IsEnabled = true,
    bool IsEphemeral = false,
    string? ResponseTemplate = null,
    string? ActionBlockTriggerId = null,
    DiscordPermissions? DefaultMemberPermissions = null,
    IReadOnlyList<DiscordSlashCommandOptionDefinition>? Options = null);

/// <summary>
/// Specifies the selection behavior of a Discord self-assignable role panel.
/// </summary>
public enum DiscordRolePanelModes
{
    /// <summary>
    /// Each option independently toggles its role on or off.
    /// </summary>
    Toggle = 0,

    /// <summary>
    /// Selecting one option removes any other panel role currently held by the member.
    /// </summary>
    SingleChoice = 1,

    /// <summary>
    /// Members may hold multiple roles from the panel simultaneously.
    /// </summary>
    MultiChoice = 2,

    /// <summary>
    /// Exclusive group: selecting an option swaps out any other role in the panel and prevents holding more than one.
    /// </summary>
    Exclusive = 3,
}

/// <summary>
/// Specifies the Discord interaction surface used by a role panel.
/// </summary>
public enum DiscordRolePanelStyles
{
    /// <summary>
    /// Interactive buttons attached to the panel message.
    /// </summary>
    Buttons = 0,

    /// <summary>
    /// Interactive string select menu attached to the panel message.
    /// </summary>
    SelectMenu = 1,

    /// <summary>
    /// Emoji reactions attached to the panel message.
    /// </summary>
    Reactions = 2,
}

/// <summary>
/// Defines a single role option inside a <see cref="DiscordRolePanelConfig"/>.
/// </summary>
/// <param name="RoleId">The target Discord guild role snowflake ID.</param>
/// <param name="Label">The user-facing label.</param>
/// <param name="Emoji">Optional Unicode or custom emoji string.</param>
/// <param name="Description">Optional option description for select menus.</param>
public sealed record DiscordRolePanelOption(
    string RoleId,
    string Label,
    string? Emoji = null,
    string? Description = null);

/// <summary>
/// Defines a persistent self-assignable Discord role panel.
/// </summary>
/// <param name="PanelId">The unique panel identifier.</param>
/// <param name="ChannelId">The Discord channel snowflake ID where the panel is published.</param>
/// <param name="MessageId">The published Discord message snowflake ID, if already posted.</param>
/// <param name="Title">The panel embed title.</param>
/// <param name="Description">The panel embed description.</param>
/// <param name="Mode">The role assignment mode.</param>
/// <param name="Style">The UI presentation style (buttons, select menu, or reactions).</param>
/// <param name="Options">The role options offered by the panel.</param>
public sealed record DiscordRolePanelConfig(
    string PanelId,
    string ChannelId,
    string? MessageId,
    string Title,
    string Description,
    DiscordRolePanelModes Mode,
    DiscordRolePanelStyles Style,
    IReadOnlyList<DiscordRolePanelOption> Options);

/// <summary>
/// Defines Discord channel targeting and exemption rules for standalone moderation.
/// </summary>
/// <param name="Enabled">Whether standalone Discord message moderation is enabled.</param>
/// <param name="TargetChannelIds">Optional explicit channel allowlist; when empty, applies to all non-exempt guild channels.</param>
/// <param name="ExemptChannelIds">Channel IDs exempted from moderation.</param>
/// <param name="ExemptRoleIds">Role IDs exempted from moderation.</param>
/// <param name="DeleteFlaggedMessages">Whether flagged messages are deleted automatically.</param>
/// <param name="IngestAutoModEvents">Whether native Discord AutoMod events feed unified strike and trigger tracking.</param>
public sealed record DiscordModerationConfig(
    bool Enabled = true,
    IReadOnlyList<string>? TargetChannelIds = null,
    IReadOnlyList<string>? ExemptChannelIds = null,
    IReadOnlyList<string>? ExemptRoleIds = null,
    bool DeleteFlaggedMessages = true,
    bool IngestAutoModEvents = true);

/// <summary>
/// Defines welcome and leave message templates for guild member lifecycle events.
/// </summary>
/// <param name="WelcomeEnabled">Whether welcome messages are enabled.</param>
/// <param name="WelcomeChannelId">The channel snowflake ID for welcome messages.</param>
/// <param name="WelcomeTemplate">The welcome message template.</param>
/// <param name="LeaveEnabled">Whether leave messages are enabled.</param>
/// <param name="LeaveChannelId">The channel snowflake ID for leave messages.</param>
/// <param name="LeaveTemplate">The leave message template.</param>
public sealed record DiscordWelcomeLeaveConfig(
    bool WelcomeEnabled = false,
    string? WelcomeChannelId = null,
    string? WelcomeTemplate = null,
    bool LeaveEnabled = false,
    string? LeaveChannelId = null,
    string? LeaveTemplate = null);

/// <summary>
/// Defines a sticky message pinned at the bottom of a Discord channel.
/// </summary>
/// <param name="ChannelId">The target Discord channel snowflake ID.</param>
/// <param name="Content">The sticky message content.</param>
/// <param name="MessageInterval">Minimum number of non-bot messages before re-posting the sticky message.</param>
/// <param name="CooldownSeconds">Minimum elapsed seconds before re-posting the sticky message.</param>
/// <param name="Enabled">Whether this sticky message is active.</param>
public sealed record DiscordStickyMessageConfig(
    string ChannelId,
    string Content,
    int MessageInterval = 5,
    int CooldownSeconds = 60,
    bool Enabled = true);

/// <summary>
/// Defines Discord moderator audit log routing and message cache exclusions.
/// </summary>
/// <param name="Enabled">Whether Discord audit log forwarding is enabled.</param>
/// <param name="AuditChannelId">The target Discord channel snowflake ID for audit log embeds.</param>
/// <param name="ExcludedCacheChannelIds">Channel IDs excluded from the bounded message cache.</param>
/// <param name="LogMessageEdits">Whether message edits are logged.</param>
/// <param name="LogMessageDeletes">Whether message deletions and bulk deletions are logged.</param>
/// <param name="LogMemberEvents">Whether member join, leave, and role changes are logged.</param>
/// <param name="LogAutoModEvents">Whether native AutoMod action executions are logged.</param>
public sealed record DiscordAuditLogConfig(
    bool Enabled = false,
    string? AuditChannelId = null,
    IReadOnlyList<string>? ExcludedCacheChannelIds = null,
    bool LogMessageEdits = true,
    bool LogMessageDeletes = true,
    bool LogMemberEvents = true,
    bool LogAutoModEvents = true);

/// <summary>
/// Defines a single role-sync mapping from a streaming entitlement or XP rank to a Discord guild role.
/// </summary>
/// <param name="SourceKind">Entitlement source kind (for example, <c>twitch_sub_tier_1</c>, <c>youtube_member</c>, <c>vip</c>, <c>moderator</c>, or <c>xp_rank</c>).</param>
/// <param name="SourceValue">Optional qualifier (for example, tier name or rank title).</param>
/// <param name="DiscordRoleId">The target Discord guild role snowflake ID.</param>
public sealed record DiscordRoleSyncMapping(
    string SourceKind,
    string? SourceValue,
    string DiscordRoleId);

/// <summary>
/// Defines Discord role synchronization settings including expiration grace periods.
/// </summary>
/// <param name="Enabled">Whether entitlement and XP rank role synchronization is enabled.</param>
/// <param name="ExpirationGracePeriodMinutes">Minutes to wait after an entitlement expires before removing the Discord role.</param>
/// <param name="Mappings">Configured role synchronization mappings.</param>
public sealed record DiscordRoleSyncConfig(
    bool Enabled = false,
    int ExpirationGracePeriodMinutes = 1440,
    IReadOnlyList<DiscordRoleSyncMapping>? Mappings = null);

/// <summary>
/// Defines stream go-live announcement behavior in Discord when attached as an add-on.
/// </summary>
/// <param name="Enabled">Whether live stream announcements are enabled.</param>
/// <param name="AnnouncementChannelId">The Discord channel snowflake ID where go-live cards are posted.</param>
/// <param name="MessageTemplate">Optional message content posted above the live embed (for example, role ping).</param>
/// <param name="DeleteOnOffline">When <see langword="true"/>, deletes the announcement on stream end; otherwise edits it into an offline/VOD summary card.</param>
public sealed record DiscordLiveAnnouncementConfig(
    bool Enabled = false,
    string? AnnouncementChannelId = null,
    string? MessageTemplate = null,
    bool DeleteOnOffline = false);

/// <summary>
/// Defines automatic content feed posting for streaming and social platforms.
/// </summary>
/// <param name="Enabled">Whether automated content feed posting is enabled.</param>
/// <param name="TwitchClipsChannelId">Legacy target Discord channel ID for Twitch clips.</param>
/// <param name="YouTubeVideosChannelId">Legacy target Discord channel ID for YouTube videos and Shorts.</param>
/// <param name="MaxItemsPerPoll">Maximum number of items inspected per platform per poll.</param>
/// <param name="PlatformChannelIds">Optional per-platform default Discord channel snowflake IDs keyed by platform ID.</param>
/// <param name="PlatformActivityChannelIds">Optional per-platform and per-activity-type Discord channel snowflake ID overrides (for example, <c>posts</c>, <c>mentions</c>, <c>reposts</c>, <c>clip</c>, or <c>video</c>).</param>
public sealed record DiscordContentFeedConfig(
    bool Enabled = false,
    string? TwitchClipsChannelId = null,
    string? YouTubeVideosChannelId = null,
    int MaxItemsPerPoll = 5,
    IReadOnlyDictionary<string, string>? PlatformChannelIds = null,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? PlatformActivityChannelIds = null)
{
    /// <summary>
    /// Canonical alias for singular <c>post</c> activity keys.
    /// </summary>
    private static readonly string[] _postsAliases = ["posts"];

    /// <summary>
    /// Canonical alias for plural <c>posts</c> activity keys.
    /// </summary>
    private static readonly string[] _postAliases = ["post"];

    /// <summary>
    /// Canonical alias for singular mention-like activity keys (<c>mention</c>, <c>reply</c>, <c>quote</c>).
    /// </summary>
    private static readonly string[] _mentionsAliases = ["mentions"];

    /// <summary>
    /// Canonical aliases for plural <c>mentions</c> activity keys.
    /// </summary>
    private static readonly string[] _mentionAliases = ["mention", "reply", "quote"];

    /// <summary>
    /// Canonical alias for singular <c>repost</c> activity keys.
    /// </summary>
    private static readonly string[] _repostsAliases = ["reposts"];

    /// <summary>
    /// Canonical alias for plural <c>reposts</c> activity keys.
    /// </summary>
    private static readonly string[] _repostAliases = ["repost"];

    /// <summary>
    /// Canonical alias for singular <c>clip</c> activity keys.
    /// </summary>
    private static readonly string[] _clipsAliases = ["clips"];

    /// <summary>
    /// Canonical alias for plural <c>clips</c> activity keys.
    /// </summary>
    private static readonly string[] _clipAliases = ["clip"];

    /// <summary>
    /// Canonical alias for singular video-like activity keys (<c>video</c>, <c>short</c>).
    /// </summary>
    private static readonly string[] _videosAliases = ["videos"];

    /// <summary>
    /// Canonical aliases for plural <c>videos</c> activity keys.
    /// </summary>
    private static readonly string[] _videoAliases = ["video", "short"];

    /// <summary>
    /// Resolves the target Discord channel ID for <paramref name="platformId"/> and optional
    /// <paramref name="contentType"/> in precedence order: activity override, platform default, then legacy fallback.
    /// </summary>
    /// <param name="platformId">The source platform identifier.</param>
    /// <param name="contentType">Optional content or activity type (for example, <c>posts</c>, <c>mentions</c>, <c>reposts</c>, <c>clip</c>, or <c>video</c>).</param>
    /// <returns>The trimmed Discord channel ID when configured; otherwise, <see langword="null"/>.</returns>
    public string? ResolveChannelId(string platformId, string? contentType = null)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return null;
        }

        string normalizedPlatform = platformId.Trim();

        if (!string.IsNullOrWhiteSpace(contentType)
            && TryGetCaseInsensitiveValue(this.PlatformActivityChannelIds, normalizedPlatform, out IReadOnlyDictionary<string, string>? activityChannels)
            && activityChannels is not null)
        {
            string normalizedContentType = contentType.Trim();
            if (TryGetNonEmptyChannel(activityChannels, normalizedContentType, out string? exactChannelId))
            {
                return exactChannelId;
            }

            foreach (string alias in GetContentTypeAliases(normalizedContentType))
            {
                if (TryGetNonEmptyChannel(activityChannels, alias, out string? aliasChannelId))
                {
                    return aliasChannelId;
                }
            }
        }

        return TryGetNonEmptyChannel(this.PlatformChannelIds, normalizedPlatform, out string? platformChannelId)
            ? platformChannelId
            : this.ResolveLegacyChannelId(normalizedPlatform);
    }

    /// <summary>
    /// Determines whether at least one valid Discord channel snowflake is configured for <paramref name="platformId"/>
    /// across legacy Twitch/YouTube fields, platform defaults, or activity overrides.
    /// </summary>
    /// <param name="platformId">The source platform identifier.</param>
    /// <returns><see langword="true"/> when at least one valid Discord channel snowflake exists; otherwise, <see langword="false"/>.</returns>
    public bool HasAnyChannelForPlatform(string platformId)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return false;
        }

        string normalizedPlatform = platformId.Trim();

        if (IsValidChannelId(this.ResolveLegacyChannelId(normalizedPlatform)))
        {
            return true;
        }

        if (TryGetNonEmptyChannel(this.PlatformChannelIds, normalizedPlatform, out string? platformChannelId)
            && IsValidChannelId(platformChannelId))
        {
            return true;
        }

        if (TryGetCaseInsensitiveValue(this.PlatformActivityChannelIds, normalizedPlatform, out IReadOnlyDictionary<string, string>? activityChannels)
            && activityChannels is not null)
        {
            foreach (string value in activityChannels.Values)
            {
                if (IsValidChannelId(value))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves legacy channel ID properties for <c>twitch</c> and <c>youtube</c>.
    /// </summary>
    /// <param name="platformId">The trimmed platform identifier.</param>
    /// <returns>The trimmed legacy channel ID when configured; otherwise, <see langword="null"/>.</returns>
    private string? ResolveLegacyChannelId(string platformId) =>
        string.Equals(platformId, "twitch", StringComparison.OrdinalIgnoreCase)
            ? string.IsNullOrWhiteSpace(this.TwitchClipsChannelId) ? null : this.TwitchClipsChannelId.Trim()
            : string.Equals(platformId, "youtube", StringComparison.OrdinalIgnoreCase)
                ? string.IsNullOrWhiteSpace(this.YouTubeVideosChannelId) ? null : this.YouTubeVideosChannelId.Trim()
                : null;

    /// <summary>
    /// Returns canonical aliases for <paramref name="contentType"/>.
    /// </summary>
    /// <param name="contentType">The trimmed content or activity type.</param>
    /// <returns>The matching canonical alias names, or an empty array when none apply.</returns>
    private static string[] GetContentTypeAliases(string contentType) =>
        contentType.ToUpperInvariant() switch
        {
            "POST" => _postsAliases,
            "POSTS" => _postAliases,
            "MENTION" or "REPLY" or "QUOTE" => _mentionsAliases,
            "MENTIONS" => _mentionAliases,
            "REPOST" => _repostsAliases,
            "REPOSTS" => _repostAliases,
            "CLIP" => _clipsAliases,
            "CLIPS" => _clipAliases,
            "VIDEO" or "SHORT" => _videosAliases,
            "VIDEOS" => _videoAliases,
            _ => [],
        };

    /// <summary>
    /// Looks up a dictionary entry using trimmed case-insensitive ordinal key matching.
    /// </summary>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <param name="dictionary">The optional source dictionary.</param>
    /// <param name="key">The trimmed key to match.</param>
    /// <param name="value">When this method returns <see langword="true"/>, the matching value.</param>
    /// <returns><see langword="true"/> if a matching key was found; otherwise, <see langword="false"/>.</returns>
    private static bool TryGetCaseInsensitiveValue<TValue>(
        IReadOnlyDictionary<string, TValue>? dictionary,
        string key,
        [MaybeNullWhen(false)] out TValue value)
    {
        if (dictionary is not null)
        {
            foreach (KeyValuePair<string, TValue> entry in dictionary)
            {
                if (!string.IsNullOrWhiteSpace(entry.Key)
                    && string.Equals(entry.Key.Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    value = entry.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Attempts to read a trimmed non-whitespace channel ID from <paramref name="dictionary"/> by case-insensitive key.
    /// </summary>
    /// <param name="dictionary">The optional source dictionary.</param>
    /// <param name="key">The trimmed key to look up.</param>
    /// <param name="channelId">When this method returns <see langword="true"/>, the trimmed channel ID.</param>
    /// <returns><see langword="true"/> if a non-whitespace value was found; otherwise, <see langword="false"/>.</returns>
    private static bool TryGetNonEmptyChannel(
        IReadOnlyDictionary<string, string>? dictionary,
        string key,
        [NotNullWhen(true)] out string? channelId)
    {
        if (TryGetCaseInsensitiveValue(dictionary, key, out string? value) && !string.IsNullOrWhiteSpace(value))
        {
            channelId = value.Trim();
            return true;
        }

        channelId = null;
        return false;
    }

    /// <summary>
    /// Determines whether <paramref name="channelId"/> trims to a valid Discord snowflake.
    /// </summary>
    /// <param name="channelId">The candidate channel ID.</param>
    /// <returns><see langword="true"/> when valid; otherwise, <see langword="false"/>.</returns>
    private static bool IsValidChannelId(string? channelId) =>
        !string.IsNullOrWhiteSpace(channelId) && DiscordSnowflake.IsValid(channelId.Trim());
}

/// <summary>
/// Defines one-way or bidirectional chat relay settings between a Discord channel and streaming chat.
/// </summary>
/// <param name="Enabled">Whether chat relay is enabled.</param>
/// <param name="DiscordChannelId">The Discord channel snowflake ID participating in the relay.</param>
/// <param name="WebhookId">The validated guild-scoped Discord webhook snowflake ID used to impersonate streaming chatters.</param>
/// <param name="WebhookToken">The webhook execution token.</param>
/// <param name="RelayStreamToDiscord">Whether streaming chat messages are relayed to Discord.</param>
/// <param name="RelayDiscordToStream">Whether Discord messages in <paramref name="DiscordChannelId"/> are relayed to streaming chat.</param>
/// <param name="TargetStreamPlatformId">Optional streaming platform ID for Discord-to-stream relay (or <see langword="null"/> for active primary).</param>
/// <param name="BlockedUserIds">Platform user IDs excluded from relay.</param>
public sealed record DiscordChatRelayConfig(
    bool Enabled = false,
    string? DiscordChannelId = null,
    string? WebhookId = null,
    string? WebhookToken = null,
    bool RelayStreamToDiscord = true,
    bool RelayDiscordToStream = false,
    string? TargetStreamPlatformId = null,
    IReadOnlyList<string>? BlockedUserIds = null);

/// <summary>
/// Aggregated snapshot displayed by Discord Razor pages and dashboard widgets.
/// </summary>
/// <param name="IsConnected">Whether the workspace has a bound guild and bot session.</param>
/// <param name="ActiveRole">The active <see cref="PlatformRole"/> of Discord in the workspace.</param>
/// <param name="GuildId">The bound Discord guild snowflake ID, if connected.</param>
/// <param name="GuildName">The bound Discord guild display name, if available.</param>
/// <param name="BotConnected">Whether the bot Gateway shard is currently connected.</param>
/// <param name="IsCustomBot">Whether the workspace uses a custom bot override.</param>
/// <param name="CachedMessageCount">Current number of cached messages in the bounded message cache.</param>
/// <param name="RoleMappings">Configured Discord role mappings.</param>
/// <param name="SlashCommands">Configured standalone Discord slash commands.</param>
/// <param name="RolePanels">Configured Discord role panels.</param>
/// <param name="Moderation">Moderation settings.</param>
/// <param name="WelcomeLeave">Welcome and leave template settings.</param>
/// <param name="StickyMessages">Configured sticky messages.</param>
/// <param name="AuditLog">Audit log configuration.</param>
/// <param name="RoleSync">Add-on role sync configuration.</param>
/// <param name="LiveAnnouncement">Add-on live announcement configuration.</param>
/// <param name="ContentFeed">Add-on content feed poster configuration.</param>
/// <param name="ChatRelay">Add-on chat relay configuration.</param>
public sealed record DiscordWorkspaceSummary(
    bool IsConnected,
    PlatformRole ActiveRole,
    string? GuildId,
    string? GuildName,
    bool BotConnected,
    bool IsCustomBot,
    int CachedMessageCount,
    DiscordRoleMappingConfig RoleMappings,
    IReadOnlyList<DiscordSlashCommandDefinition> SlashCommands,
    IReadOnlyList<DiscordRolePanelConfig> RolePanels,
    DiscordModerationConfig Moderation,
    DiscordWelcomeLeaveConfig WelcomeLeave,
    IReadOnlyList<DiscordStickyMessageConfig> StickyMessages,
    DiscordAuditLogConfig AuditLog,
    DiscordRoleSyncConfig RoleSync,
    DiscordLiveAnnouncementConfig LiveAnnouncement,
    DiscordContentFeedConfig ContentFeed,
    DiscordChatRelayConfig ChatRelay);
