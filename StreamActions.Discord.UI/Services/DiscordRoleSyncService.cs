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
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Synchronizes streaming entitlements (Twitch subscribers, YouTube members, VIPs, Moderators) and loyalty XP milestone ranks
/// (<see cref="ILoyaltyRankProvider"/> / <see cref="ViewerLevelUpEvent"/>) to Discord guild roles with
/// <see cref="DiscordRoleHierarchy"/> enforcement and <see cref="TimeProvider"/>-tracked expiration grace periods.
/// </summary>
public sealed partial class DiscordRoleSyncService
{
    #region Public Constants

    /// <summary>
    /// Key-value table storing pending role expiration grace-period deadlines.
    /// </summary>
    public const string GraceTable = "discord_role_sync_grace";

    /// <summary>
    /// Key-value section storing pending grace-period removals.
    /// </summary>
    public const string GraceSection = "pending";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing role-sync configuration.
    /// </summary>
    private const string _roleSyncSection = "role_sync";

    /// <summary>
    /// Variable storing serialized <see cref="DiscordRoleSyncConfig"/>.
    /// </summary>
    private const string _configVariable = "config";

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting configuration and expiration grace deadlines.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Optional loyalty rank provider for resolving viewer XP ranks.
    /// </summary>
    private readonly ILoyaltyRankProvider? _loyaltyRankProvider;

    /// <summary>
    /// Optional service scope factory for resolving workspace sessions.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Time provider driving expiration grace periods and temporary roles.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for role synchronization diagnostics.
    /// </summary>
    private readonly ILogger<DiscordRoleSyncService> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRoleSyncService"/> class for dependency injection.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="loyaltyRankProvider">Optional loyalty rank provider.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordRoleSyncService(
        IWorkspaceKeyValueStore kvStore,
        IServiceScopeFactory scopeFactory,
        ILoyaltyRankProvider? loyaltyRankProvider = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordRoleSyncService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._kvStore = kvStore;
        this._scopeFactory = scopeFactory;
        this._loyaltyRankProvider = loyaltyRankProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordRoleSyncService>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRoleSyncService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="loyaltyRankProvider">Optional loyalty rank provider.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordRoleSyncService(
        IWorkspaceKeyValueStore kvStore,
        IDiscordWorkspaceSessionProvider sessionProvider,
        ILoyaltyRankProvider? loyaltyRankProvider = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordRoleSyncService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._sessionProvider = sessionProvider;
        this._loyaltyRankProvider = loyaltyRankProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordRoleSyncService>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Loads the <see cref="DiscordRoleSyncConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordRoleSyncConfig"/>.</returns>
    public async ValueTask<DiscordRoleSyncConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _roleSyncSection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? new DiscordRoleSyncConfig()
            : JsonSerializer.Deserialize<DiscordRoleSyncConfig>(json, _jsonOptions) ?? new DiscordRoleSyncConfig();
    }

    /// <summary>
    /// Saves <paramref name="config"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The role sync configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveConfigAsync(
        Guid workspaceId,
        DiscordRoleSyncConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _roleSyncSection, _configVariable, JsonSerializer.Serialize(config, _jsonOptions), cancellationToken);
    }

    /// <summary>
    /// Evaluates active entitlements and optional XP rank for <paramref name="discordUserId"/>,
    /// assigns newly earned roles, cancels any pending grace-period removals for active entitlements,
    /// and schedules grace-period removals for expired mapped roles while strictly enforcing <see cref="DiscordRoleHierarchy"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="discordUserId">The target Discord user snowflake ID.</param>
    /// <param name="activeEntitlements">Active entitlement keys (for example, <c>twitch_sub_tier_1</c>, <c>youtube_member</c>, <c>vip</c>, <c>moderator</c>).</param>
    /// <param name="streamPlatformId">Optional streaming platform identifier for XP rank lookup.</param>
    /// <param name="streamUserIdOrLogin">Optional streaming user ID or login for XP rank lookup.</param>
    /// <param name="explicitRankTitle">Optional explicit XP rank title (for example, from <see cref="ViewerLevelUpEvent.NewRankTitle"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of Discord role mutations or grace-period schedules performed.</returns>
    public async ValueTask<int> SyncMemberEntitlementsAsync(
        Guid workspaceId,
        string discordUserId,
        IReadOnlyCollection<string> activeEntitlements,
        string? streamPlatformId = null,
        string? streamUserIdOrLogin = null,
        string? explicitRankTitle = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(discordUserId);
        ArgumentNullException.ThrowIfNull(activeEntitlements);

        DiscordRoleSyncConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || config.Mappings is not { Count: > 0 })
        {
            return 0;
        }

        string? rankTitle = explicitRankTitle;
        if (string.IsNullOrWhiteSpace(rankTitle)
            && this._loyaltyRankProvider is not null
            && !string.IsNullOrWhiteSpace(streamPlatformId)
            && !string.IsNullOrWhiteSpace(streamUserIdOrLogin))
        {
            rankTitle = await this._loyaltyRankProvider
                .GetRankTitleAsync(workspaceId, streamPlatformId, streamUserIdOrLogin, cancellationToken)
                .ConfigureAwait(false);
        }

        HashSet<string> activeSet = new(activeEntitlements, StringComparer.OrdinalIgnoreCase);
        HashSet<string> desiredRoleIds = new(StringComparer.Ordinal);
        HashSet<string> allMappedRoleIds = new(StringComparer.Ordinal);

        foreach (DiscordRoleSyncMapping mapping in config.Mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.DiscordRoleId) || !DiscordSnowflake.IsValid(mapping.DiscordRoleId))
            {
                continue;
            }

            string roleId = mapping.DiscordRoleId.Trim();
            _ = allMappedRoleIds.Add(roleId);

            bool matches = string.Equals(mapping.SourceKind, "xp_rank", StringComparison.OrdinalIgnoreCase)
                ? !string.IsNullOrWhiteSpace(rankTitle)
                  && (string.IsNullOrWhiteSpace(mapping.SourceValue)
                      || string.Equals(rankTitle.Trim(), mapping.SourceValue.Trim(), StringComparison.OrdinalIgnoreCase))
                : activeSet.Contains(mapping.SourceKind);

            if (matches)
            {
                _ = desiredRoleIds.Add(roleId);
            }
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return 0;
        }

        await using (lease.ConfigureAwait(false))
        {
            (IReadOnlyList<DiscordRole> guildRoles, IReadOnlyCollection<string> botRoles, bool botIsOwner) =
                await LoadBotHierarchyContextAsync(lease, cancellationToken).ConfigureAwait(false);

            DiscordGuildMember member = await lease.RestClient
                .GetGuildMemberAsync(lease.GuildId, discordUserId.Trim(), lease.WorkspaceRateLimitKey, cancellationToken)
                .ConfigureAwait(false);

            HashSet<string> currentRoles = new(member.Roles ?? [], StringComparer.Ordinal);
            int changes = 0;

            foreach (string roleId in desiredRoleIds)
            {
                string graceKey = $"{discordUserId.Trim()}:{roleId}";
                _ = await this._kvStore.DeleteAsync(workspaceId, GraceTable, GraceSection, graceKey, cancellationToken).ConfigureAwait(false);

                if (currentRoles.Contains(roleId))
                {
                    continue;
                }

                if (!DiscordRoleMappingService.CanManageTargetRole(guildRoles, botRoles, roleId, botIsOwner))
                {
                    LogHierarchyBlocked(this._logger, workspaceId, roleId);
                    continue;
                }

                await lease.RestClient
                    .AddGuildMemberRoleAsync(lease.GuildId, discordUserId.Trim(), roleId, "Discord entitlement role sync", lease.WorkspaceRateLimitKey, cancellationToken)
                    .ConfigureAwait(false);
                changes++;
            }

            foreach (string roleId in allMappedRoleIds)
            {
                if (desiredRoleIds.Contains(roleId) || !currentRoles.Contains(roleId))
                {
                    continue;
                }

                if (!DiscordRoleMappingService.CanManageTargetRole(guildRoles, botRoles, roleId, botIsOwner))
                {
                    LogHierarchyBlocked(this._logger, workspaceId, roleId);
                    continue;
                }

                if (config.ExpirationGracePeriodMinutes <= 0)
                {
                    await lease.RestClient
                        .RemoveGuildMemberRoleAsync(lease.GuildId, discordUserId.Trim(), roleId, "Entitlement expired", lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    changes++;
                }
                else
                {
                    string graceKey = $"{discordUserId.Trim()}:{roleId}";
                    string? existingDeadline = await this._kvStore
                        .GetStringAsync(workspaceId, GraceTable, GraceSection, graceKey, ct: cancellationToken)
                        .ConfigureAwait(false);

                    if (string.IsNullOrWhiteSpace(existingDeadline))
                    {
                        DateTimeOffset removeAtUtc = this._timeProvider.GetUtcNow().AddMinutes(config.ExpirationGracePeriodMinutes);
                        await this._kvStore
                            .SetAsync(workspaceId, GraceTable, GraceSection, graceKey, removeAtUtc.ToString("O", CultureInfo.InvariantCulture), cancellationToken)
                            .ConfigureAwait(false);
                        changes++;
                    }
                }
            }

            return changes;
        }
    }

    /// <summary>
    /// Handles a <see cref="ViewerLevelUpEvent"/> by syncing the viewer's newly unlocked XP rank title to Discord roles.
    /// </summary>
    /// <param name="levelUpEvent">The viewer level-up event.</param>
    /// <param name="discordUserId">The viewer's linked Discord user snowflake ID.</param>
    /// <param name="activeEntitlements">Any currently held stream entitlements.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of role mutations performed.</returns>
    public ValueTask<int> HandleViewerLevelUpAsync(
        ViewerLevelUpEvent levelUpEvent,
        string discordUserId,
        IReadOnlyCollection<string>? activeEntitlements = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(levelUpEvent);

        return this.SyncMemberEntitlementsAsync(
            levelUpEvent.WorkspaceId,
            discordUserId,
            activeEntitlements ?? [],
            levelUpEvent.PlatformId,
            levelUpEvent.PlatformUserId,
            levelUpEvent.NewRankTitle,
            cancellationToken);
    }

    /// <summary>
    /// Processes all expired grace-period role removals and temporary roles for <paramref name="workspaceId"/>
    /// whose deadlines have passed according to <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of expired roles removed.</returns>
    public async ValueTask<int> ProcessExpiredRemovalsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        int removed = 0;
        removed += await this.SweepExpirationTableAsync(workspaceId, GraceTable, GraceSection, "Entitlement grace period elapsed", cancellationToken).ConfigureAwait(false);
        removed += await this.SweepExpirationTableAsync(workspaceId, DiscordActionBlockCatalogFactory.TempRolesTable, DiscordActionBlockCatalogFactory.TempRolesSection, "Temporary role expired", cancellationToken).ConfigureAwait(false);
        return removed;
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Sweeps a key-value expiration table and removes any role whose UTC deadline has passed.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Expiration sweep logs individual removal failures and continues processing remaining entries.")]
    private async ValueTask<int> SweepExpirationTableAsync(
        Guid workspaceId,
        string table,
        string section,
        string reason,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> keys = await this._kvStore
            .GetKeysAsync(workspaceId, table, section, cancellationToken)
            .ConfigureAwait(false);

        if (keys.Count == 0)
        {
            return 0;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<(string Key, string UserId, string RoleId)> dueEntries = [];

        foreach (string key in keys)
        {
            string? rawDeadline = await this._kvStore
                .GetStringAsync(workspaceId, table, section, key, ct: cancellationToken)
                .ConfigureAwait(false);

            if (!DateTimeOffset.TryParse(rawDeadline, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset deadline))
            {
                continue;
            }

            if (deadline > now)
            {
                continue;
            }

            string[] parts = key.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && DiscordSnowflake.IsValid(parts[0]) && DiscordSnowflake.IsValid(parts[1]))
            {
                dueEntries.Add((key, parts[0], parts[1]));
            }
        }

        if (dueEntries.Count == 0)
        {
            return 0;
        }

        DiscordWorkspaceSessionLease? lease = await this.AcquireLeaseAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return 0;
        }

        await using (lease.ConfigureAwait(false))
        {
            (IReadOnlyList<DiscordRole> guildRoles, IReadOnlyCollection<string> botRoles, bool botIsOwner) =
                await LoadBotHierarchyContextAsync(lease, cancellationToken).ConfigureAwait(false);

            int removedCount = 0;
            foreach ((string key, string userId, string roleId) in dueEntries)
            {
                if (!DiscordRoleMappingService.CanManageTargetRole(guildRoles, botRoles, roleId, botIsOwner))
                {
                    LogHierarchyBlocked(this._logger, workspaceId, roleId);
                    continue;
                }

                try
                {
                    await lease.RestClient
                        .RemoveGuildMemberRoleAsync(lease.GuildId, userId, roleId, reason, lease.WorkspaceRateLimitKey, cancellationToken)
                        .ConfigureAwait(false);
                    _ = await this._kvStore.DeleteAsync(workspaceId, table, section, key, cancellationToken).ConfigureAwait(false);
                    removedCount++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogExpirationRemovalFailed(this._logger, workspaceId, userId, roleId, ex);
                }
            }

            return removedCount;
        }
    }

    /// <summary>
    /// Loads guild roles and bot member hierarchy context.
    /// </summary>
    private static async ValueTask<(IReadOnlyList<DiscordRole> GuildRoles, IReadOnlyCollection<string> BotRoles, bool BotIsOwner)> LoadBotHierarchyContextAsync(
        DiscordWorkspaceSessionLease lease,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<DiscordRole> guildRoles = await lease.RestClient
            .GetGuildRolesAsync(lease.GuildId, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        DiscordGuild guild = await lease.RestClient
            .GetGuildAsync(lease.GuildId, withCounts: false, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        DiscordUser botUser = await lease.RestClient
            .GetCurrentUserAsync(lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(botUser.Id))
        {
            return (guildRoles, [], false);
        }

        bool isOwner = string.Equals(guild.OwnerId, botUser.Id, StringComparison.Ordinal);
        DiscordGuildMember botMember = await lease.RestClient
            .GetGuildMemberAsync(lease.GuildId, botUser.Id, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        return (guildRoles, botMember.Roles ?? [], isOwner);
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
    /// Logs a warning when role hierarchy rules prevent assigning or removing a role.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked Discord role sync mutation for role {RoleId} in workspace {WorkspaceId} due to role hierarchy.")]
    private static partial void LogHierarchyBlocked(ILogger logger, Guid workspaceId, string roleId);

    /// <summary>
    /// Logs a warning when removing an expired role fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed removing expired role {RoleId} from user {UserId} in workspace {WorkspaceId}.")]
    private static partial void LogExpirationRemovalFailed(ILogger logger, Guid workspaceId, string userId, string roleId, Exception exception);

    #endregion Logging
}
