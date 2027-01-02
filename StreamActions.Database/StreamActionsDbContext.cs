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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Scripting;

namespace StreamActions.Database;

/// <summary>
/// Entity Framework Core database context for StreamActions persistence.
/// </summary>
public class StreamActionsDbContext : DbContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StreamActionsDbContext"/> class.
    /// </summary>
    /// <param name="options">The options to be used by this context.</param>
    public StreamActionsDbContext(DbContextOptions<StreamActionsDbContext> options)
        : base(options)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamActionsDbContext"/> class for provider-specific subclasses.
    /// </summary>
    /// <param name="options">The non-generic options to be used by the provider subclass.</param>
    protected StreamActionsDbContext(DbContextOptions options)
        : base(options)
    {
    }

    /// <summary>
    /// Gets the workspaces table.
    /// </summary>
    public DbSet<Workspace> Workspaces => this.Set<Workspace>();

    /// <summary>
    /// Gets the workspace platform attachments table.
    /// </summary>
    public DbSet<WorkspacePlatform> WorkspacePlatforms => this.Set<WorkspacePlatform>();

    /// <summary>
    /// Gets the encrypted platform credentials table.
    /// </summary>
    public DbSet<PlatformCredential> PlatformCredentials => this.Set<PlatformCredential>();

    /// <summary>
    /// Gets the workspace secrets table.
    /// </summary>
    public DbSet<WorkspaceSecret> WorkspaceSecrets => this.Set<WorkspaceSecret>();

    /// <summary>
    /// Gets the custom commands table.
    /// </summary>
    public DbSet<CustomCommand> CustomCommands => this.Set<CustomCommand>();

    /// <summary>
    /// Gets the workspace command groups table.
    /// </summary>
    public DbSet<WorkspaceCommandGroup> WorkspaceCommandGroups => this.Set<WorkspaceCommandGroup>();

    /// <summary>
    /// Gets the workspace chat keywords table.
    /// </summary>
    public DbSet<WorkspaceKeyword> WorkspaceKeywords => this.Set<WorkspaceKeyword>();

    /// <summary>
    /// Gets the workspace timers table.
    /// </summary>
    public DbSet<WorkspaceTimer> WorkspaceTimers => this.Set<WorkspaceTimer>();

    /// <summary>
    /// Gets the multi-instance workspace countdown timers table.
    /// </summary>
    public DbSet<WorkspaceCountdownTimer> WorkspaceCountdownTimers => this.Set<WorkspaceCountdownTimer>();

    /// <summary>
    /// Gets the per-platform countdown timer trigger rules table.
    /// </summary>
    public DbSet<WorkspaceCountdownTimerPlatformTrigger> WorkspaceCountdownTimerPlatformTriggers => this.Set<WorkspaceCountdownTimerPlatformTrigger>();

    /// <summary>
    /// Gets the countdown timer trigger history log entries table.
    /// </summary>
    public DbSet<WorkspaceCountdownTimerHistoryEntry> WorkspaceCountdownTimerHistoryEntries => this.Set<WorkspaceCountdownTimerHistoryEntry>();

    /// <summary>
    /// Gets the workspace event pipeline settings table.
    /// </summary>
    public DbSet<WorkspaceEventSettings> WorkspaceEventSettings => this.Set<WorkspaceEventSettings>();

    /// <summary>
    /// Gets the processed platform events table used for replay deduplication.
    /// </summary>
    public DbSet<ProcessedPlatformEvent> ProcessedPlatformEvents => this.Set<ProcessedPlatformEvent>();

    /// <summary>
    /// Gets the workspace counters table.
    /// </summary>
    public DbSet<WorkspaceCounter> WorkspaceCounters => this.Set<WorkspaceCounter>();

    /// <summary>
    /// Gets the workspace viewer profiles table.
    /// </summary>
    public DbSet<WorkspaceViewerProfile> WorkspaceViewerProfiles => this.Set<WorkspaceViewerProfile>();

    /// <summary>
    /// Gets the workspace viewer identities table.
    /// </summary>
    public DbSet<WorkspaceViewerIdentity> WorkspaceViewerIdentities => this.Set<WorkspaceViewerIdentity>();

    /// <summary>
    /// Gets the workspace loyalty store items table.
    /// </summary>
    public DbSet<WorkspaceLoyaltyStoreItem> WorkspaceLoyaltyStoreItems => this.Set<WorkspaceLoyaltyStoreItem>();

    /// <summary>
    /// Gets the workspace loyalty settings table.
    /// </summary>
    public DbSet<WorkspaceLoyaltySettings> WorkspaceLoyaltySettings => this.Set<WorkspaceLoyaltySettings>();

    /// <summary>
    /// Gets the workspace loyalty store redemptions table.
    /// </summary>
    public DbSet<WorkspaceLoyaltyRedemption> WorkspaceLoyaltyRedemptions => this.Set<WorkspaceLoyaltyRedemption>();

    /// <summary>
    /// Gets the workspace engagement concurrency settings table.
    /// </summary>
    public DbSet<WorkspaceEngagementSettings> WorkspaceEngagementSettings => this.Set<WorkspaceEngagementSettings>();

    /// <summary>
    /// Gets the workspace quotes table.
    /// </summary>
    public DbSet<WorkspaceQuote> WorkspaceQuotes => this.Set<WorkspaceQuote>();

    /// <summary>
    /// Gets the workspace viewer queues table.
    /// </summary>
    public DbSet<WorkspaceViewerQueue> WorkspaceViewerQueues => this.Set<WorkspaceViewerQueue>();

    /// <summary>
    /// Gets the workspace viewer queue entries table.
    /// </summary>
    public DbSet<WorkspaceViewerQueueEntry> WorkspaceViewerQueueEntries => this.Set<WorkspaceViewerQueueEntry>();

    /// <summary>
    /// Gets the workspace polls table.
    /// </summary>
    public DbSet<WorkspacePoll> WorkspacePolls => this.Set<WorkspacePoll>();

    /// <summary>
    /// Gets the workspace poll options table.
    /// </summary>
    public DbSet<WorkspacePollOption> WorkspacePollOptions => this.Set<WorkspacePollOption>();

    /// <summary>
    /// Gets the workspace poll votes table.
    /// </summary>
    public DbSet<WorkspacePollVote> WorkspacePollVotes => this.Set<WorkspacePollVote>();

    /// <summary>
    /// Gets the workspace raffles table.
    /// </summary>
    public DbSet<WorkspaceRaffle> WorkspaceRaffles => this.Set<WorkspaceRaffle>();

    /// <summary>
    /// Gets the workspace raffle entries table.
    /// </summary>
    public DbSet<WorkspaceRaffleEntry> WorkspaceRaffleEntries => this.Set<WorkspaceRaffleEntry>();

    /// <summary>
    /// Gets the workspace raffle winners table.
    /// </summary>
    public DbSet<WorkspaceRaffleWinner> WorkspaceRaffleWinners => this.Set<WorkspaceRaffleWinner>();

    /// <summary>
    /// Gets the workspace song request settings table.
    /// </summary>
    public DbSet<WorkspaceSongRequestSettings> WorkspaceSongRequestSettings => this.Set<WorkspaceSongRequestSettings>();

    /// <summary>
    /// Gets the workspace song queue items table.
    /// </summary>
    public DbSet<WorkspaceSongQueueItem> WorkspaceSongQueueItems => this.Set<WorkspaceSongQueueItem>();

    /// <summary>
    /// Gets the workspace song backup playlist items table.
    /// </summary>
    public DbSet<WorkspaceSongBackupItem> WorkspaceSongBackupItems => this.Set<WorkspaceSongBackupItem>();

    /// <summary>
    /// Gets the workspace song blocklist entries table.
    /// </summary>
    public DbSet<WorkspaceSongBlocklistEntry> WorkspaceSongBlocklistEntries => this.Set<WorkspaceSongBlocklistEntry>();

    /// <summary>
    /// Gets the workspace betting pools table.
    /// </summary>
    public DbSet<WorkspaceBettingPool> WorkspaceBettingPools => this.Set<WorkspaceBettingPool>();

    /// <summary>
    /// Gets the workspace betting options table.
    /// </summary>
    public DbSet<WorkspaceBettingOption> WorkspaceBettingOptions => this.Set<WorkspaceBettingOption>();

    /// <summary>
    /// Gets the workspace betting wagers table.
    /// </summary>
    public DbSet<WorkspaceBettingWager> WorkspaceBettingWagers => this.Set<WorkspaceBettingWager>();

    /// <summary>
    /// Gets the workspace minigame settings table.
    /// </summary>
    public DbSet<WorkspaceMinigameSettings> WorkspaceMinigameSettings => this.Set<WorkspaceMinigameSettings>();

    /// <summary>
    /// Gets the workspace key-value entries table.
    /// </summary>
    public DbSet<WorkspaceKeyValueEntry> WorkspaceKeyValueEntries => this.Set<WorkspaceKeyValueEntry>();

    /// <summary>
    /// Gets the workspace audit logs table.
    /// </summary>
    public DbSet<WorkspaceAuditLog> WorkspaceAuditLogs => this.Set<WorkspaceAuditLog>();

    /// <summary>
    /// Gets the workspace verifier tokens table.
    /// </summary>
    public DbSet<WorkspaceVerifierToken> WorkspaceVerifierTokens => this.Set<WorkspaceVerifierToken>();

    /// <summary>
    /// Gets the asynchronous workspace and global instance backup jobs table.
    /// </summary>
    public DbSet<WorkspaceBackupJob> WorkspaceBackupJobs => this.Set<WorkspaceBackupJob>();

    /// <summary>
    /// Gets the panel users table.
    /// </summary>
    public DbSet<PanelUser> PanelUsers => this.Set<PanelUser>();

    /// <summary>
    /// Gets the user login identities table.
    /// </summary>
    public DbSet<UserLoginIdentity> UserLoginIdentities => this.Set<UserLoginIdentity>();

    /// <summary>
    /// Gets the panel user MFA credentials table.
    /// </summary>
    public DbSet<PanelUserMfaCredential> PanelUserMfaCredentials => this.Set<PanelUserMfaCredential>();

    /// <summary>
    /// Gets the panel user sessions table.
    /// </summary>
    public DbSet<PanelUserSession> PanelUserSessions => this.Set<PanelUserSession>();

    /// <summary>
    /// Gets the permission groups table.
    /// </summary>
    public DbSet<PermissionGroup> PermissionGroups => this.Set<PermissionGroup>();

    /// <summary>
    /// Gets the permission grants table.
    /// </summary>
    public DbSet<PermissionGrant> PermissionGrants => this.Set<PermissionGrant>();

    /// <summary>
    /// Gets the workspace global group assignments table.
    /// </summary>
    public DbSet<WorkspaceGlobalGroupAssignment> WorkspaceGlobalGroupAssignments => this.Set<WorkspaceGlobalGroupAssignment>();

    /// <summary>
    /// Gets the permission group members table.
    /// </summary>
    public DbSet<PermissionGroupMember> PermissionGroupMembers => this.Set<PermissionGroupMember>();

    /// <summary>
    /// Gets the user permission overrides table.
    /// </summary>
    public DbSet<UserPermissionOverride> UserPermissionOverrides => this.Set<UserPermissionOverride>();

    /// <summary>
    /// Gets the workspace platform role rosters table.
    /// </summary>
    public DbSet<WorkspacePlatformRoleRoster> WorkspacePlatformRoleRosters => this.Set<WorkspacePlatformRoleRoster>();

    /// <summary>
    /// Gets the external OIDC providers table.
    /// </summary>
    public DbSet<ExternalOidcProvider> ExternalOidcProviders => this.Set<ExternalOidcProvider>();

    /// <summary>
    /// Gets the plugin states table.
    /// </summary>
    public DbSet<PluginState> PluginStates => this.Set<PluginState>();

    /// <summary>
    /// Gets the configured remote plugin repositories table.
    /// </summary>
    public DbSet<PluginRepositoryEntity> PluginRepositories => this.Set<PluginRepositoryEntity>();

    /// <summary>
    /// Gets the trusted plugin publisher signing keys table.
    /// </summary>
    public DbSet<PluginTrustedKeyEntity> PluginTrustedKeys => this.Set<PluginTrustedKeyEntity>();

    /// <summary>
    /// Gets the instance settings table.
    /// </summary>
    public DbSet<InstanceSettings> InstanceSettings => this.Set<InstanceSettings>();

    /// <summary>
    /// Gets the external HTTP private-endpoint allowlist entries table.
    /// </summary>
    public DbSet<ExternalHttpAllowlistEntry> ExternalHttpAllowlistEntries => this.Set<ExternalHttpAllowlistEntry>();

    /// <summary>
    /// Gets the cached foreign exchange rate fallback entries table.
    /// </summary>
    public DbSet<CurrencyExchangeRateCacheEntry> CurrencyExchangeRateCacheEntries => this.Set<CurrencyExchangeRateCacheEntry>();

    /// <summary>
    /// Gets the Action Block tasks table.
    /// </summary>
    public DbSet<WorkspaceActionBlockTask> WorkspaceActionBlockTasks => this.Set<WorkspaceActionBlockTask>();

    /// <summary>
    /// Gets the Action Block trigger profiles table.
    /// </summary>
    public DbSet<WorkspaceActionBlockProfile> WorkspaceActionBlockProfiles => this.Set<WorkspaceActionBlockProfile>();

    /// <summary>
    /// Gets the Workspace VFS ClearScript scripts table.
    /// </summary>
    public DbSet<WorkspaceScript> WorkspaceScripts => this.Set<WorkspaceScript>();

    /// <summary>
    /// Gets the workspace moderation settings table.
    /// </summary>
    public DbSet<WorkspaceModerationSettings> WorkspaceModerationSettings => this.Set<WorkspaceModerationSettings>();

    /// <summary>
    /// Gets the moderation filter rules table.
    /// </summary>
    public DbSet<ModerationFilterRule> ModerationFilterRules => this.Set<ModerationFilterRule>();

    /// <summary>
    /// Gets the user moderation strike records table.
    /// </summary>
    public DbSet<UserModerationRecord> UserModerationRecords => this.Set<UserModerationRecord>();

    /// <summary>
    /// Gets the temporary moderation permits table.
    /// </summary>
    public DbSet<ModerationPermit> ModerationPermits => this.Set<ModerationPermit>();

    /// <summary>
    /// Gets the moderation blocklist subscriptions table.
    /// </summary>
    public DbSet<BlocklistSubscription> BlocklistSubscriptions => this.Set<BlocklistSubscription>();

    /// <summary>
    /// Gets the workspace OBS WebSocket connection configurations table.
    /// </summary>
    public DbSet<WorkspaceObsConnection> WorkspaceObsConnections => this.Set<WorkspaceObsConnection>();

    /// <summary>
    /// Gets the workspace external HTTP triggers table.
    /// </summary>
    public DbSet<WorkspaceExternalTrigger> WorkspaceExternalTriggers => this.Set<WorkspaceExternalTrigger>();

    /// <summary>
    /// Gets the workspace overlay media VFS assets table.
    /// </summary>
    public DbSet<WorkspaceMediaAsset> WorkspaceMediaAssets => this.Set<WorkspaceMediaAsset>();

    /// <summary>
    /// Gets the unified workspace browser-source overlays table.
    /// </summary>
    public DbSet<WorkspaceOverlay> WorkspaceOverlays => this.Set<WorkspaceOverlay>();

    /// <summary>
    /// Gets the persisted overlay 2D physics cup states table.
    /// </summary>
    public DbSet<WorkspaceOverlayCupState> WorkspaceOverlayCupStates => this.Set<WorkspaceOverlayCupState>();

    /// <summary>
    /// Gets the workspace announcement queue states table.
    /// </summary>
    public DbSet<WorkspaceAnnouncementQueueState> WorkspaceAnnouncementQueueStates => this.Set<WorkspaceAnnouncementQueueState>();

    /// <summary>
    /// Gets the workspace announcement queue items table.
    /// </summary>
    public DbSet<WorkspaceAnnouncementQueueItem> WorkspaceAnnouncementQueueItems => this.Set<WorkspaceAnnouncementQueueItem>();

    /// <summary>
    /// Gets the cluster node membership and heartbeat table.
    /// </summary>
    public DbSet<ClusterNodeEntity> ClusterNodes => this.Set<ClusterNodeEntity>();

    /// <summary>
    /// Gets the cluster virtual partition lease table.
    /// </summary>
    public DbSet<ClusterPartitionLeaseEntity> ClusterPartitionLeases => this.Set<ClusterPartitionLeaseEntity>();

    /// <summary>
    /// Gets the platform-managed conduit and shard coordinator state table.
    /// </summary>
    public DbSet<PlatformConduitStateEntity> PlatformConduitStates => this.Set<PlatformConduitStateEntity>();

    /// <summary>
    /// Gets the platform-managed shard lease table.
    /// </summary>
    public DbSet<PlatformShardLeaseEntity> PlatformShardLeases => this.Set<PlatformShardLeaseEntity>();

    /// <summary>
    /// Applies the shared StreamActions EF Core defaults (<see cref="QueryTrackingBehavior.NoTracking"/> and snake_case naming)
    /// to a <see cref="DbContextOptionsBuilder"/> without modifying options inside <c>OnConfiguring</c> (preserving pooling).
    /// </summary>
    /// <param name="optionsBuilder">The options builder to configure.</param>
    /// <returns>The configured <see cref="DbContextOptionsBuilder"/>.</returns>
    public static DbContextOptionsBuilder ConfigureDefaultOptions(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);

        _ = optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        _ = optionsBuilder.UseSnakeCaseNamingConvention();
        return optionsBuilder;
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        _ = modelBuilder.ApplyConfigurationsFromAssembly(typeof(StreamActionsDbContext).Assembly);
        if (this.Database.IsSqlite())
        {
            // Store audit log timestamps as UTC ticks on SQLite so ORDER BY and retention DELETE execute in SQL.
            _ = modelBuilder.Entity<WorkspaceAuditLog>()
                .Property(static x => x.TimestampUtc)
                .HasConversion(
                    static value => value.UtcDateTime.Ticks,
                    static ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
        }

        base.OnModelCreating(modelBuilder);
    }
}
