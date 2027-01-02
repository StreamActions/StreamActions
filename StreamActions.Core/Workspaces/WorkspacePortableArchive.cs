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

using StreamActions.Core.Auth;
using StreamActions.Core.Betting;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Platforms;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Controls how conflicts on natural keys are handled when importing a <c>.sabackup</c> archive.
/// </summary>
public enum WorkspaceArchiveConflictMode
{
    /// <summary>
    /// Preserves existing records matching a natural key and maps child references to those existing records.
    /// </summary>
    SkipExisting = 0,

    /// <summary>
    /// Updates existing records matching a natural key with values from the archive.
    /// </summary>
    OverwriteExisting = 1,
}

/// <summary>
/// Identifies the category of a credential, secret, token, or encryption key intentionally excluded from a <c>.sabackup</c> archive.
/// </summary>
public enum ExcludedSecretCategory
{
    /// <summary>
    /// Write-only workspace custom secret (<c>$secret.NAME</c>).
    /// </summary>
    WorkspaceSecret = 0,

    /// <summary>
    /// Workspace-scoped platform OAuth access or refresh token.
    /// </summary>
    PlatformOAuthToken = 1,

    /// <summary>
    /// Per-workspace custom platform OAuth application client secret.
    /// </summary>
    WorkspaceCustomPlatformOAuthSecret = 2,

    /// <summary>
    /// Workspace OBS Studio WebSocket connection password.
    /// </summary>
    ObsWebSocketPassword = 3,

    /// <summary>
    /// Workspace-scoped external OpenID Connect client secret.
    /// </summary>
    WorkspaceOidcClientSecret = 4,

    /// <summary>
    /// Workspace-scoped verifier or personal access token.
    /// </summary>
    WorkspaceVerifierToken = 5,

    /// <summary>
    /// Instance-wide platform OAuth application client secret.
    /// </summary>
    InstancePlatformOAuthSecret = 6,

    /// <summary>
    /// Instance-wide default bot account OAuth token.
    /// </summary>
    InstanceBotOAuthToken = 7,

    /// <summary>
    /// Instance-wide external OpenID Connect client secret.
    /// </summary>
    GlobalOidcClientSecret = 8,

    /// <summary>
    /// Root-scoped API or personal access token.
    /// </summary>
    RootApiToken = 9,

    /// <summary>
    /// Host ASP.NET Core Data Protection root encryption key.
    /// </summary>
    DataProtectionRootKey = 10,
}

/// <summary>
/// Describes a secret, token, or key omitted from a <c>.sabackup</c> archive using strictly non-secret metadata.
/// </summary>
/// <param name="Category">The excluded credential category.</param>
/// <param name="Identifier">A stable non-secret identifier (such as secret name, platform key, slug, or token name).</param>
/// <param name="DisplayLabel">A human-readable label for operator follow-up after restore.</param>
/// <param name="ScopeLabel">Optional scope label (such as <c>workspace</c>, <c>global</c>, or <c>workspace:{slug}</c>).</param>
/// <param name="SafeContextJson">Optional JSON metadata containing non-secret context (never plaintext, ciphertext, hashes, or clickable URLs).</param>
public sealed record ExcludedSecretDescriptor(
    ExcludedSecretCategory Category,
    string Identifier,
    string DisplayLabel,
    string? ScopeLabel = null,
    string? SafeContextJson = null);

/// <summary>
/// Configures optional data categories included when exporting a workspace <c>.sabackup</c> archive.
/// </summary>
public sealed record WorkspaceBackupOptions
{
    /// <summary>
    /// Gets a value indicating whether Action Block tasks, trigger profiles, and workspace scripts are included.
    /// </summary>
    public bool IncludeAutomationAndScripts { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether overlays, announcement queue policy, countdown timers, physics cup states, and media asset metadata are included.
    /// </summary>
    public bool IncludeOverlays { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether engagement settings, quotes, loyalty, song requests, minigames, viewers, queues, polls, raffles, betting, and moderation records are included.
    /// </summary>
    public bool IncludeEngagementAndLoyalty { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether raw binary media asset blobs are streamed into <c>blobs/&lt;sha256&gt;</c> entries inside the ZIP archive.
    /// </summary>
    public bool IncludeMediaAssets { get; init; }
}

/// <summary>
/// Configures optional scope inclusions when exporting a global instance <c>.sabackup</c> archive.
/// </summary>
public sealed record GlobalInstanceBackupOptions
{
    /// <summary>
    /// Gets a value indicating whether all workspaces on the instance are bundled under <c>workspaces/&lt;workspaceId:N&gt;/</c>.
    /// </summary>
    public bool IncludeAllWorkspaces { get; init; }

    /// <summary>
    /// Gets the workspace export options applied when <see cref="IncludeAllWorkspaces"/> is <see langword="true"/>.
    /// </summary>
    public WorkspaceBackupOptions WorkspaceOptions { get; init; } = new();
}

/// <summary>
/// Summarizes item counts and excluded secrets resulting from importing a workspace <c>.sabackup</c> archive.
/// </summary>
public sealed class WorkspaceArchiveImportSummary
{
    /// <summary>
    /// Gets or sets the target workspace identifier.
    /// </summary>
    public Guid TargetWorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the source workspace identifier recorded in the archive.
    /// </summary>
    public Guid SourceWorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the source workspace name recorded in the archive.
    /// </summary>
    public string SourceWorkspaceName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the source workspace slug recorded in the archive.
    /// </summary>
    public string SourceWorkspaceSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC timestamp when the archive was exported.
    /// </summary>
    public DateTimeOffset ExportedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the conflict mode used during import.
    /// </summary>
    public WorkspaceArchiveConflictMode ConflictMode { get; set; }

    /// <summary>
    /// Gets or sets the per-entity count of records inserted during import.
    /// </summary>
    public IReadOnlyDictionary<string, int> ImportedCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the per-entity count of records updated under <see cref="WorkspaceArchiveConflictMode.OverwriteExisting"/>.
    /// </summary>
    public IReadOnlyDictionary<string, int> UpdatedCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the per-entity count of records skipped under <see cref="WorkspaceArchiveConflictMode.SkipExisting"/>.
    /// </summary>
    public IReadOnlyDictionary<string, int> SkippedCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the non-secret metadata descriptors for secrets and tokens excluded from the archive.
    /// </summary>
    public IReadOnlyList<ExcludedSecretDescriptor> ExcludedSecrets { get; set; } = [];

    /// <summary>
    /// Gets or sets the legacy <c>$secret.NAME</c> metadata entries referenced by the archive.
    /// </summary>
    public IReadOnlyList<PortableSecretMetadataDto> SecretMetadata { get; set; } = [];

    /// <summary>
    /// Gets or sets the count of binary media blobs restored into the media blob store.
    /// </summary>
    public int RestoredMediaBlobCount { get; set; }
}

/// <summary>
/// Represents a portable <c>.sabackup</c> workspace archive manifest for streaming ZIP export and import without secret leakage.
/// </summary>
public sealed class WorkspacePortableArchive
{
    /// <summary>
    /// Gets or sets the archive schema version (<c>1</c>).
    /// </summary>
    public int FormatVersion { get; set; } = 1;

    /// <summary>
    /// Gets or sets the archive scope (<see cref="BackupArchiveScope.Workspace"/>).
    /// </summary>
    public BackupArchiveScope ArchiveScope { get; set; } = BackupArchiveScope.Workspace;

    /// <summary>
    /// Gets or sets the UTC timestamp when the archive was exported.
    /// </summary>
    public DateTimeOffset ExportedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the source workspace identifier.
    /// </summary>
    public Guid SourceWorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the workspace display name.
    /// </summary>
    public string WorkspaceName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the workspace slug.
    /// </summary>
    public string WorkspaceSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the primary platform identifier of the workspace.
    /// </summary>
    public string PrimaryPlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the export options used to produce this manifest.
    /// </summary>
    public WorkspaceBackupOptions? Options { get; set; }

    /// <summary>
    /// Gets or sets the exported portable workspace settings.
    /// </summary>
    public PortableWorkspaceSettingsDto? WorkspaceSettings { get; set; }

    /// <summary>
    /// Gets or sets the exported command groups.
    /// </summary>
    public IReadOnlyList<PortableCommandGroupDto> CommandGroups { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported custom commands.
    /// </summary>
    public IReadOnlyList<PortableCommandDto> Commands { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace timers.
    /// </summary>
    public IReadOnlyList<PortableTimerDto> Timers { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace chat keywords.
    /// </summary>
    public IReadOnlyList<PortableKeywordDto> Keywords { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace-scoped permission groups.
    /// </summary>
    public IReadOnlyList<PortablePermissionGroupDto> PermissionGroups { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported permission grants for <see cref="PermissionGroups"/>.
    /// </summary>
    public IReadOnlyList<PortablePermissionGrantDto> PermissionGrants { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported explicit members for <see cref="PermissionGroups"/>.
    /// </summary>
    public IReadOnlyList<PortablePermissionGroupMemberDto> PermissionGroupMembers { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported per-user workspace permission overrides.
    /// </summary>
    public IReadOnlyList<PortableUserPermissionOverrideDto> UserPermissionOverrides { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace counters.
    /// </summary>
    public IReadOnlyList<PortableCounterDto> Counters { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace key-value entries (including localization overrides).
    /// </summary>
    public IReadOnlyList<PortableKeyValueEntryDto> KeyValueEntries { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace event pipeline settings.
    /// </summary>
    public PortableEventSettingsDto? EventSettings { get; set; }

    /// <summary>
    /// Gets or sets the exported workspace moderation policy settings (transient lockdown state omitted).
    /// </summary>
    public PortableModerationSettingsDto? ModerationSettings { get; set; }

    /// <summary>
    /// Gets or sets the exported workspace moderation filter rules.
    /// </summary>
    public IReadOnlyList<PortableModerationFilterRuleDto> ModerationFilterRules { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace-scoped blocklist subscriptions (configuration only; fetch caches omitted).
    /// </summary>
    public IReadOnlyList<PortableBlocklistSubscriptionDto> BlocklistSubscriptions { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace external triggers.
    /// </summary>
    public IReadOnlyList<PortableExternalTriggerDto> ExternalTriggers { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace platform attachments (excluding custom OAuth client secrets).
    /// </summary>
    public IReadOnlyList<PortableWorkspacePlatformDto> Platforms { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported OBS WebSocket connection settings (excluding encrypted passwords).
    /// </summary>
    public IReadOnlyList<PortableObsConnectionDto> ObsConnections { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace-scoped external OIDC provider metadata (excluding client secrets).
    /// </summary>
    public IReadOnlyList<PortableExternalOidcProviderDto> OidcProviders { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace-scoped plugin states.
    /// </summary>
    public IReadOnlyList<PortablePluginStateDto> PluginStates { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported secret metadata (names and host patterns only; never raw or encrypted secret values).
    /// </summary>
    public IReadOnlyList<PortableSecretMetadataDto> SecretMetadata { get; set; } = [];

    /// <summary>
    /// Gets or sets non-secret descriptors listing every credential, secret, or token excluded from this archive.
    /// </summary>
    public IReadOnlyList<ExcludedSecretDescriptor> ExcludedSecrets { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported Action Block tasks.
    /// </summary>
    public IReadOnlyList<PortableActionBlockTaskDto> ActionBlockTasks { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported Action Block trigger profiles.
    /// </summary>
    public IReadOnlyList<PortableActionBlockProfileDto> ActionBlockProfiles { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace VFS scripts.
    /// </summary>
    public IReadOnlyList<PortableScriptDto> Scripts { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported unified workspace overlays.
    /// </summary>
    public IReadOnlyList<PortableOverlayDto> Overlays { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported announcement queue policy configurations (runtime pause/grace fields omitted).
    /// </summary>
    public IReadOnlyList<PortableAnnouncementQueueStateDto> AnnouncementQueueStates { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported countdown timers.
    /// </summary>
    public IReadOnlyList<PortableCountdownTimerDto> CountdownTimers { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported countdown timer platform trigger rules.
    /// </summary>
    public IReadOnlyList<PortableCountdownTimerPlatformTriggerDto> CountdownTimerPlatformTriggers { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported overlay physics cup states.
    /// </summary>
    public IReadOnlyList<PortableOverlayCupStateDto> OverlayCupStates { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace media asset metadata records.
    /// </summary>
    public IReadOnlyList<PortableMediaAssetDto> MediaAssets { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported engagement concurrency settings.
    /// </summary>
    public PortableEngagementSettingsDto? EngagementSettings { get; set; }

    /// <summary>
    /// Gets or sets the exported workspace quotes.
    /// </summary>
    public IReadOnlyList<PortableQuoteDto> Quotes { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported workspace loyalty settings.
    /// </summary>
    public PortableLoyaltySettingsDto? LoyaltySettings { get; set; }

    /// <summary>
    /// Gets or sets the exported loyalty store items.
    /// </summary>
    public IReadOnlyList<PortableLoyaltyStoreItemDto> LoyaltyStoreItems { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported song request settings.
    /// </summary>
    public PortableSongRequestSettingsDto? SongRequestSettings { get; set; }

    /// <summary>
    /// Gets or sets the exported song request backup playlist items.
    /// </summary>
    public IReadOnlyList<PortableSongBackupItemDto> SongBackupItems { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported song request blocklist entries.
    /// </summary>
    public IReadOnlyList<PortableSongBlocklistEntryDto> SongBlocklistEntries { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported chat minigame settings.
    /// </summary>
    public PortableMinigameSettingsDto? MinigameSettings { get; set; }

    /// <summary>
    /// Gets or sets the exported viewer loyalty profiles.
    /// </summary>
    public IReadOnlyList<PortableViewerProfileDto> ViewerProfiles { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported linked viewer identities associated with <see cref="ViewerProfiles"/>.
    /// </summary>
    public IReadOnlyList<PortableViewerIdentityDto> ViewerIdentities { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported viewer queues.
    /// </summary>
    public IReadOnlyList<PortableViewerQueueDto> ViewerQueues { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported viewer queue entries.
    /// </summary>
    public IReadOnlyList<PortableViewerQueueEntryDto> ViewerQueueEntries { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported polls.
    /// </summary>
    public IReadOnlyList<PortablePollDto> Polls { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported poll options.
    /// </summary>
    public IReadOnlyList<PortablePollOptionDto> PollOptions { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported poll votes.
    /// </summary>
    public IReadOnlyList<PortablePollVoteDto> PollVotes { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported raffles.
    /// </summary>
    public IReadOnlyList<PortableRaffleDto> Raffles { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported raffle entries.
    /// </summary>
    public IReadOnlyList<PortableRaffleEntryDto> RaffleEntries { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported raffle winners.
    /// </summary>
    public IReadOnlyList<PortableRaffleWinnerDto> RaffleWinners { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported betting pools.
    /// </summary>
    public IReadOnlyList<PortableBettingPoolDto> BettingPools { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported betting pool options.
    /// </summary>
    public IReadOnlyList<PortableBettingOptionDto> BettingOptions { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported betting pool wagers.
    /// </summary>
    public IReadOnlyList<PortableBettingWagerDto> BettingWagers { get; set; } = [];

    /// <summary>
    /// Gets or sets the exported per-user moderation strike records.
    /// </summary>
    public IReadOnlyList<PortableUserModerationRecordDto> UserModerationRecords { get; set; } = [];
}

/// <summary>
/// Portable representation of the 12 exportable workspace policy and localization columns.
/// </summary>
public sealed class PortableWorkspaceSettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether non-admin users must sign in via external OIDC.
    /// </summary>
    public bool RequireExternalOidcLogin { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether custom bot account overrides are allowed.
    /// </summary>
    public bool AllowCustomBotAccountOverride { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether anonymous visitors may view public portal pages.
    /// </summary>
    public bool AllowAnonymousPublicPages { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether viewers may sign in to the public portal.
    /// </summary>
    public bool AllowViewerLogin { get; set; } = true;

    /// <summary>
    /// Gets or sets the workspace WebAuthn passkey availability policy.
    /// </summary>
    public MfaMethodAvailability MfaPasskeyAvailability { get; set; } = MfaMethodAvailability.Allowed;

    /// <summary>
    /// Gets or sets the workspace TOTP authenticator availability policy.
    /// </summary>
    public MfaMethodAvailability MfaTotpAvailability { get; set; } = MfaMethodAvailability.Allowed;

    /// <summary>
    /// Gets or sets the workspace panel login MFA requirement.
    /// </summary>
    public PanelLoginMfaRequirement LoginMfaRequirement { get; set; } = PanelLoginMfaRequirement.Optional;

    /// <summary>
    /// Gets or sets the workspace step-up sudo MFA policy.
    /// </summary>
    public StepUpSudoPolicy StepUpSudoPolicy { get; set; } = StepUpSudoPolicy.Required;

    /// <summary>
    /// Gets or sets a value indicating whether workspace verifier tokens must expire.
    /// </summary>
    public bool RequireVerifierTokenExpiry { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum verifier token lifetime in days.
    /// </summary>
    public int? MaxVerifierTokenLifetimeDays { get; set; }

    /// <summary>
    /// Gets or sets the BCP-47 culture code used for bot output.
    /// </summary>
    public string BotCulture { get; set; } = "en-US";

    /// <summary>
    /// Gets or sets the default timezone identifier for scheduled Action Blocks.
    /// </summary>
    public string TimeZoneId { get; set; } = "UTC";
}

/// <summary>
/// Portable representation of a command group in a <see cref="WorkspacePortableArchive"/>.
/// </summary>
public sealed class PortableCommandGroupDto
{
    /// <summary>
    /// Gets or sets the original command group identifier for remapping commands during import.
    /// </summary>
    public Guid OriginalCommandGroupId { get; set; }

    /// <summary>
    /// Gets or sets the group name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional description.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the optional default permission key.
    /// </summary>
    public string? DefaultPermissionKey { get; set; }

    /// <summary>
    /// Gets or sets the optional default global cooldown in seconds.
    /// </summary>
    public int? DefaultGlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional default per-user cooldown in seconds.
    /// </summary>
    public int? DefaultUserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional default loyalty points cost.
    /// </summary>
    public long? DefaultCostPoints { get; set; }

    /// <summary>
    /// Gets or sets the optional game restriction.
    /// </summary>
    public string? GameRestriction { get; set; }

    /// <summary>
    /// Gets or sets the display sort order.
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the group is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a custom command in a <see cref="WorkspacePortableArchive"/>.
/// </summary>
public sealed class PortableCommandDto
{
    /// <summary>
    /// Gets or sets the optional original command group identifier referenced by <see cref="PortableCommandGroupDto.OriginalCommandGroupId"/>.
    /// </summary>
    public Guid? OriginalCommandGroupId { get; set; }

    /// <summary>
    /// Gets or sets the command trigger.
    /// </summary>
    public string Trigger { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized JSON array of command aliases.
    /// </summary>
    public string AliasesJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the global cooldown in seconds.
    /// </summary>
    public int GlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the per-user cooldown in seconds.
    /// </summary>
    public int UserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the loyalty points cost to execute the command.
    /// </summary>
    public long CostPoints { get; set; }

    /// <summary>
    /// Gets or sets the loyalty points rewarded upon execution.
    /// </summary>
    public long RewardPoints { get; set; }

    /// <summary>
    /// Gets or sets the optional bound counter name.
    /// </summary>
    public string? BoundCounterName { get; set; }

    /// <summary>
    /// Gets or sets the optional explicit bound counter scope mode.
    /// </summary>
    public CounterScopeMode? BoundCounterScopeMode { get; set; }

    /// <summary>
    /// Gets or sets the counter usage behavior.
    /// </summary>
    public CounterUsageBehavior CounterUsageBehavior { get; set; }

    /// <summary>
    /// Gets or sets the delivery mode for command output.
    /// </summary>
    public CommandDeliveryMode DeliveryMode { get; set; }

    /// <summary>
    /// Gets or sets the stream status requirement for execution.
    /// </summary>
    public StreamStatusRequirement StreamStatusRequirement { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the command is hidden from the public portal.
    /// </summary>
    public bool IsHiddenFromPublicPortal { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the command is exposed as a Discord slash command.
    /// </summary>
    public bool ExposeAsDiscordSlashCommand { get; set; }

    /// <summary>
    /// Gets or sets the serialized action routine JSON.
    /// </summary>
    public string RoutineJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the command is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the platform-specific command metadata.
    /// </summary>
    public CommandMetadata Metadata { get; set; } = new();
}

/// <summary>
/// Portable representation of a scheduled timer in a <see cref="WorkspacePortableArchive"/>.
/// </summary>
public sealed class PortableTimerDto
{
    /// <summary>
    /// Gets or sets the timer pool name.
    /// </summary>
    public string PoolName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the timer selection mode.
    /// </summary>
    public TimerSelectionMode SelectionMode { get; set; }

    /// <summary>
    /// Gets or sets the timer interval in seconds.
    /// </summary>
    public int IntervalSeconds { get; set; }

    /// <summary>
    /// Gets or sets the minimum chat lines threshold required before firing.
    /// </summary>
    public int MinChatLinesThreshold { get; set; }

    /// <summary>
    /// Gets or sets the stream status requirement for execution.
    /// </summary>
    public StreamStatusRequirement StreamStatusRequirement { get; set; }

    /// <summary>
    /// Gets or sets the optional game or category restriction.
    /// </summary>
    public string? GameRestriction { get; set; }

    /// <summary>
    /// Gets or sets the serialized action routine JSON.
    /// </summary>
    public string RoutineJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the timer is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the optional custom chat command trigger bound to this timer message.
    /// </summary>
    public string? CommandTrigger { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bound <see cref="CommandTrigger"/> is enabled for manual chat invocation.
    /// </summary>
    public bool IsCommandEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether manual command invocation marks the timer as sent in its pool rotation.
    /// </summary>
    public bool MarkSentOnCommandTrigger { get; set; }

    /// <summary>
    /// Gets or sets the default platform user designations allowed to invoke <see cref="CommandTrigger"/>.
    /// </summary>
    public PlatformUserDesignations CommandDefaultAllowedDesignations { get; set; } = PlatformUserDesignations.Everyone;

    /// <summary>
    /// Gets or sets the global cooldown in seconds for <see cref="CommandTrigger"/>.
    /// </summary>
    public int CommandGlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the per-user cooldown in seconds for <see cref="CommandTrigger"/>.
    /// </summary>
    public int CommandUserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="CommandTrigger"/> is shown on the Public Viewer Portal.
    /// </summary>
    public bool ShowCommandInPublicPortal { get; set; } = true;
}

/// <summary>
/// Portable representation of a chat keyword trigger in a <see cref="WorkspacePortableArchive"/>.
/// </summary>
public sealed class PortableKeywordDto
{
    /// <summary>
    /// Gets or sets the keyword name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the substring or regex pattern.
    /// </summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Pattern"/> is a regular expression.
    /// </summary>
    public bool IsRegex { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether matching is case-sensitive.
    /// </summary>
    public bool IsCaseSensitive { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether mention tokens are stripped before matching.
    /// </summary>
    public bool IgnoreUserMentions { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional game restriction.
    /// </summary>
    public string? GameRestriction { get; set; }

    /// <summary>
    /// Gets or sets the optional required permission key.
    /// </summary>
    public string? RequiredPermissionKey { get; set; }

    /// <summary>
    /// Gets or sets the global cooldown in seconds.
    /// </summary>
    public int GlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the per-user cooldown in seconds.
    /// </summary>
    public int UserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the stream status requirement.
    /// </summary>
    public StreamStatusRequirement StreamStatusRequirement { get; set; }

    /// <summary>
    /// Gets or sets the serialized action routine JSON.
    /// </summary>
    public string RoutineJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the keyword is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a permission group in a workspace or global archive.
/// </summary>
public sealed class PortablePermissionGroupDto
{
    /// <summary>
    /// Gets or sets the original group identifier for mapping grants and members during import.
    /// </summary>
    public Guid OriginalGroupId { get; set; }

    /// <summary>
    /// Gets or sets the group name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional mapped platform role or designation.
    /// </summary>
    public string? MappedPlatformDesignation { get; set; }

    /// <summary>
    /// Gets or sets the optional mapped OIDC group claim value.
    /// </summary>
    public string? MappedOidcGroupClaim { get; set; }

    /// <summary>
    /// Gets or sets the optional ClearScript total RAM quota in bytes (global groups only).
    /// </summary>
    public long? MaxClearScriptTotalRamBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional ClearScript burst RAM quota in bytes (global groups only).
    /// </summary>
    public long? MaxClearScriptBurstRamBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional Action Blocks per flow quota (global groups only).
    /// </summary>
    public int? MaxActionBlocksPerFlow { get; set; }

    /// <summary>
    /// Gets or sets the optional Action Block flow runtime quota in seconds (global groups only).
    /// </summary>
    public int? MaxActionBlockFlowRuntimeSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional max single media file size quota in bytes (global groups only).
    /// </summary>
    public long? MaxMediaFileSizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional max workspace media storage quota in bytes (global groups only).
    /// </summary>
    public long? MaxWorkspaceMediaStorageBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional max overlays per workspace quota (global groups only).
    /// </summary>
    public int? MaxOverlaysPerWorkspace { get; set; }

    /// <summary>
    /// Gets or sets the optional max components per overlay quota (global groups only).
    /// </summary>
    public int? MaxComponentsPerOverlay { get; set; }

    /// <summary>
    /// Gets or sets the optional max queued announcements per workspace quota (global groups only).
    /// </summary>
    public int? MaxQueuedAnnouncementsPerWorkspace { get; set; }

    /// <summary>
    /// Gets or sets the optional workspace backup cooldown quota in minutes (global groups only).
    /// </summary>
    public int? WorkspaceBackupCooldownMinutes { get; set; }

    /// <summary>
    /// Gets or sets the optional max ready backups per workspace quota (global groups only).
    /// </summary>
    public int? MaxReadyBackupsPerWorkspace { get; set; }

    /// <summary>
    /// Gets or sets the optional max workspace backup storage quota in bytes (global groups only).
    /// </summary>
    public long? MaxWorkspaceBackupStorageBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional workspace backup retention quota in hours (global groups only).
    /// </summary>
    public int? WorkspaceBackupRetentionHours { get; set; }

    /// <summary>
    /// Gets or sets the optional max key-value entries per workspace quota (global groups only).
    /// </summary>
    public int? MaxKeyValueEntries { get; set; }

    /// <summary>
    /// Gets or sets the optional max key-value serialized byte size quota (global groups only).
    /// </summary>
    public int? MaxKeyValueBytes { get; set; }
}

/// <summary>
/// Portable representation of a permission grant in a workspace or global archive.
/// </summary>
public sealed class PortablePermissionGrantDto
{
    /// <summary>
    /// Gets or sets the original group identifier referenced by <see cref="PortablePermissionGroupDto.OriginalGroupId"/>.
    /// </summary>
    public Guid OriginalGroupId { get; set; }

    /// <summary>
    /// Gets or sets the permission key.
    /// </summary>
    public string PermissionKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the tri-state permission rule.
    /// </summary>
    public PermissionState State { get; set; }
}

/// <summary>
/// Portable representation of an explicit permission group member.
/// </summary>
public sealed class PortablePermissionGroupMemberDto
{
    /// <summary>
    /// Gets or sets the original group identifier referenced by <see cref="PortablePermissionGroupDto.OriginalGroupId"/>.
    /// </summary>
    public Guid OriginalGroupId { get; set; }

    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional last known username.
    /// </summary>
    public string? LastKnownUsername { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the member was added.
    /// </summary>
    public DateTimeOffset AddedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a per-user workspace permission override.
/// </summary>
public sealed class PortableUserPermissionOverrideDto
{
    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the permission key.
    /// </summary>
    public string PermissionKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the tri-state override value.
    /// </summary>
    public PermissionState State { get; set; }
}

/// <summary>
/// Portable representation of a workspace counter.
/// </summary>
public sealed class PortableCounterDto
{
    /// <summary>
    /// Gets or sets the counter name.
    /// </summary>
    public string CounterName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the counter scope mode.
    /// </summary>
    public CounterScopeMode ScopeMode { get; set; }

    /// <summary>
    /// Gets or sets the game or category name for per-game counters.
    /// </summary>
    public string GameCategory { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the current counter value.
    /// </summary>
    public long CurrentValue { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the counter was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a key-value entry.
/// </summary>
public sealed class PortableKeyValueEntryDto
{
    /// <summary>
    /// Gets or sets the table name.
    /// </summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the section name.
    /// </summary>
    public string Section { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the variable name.
    /// </summary>
    public string Variable { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the stored string value.
    /// </summary>
    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// Portable representation of workspace event pipeline settings.
/// </summary>
public sealed class PortableEventSettingsDto
{
    /// <summary>
    /// Gets or sets the gift subscription announcement mode.
    /// </summary>
    public GiftSubAnnouncementMode GiftSubAnnouncementMode { get; set; } = GiftSubAnnouncementMode.Combined;

    /// <summary>
    /// Gets or sets the gift subscription debounce duration in seconds.
    /// </summary>
    public int GiftSubDebounceSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets the default chat/overlay sync mode.
    /// </summary>
    public AnnouncementChatSyncMode DefaultChatSyncMode { get; set; } = AnnouncementChatSyncMode.Coupled;

    /// <summary>
    /// Gets or sets the stream offline announcement retention policy.
    /// </summary>
    public StreamOfflinePolicy StreamOfflinePolicy { get; set; } = StreamOfflinePolicy.ExpireAfterPostStreamGrace;

    /// <summary>
    /// Gets or sets a value indicating whether pre-air review delay is enabled.
    /// </summary>
    public bool PreAirReviewEnabled { get; set; }

    /// <summary>
    /// Gets or sets the pre-air review delay in seconds.
    /// </summary>
    public int PreAirReviewDelaySeconds { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of reviewed event categories.
    /// </summary>
    public string PreAirReviewCategoriesJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the moderation hold TTL in seconds.
    /// </summary>
    public int ModerationHoldTtlSeconds { get; set; } = 1800;

    /// <summary>
    /// Gets or sets the event replay deduplication TTL in minutes.
    /// </summary>
    public int EventReplayDeduplicationTtlMinutes { get; set; } = 1440;

    /// <summary>
    /// Gets or sets a value indicating whether automatic raid shoutouts are enabled.
    /// </summary>
    public bool AutoShoutoutOnRaidEnabled { get; set; }

    /// <summary>
    /// Gets or sets the minimum incoming raid viewer count for auto-shoutout.
    /// </summary>
    public int AutoShoutoutMinRaidViewers { get; set; } = 1;

    /// <summary>
    /// Gets or sets the optional raid shoutout message template.
    /// </summary>
    public string? AutoShoutoutMessageTemplate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether lurk messages suppress mentions.
    /// </summary>
    public bool LurkSuppressMentions { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether lurking users are excluded from random chatter picks.
    /// </summary>
    public bool LurkExcludeFromRandomChatter { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional lurk message template.
    /// </summary>
    public string? LurkMessageTemplate { get; set; }

    /// <summary>
    /// Gets or sets the optional unlurk message template.
    /// </summary>
    public string? UnlurkMessageTemplate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether raid shoutouts trigger clip capture.
    /// </summary>
    public bool TriggerClipOnRaidShoutout { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of workspace moderation policy settings (transient lockdown state omitted).
/// </summary>
public sealed class PortableModerationSettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether automated moderation is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether manual unbans reset strikes.
    /// </summary>
    public bool ClearStrikesOnManualUnbanOrUntimeout { get; set; } = true;

    /// <summary>
    /// Gets or sets the default warning delivery mode.
    /// </summary>
    public WarningDeliveryMode DefaultWarningDeliveryMode { get; set; } = WarningDeliveryMode.PlatformNativeWarningWithChatFallback;

    /// <summary>
    /// Gets or sets a value indicating whether link filtering is enabled.
    /// </summary>
    public bool LinkFilterEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the link filter strictness mode.
    /// </summary>
    public LinkFilterMode LinkFilterMode { get; set; } = LinkFilterMode.Strict;

    /// <summary>
    /// Gets or sets the serialized JSON array of allowed domains.
    /// </summary>
    public string AllowedDomainsJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets a value indicating whether caps filtering is enabled.
    /// </summary>
    public bool CapsFilterEnabled { get; set; }

    /// <summary>
    /// Gets or sets the minimum length for caps evaluation.
    /// </summary>
    public int CapsMinLength { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum allowed uppercase percentage.
    /// </summary>
    public int CapsMaxPercentage { get; set; } = 70;

    /// <summary>
    /// Gets or sets a value indicating whether symbols filtering is enabled.
    /// </summary>
    public bool SymbolsFilterEnabled { get; set; }

    /// <summary>
    /// Gets or sets the minimum length for symbols evaluation.
    /// </summary>
    public int SymbolsMinLength { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum allowed symbols percentage.
    /// </summary>
    public int SymbolsMaxPercentage { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether alert payloads are screened for caps and symbols.
    /// </summary>
    public bool ScreenAlertPayloadsForCapsAndSymbols { get; set; }

    /// <summary>
    /// Gets or sets the configured emergency lockdown policy.
    /// </summary>
    public LockdownPolicy LockdownPolicy { get; set; } = LockdownPolicy.DeleteAllNonExempt;

    /// <summary>
    /// Gets or sets the lockdown timeout duration in seconds.
    /// </summary>
    public int LockdownTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether lockdown activates platform shield mode.
    /// </summary>
    public bool LockdownActivateShieldMode { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether burst shield protection is enabled.
    /// </summary>
    public bool BurstShieldEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the follow count threshold for burst shield detection.
    /// </summary>
    public int BurstShieldFollowThreshold { get; set; } = 15;

    /// <summary>
    /// Gets or sets the follow burst detection window in seconds.
    /// </summary>
    public int BurstShieldFollowWindowSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets the new-account chat threshold for burst shield detection.
    /// </summary>
    public int BurstShieldNewAccountChatThreshold { get; set; } = 10;

    /// <summary>
    /// Gets or sets the new-account chat detection window in seconds.
    /// </summary>
    public int BurstShieldNewAccountChatWindowSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum account age in days classified as new.
    /// </summary>
    public int BurstShieldNewAccountMaxAgeDays { get; set; } = 7;

    /// <summary>
    /// Gets or sets the quiet recovery duration in seconds.
    /// </summary>
    public int BurstShieldQuietRecoverySeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether burst shield activates platform shield mode.
    /// </summary>
    public bool BurstShieldActivateShieldMode { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether burst shield activates lockdown.
    /// </summary>
    public bool BurstShieldActivateLockdown { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether burst participants are automatically punished.
    /// </summary>
    public bool BurstShieldAutoPunishAccounts { get; set; }

    /// <summary>
    /// Gets or sets the burst shield automatic punishment action.
    /// </summary>
    public ModerationActionType BurstShieldAutoPunishAction { get; set; } = ModerationActionType.Timeout;

    /// <summary>
    /// Gets or sets the burst shield automatic punishment timeout in seconds.
    /// </summary>
    public int BurstShieldAutoPunishTimeoutSeconds { get; set; } = 600;

    /// <summary>
    /// Gets or sets the serialized category punishment policies JSON map.
    /// </summary>
    public string CategoryPoliciesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a moderation filter rule.
/// </summary>
public sealed class PortableModerationFilterRuleDto
{
    /// <summary>
    /// Gets or sets the original filter rule identifier for remapping moderation record references.
    /// </summary>
    public Guid OriginalRuleId { get; set; }

    /// <summary>
    /// Gets or sets the rule name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the filter category.
    /// </summary>
    public ModerationFilterCategory Category { get; set; }

    /// <summary>
    /// Gets or sets the rule matching type.
    /// </summary>
    public ModerationFilterRuleType RuleType { get; set; }

    /// <summary>
    /// Gets or sets the pattern value.
    /// </summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the rule is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the evaluation priority.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Gets or sets the optional required game pattern.
    /// </summary>
    public string? RequiredGamePattern { get; set; }

    /// <summary>
    /// Gets or sets the optional required title pattern.
    /// </summary>
    public string? RequiredTitlePattern { get; set; }

    /// <summary>
    /// Gets or sets the optional exempt game pattern.
    /// </summary>
    public string? ExemptGamePattern { get; set; }

    /// <summary>
    /// Gets or sets the optional exempt title pattern.
    /// </summary>
    public string? ExemptTitlePattern { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the rule applies only to first-time chatters.
    /// </summary>
    public bool ApplyOnlyToFirstTimeChatters { get; set; }

    /// <summary>
    /// Gets or sets the optional minimum account age in days.
    /// </summary>
    public int? MinAccountAgeDays { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the rule applies only to suspicious users.
    /// </summary>
    public bool ApplyToSuspiciousUsersOnly { get; set; }

    /// <summary>
    /// Gets or sets the optional punishment policy override JSON.
    /// </summary>
    public string? PunishmentPolicyOverrideJson { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a moderation blocklist subscription configuration (fetch caches omitted).
/// </summary>
public sealed class PortableBlocklistSubscriptionDto
{
    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the external HTTPS source URL.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mirrors EF Core string persistence column in archive DTO.")]
    public string SourceUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether periodic synchronization is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the refresh interval in minutes.
    /// </summary>
    public int RefreshIntervalMinutes { get; set; } = 60;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a workspace external trigger definition.
/// </summary>
public sealed class PortableExternalTriggerDto
{
    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the trigger slug.
    /// </summary>
    public string TriggerSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the target action type.
    /// </summary>
    public ExternalTriggerActionType ActionType { get; set; }

    /// <summary>
    /// Gets or sets the serialized configuration JSON.
    /// </summary>
    public string ConfigJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets a value indicating whether the trigger is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable non-secret representation of a workspace platform attachment (custom OAuth secret excluded).
/// </summary>
public sealed class PortableWorkspacePlatformDto
{
    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform role.
    /// </summary>
    public PlatformRole Role { get; set; }

    /// <summary>
    /// Gets or sets the platform channel or guild identifier.
    /// </summary>
    public string PlatformChannelId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional custom OAuth client identifier.
    /// </summary>
    public string? CustomClientId { get; set; }

    /// <summary>
    /// Gets or sets the optional custom OAuth redirect URI string.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mirrors EF Core nullable string column in archive DTO.")]
    public string? CustomRedirectUri { get; set; }

    /// <summary>
    /// Gets or sets platform-specific metadata.
    /// </summary>
    public PlatformMetadata Metadata { get; set; } = new();
}

/// <summary>
/// Portable non-secret representation of an OBS WebSocket connection configuration (encrypted password excluded).
/// </summary>
public sealed class PortableObsConnectionDto
{
    /// <summary>
    /// Gets or sets the hostname or IP address.
    /// </summary>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>
    /// Gets or sets the TCP port number.
    /// </summary>
    public int Port { get; set; } = 4455;

    /// <summary>
    /// Gets or sets a value indicating whether TLS is enabled.
    /// </summary>
    public bool UseTls { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the connection is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether automatic reconnection is enabled.
    /// </summary>
    public bool AutoReconnect { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable non-secret metadata for an external OpenID Connect identity provider (client secret excluded).
/// </summary>
public sealed class PortableExternalOidcProviderDto
{
    /// <summary>
    /// Gets or sets the provider slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the authority URL string.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mirrors EF Core string column in archive DTO.")]
    public string AuthorityUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the OIDC client identifier.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized JSON array of OIDC scopes.
    /// </summary>
    public string ScopesJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional group claim type.
    /// </summary>
    public string? GroupClaimType { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this provider is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }
}

/// <summary>
/// Portable representation of a plugin state entry.
/// </summary>
public sealed class PortablePluginStateDto
{
    /// <summary>
    /// Gets or sets the plugin identifier.
    /// </summary>
    public string PluginId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the plugin is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the serialized plugin settings JSON.
    /// </summary>
    public string SettingsJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable metadata for a workspace secret, intentionally excluding raw or encrypted secret values.
/// </summary>
public sealed class PortableSecretMetadataDto
{
    /// <summary>
    /// Gets or sets the secret name.
    /// </summary>
    public string SecretName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized JSON array of allowed host patterns.
    /// </summary>
    public string AllowedHostPatternsJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional UTC expiration timestamp.
    /// </summary>
    public DateTimeOffset? ExpiresAtUtc { get; set; }
}

/// <summary>
/// Portable representation of an Action Block task.
/// </summary>
public sealed class PortableActionBlockTaskDto
{
    /// <summary>
    /// Gets or sets the original task identifier for remapping nested task calls, profiles, and loyalty store items.
    /// </summary>
    public Guid OriginalTaskId { get; set; }

    /// <summary>
    /// Gets or sets the workspace-unique task name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the task is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the serialized JSON input parameter definitions.
    /// </summary>
    public string InputParametersJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the serialized polymorphic Action Block steps JSON.
    /// </summary>
    public string BlocksJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of an Action Block trigger profile.
/// </summary>
public sealed class PortableActionBlockProfileDto
{
    /// <summary>
    /// Gets or sets the workspace-unique profile name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the profile is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the serialized trigger definition JSON.
    /// </summary>
    public string TriggerJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the optional serialized condition group predicates JSON.
    /// </summary>
    public string? PredicatesJson { get; set; }

    /// <summary>
    /// Gets or sets the original attached task identifier referenced by <see cref="PortableActionBlockTaskDto.OriginalTaskId"/>.
    /// </summary>
    public Guid OriginalAttachedTaskId { get; set; }

    /// <summary>
    /// Gets or sets the serialized parameter mappings JSON dictionary.
    /// </summary>
    public string ParameterMappingsJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a workspace VFS ClearScript file.
/// </summary>
public sealed class PortableScriptDto
{
    /// <summary>
    /// Gets or sets the normalized workspace VFS path.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the JavaScript source code.
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the script is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the script remains permanently loaded.
    /// </summary>
    public bool IsPermanentlyLoaded { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of registered script commands.
    /// </summary>
    public string RegisteredCommandsJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a workspace announcement queue policy configuration (runtime state reset on import).
/// </summary>
public sealed class PortableAnnouncementQueueStateDto
{
    /// <summary>
    /// Gets or sets the normalized lowercase channel scope name.
    /// </summary>
    public string ChannelName { get; set; } = "default";

    /// <summary>
    /// Gets or sets a value indicating whether TTS playback is muted.
    /// </summary>
    public bool IsTtsMuted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether missing renderer auto-hold is enabled.
    /// </summary>
    public bool AutoHoldWhenNoVisibleRenderer { get; set; } = true;

    /// <summary>
    /// Gets or sets the mid-playback hide policy.
    /// </summary>
    public MidPlaybackHidePolicy MidPlaybackHidePolicy { get; set; } = MidPlaybackHidePolicy.RequeueAtHead;

    /// <summary>
    /// Gets or sets the minimum inter-alert delay in milliseconds.
    /// </summary>
    public int InterAlertDelayMs { get; set; } = 500;

    /// <summary>
    /// Gets or sets the default chat synchronization mode.
    /// </summary>
    public AnnouncementChatSyncMode ChatSyncMode { get; set; } = AnnouncementChatSyncMode.Coupled;

    /// <summary>
    /// Gets or sets the maximum queue depth.
    /// </summary>
    public int MaxQueueDepth { get; set; } = 250;

    /// <summary>
    /// Gets or sets the overflow policy.
    /// </summary>
    public AnnouncementOverflowPolicy OverflowPolicy { get; set; } = AnnouncementOverflowPolicy.DropOldest;

    /// <summary>
    /// Gets or sets the item TTL in seconds.
    /// </summary>
    public int ItemTtlSeconds { get; set; } = 3600;

    /// <summary>
    /// Gets or sets the stream offline retention policy.
    /// </summary>
    public StreamOfflinePolicy StreamOfflinePolicy { get; set; } = StreamOfflinePolicy.ExpireAfterPostStreamGrace;

    /// <summary>
    /// Gets or sets a value indicating whether pre-air review delay is enabled.
    /// </summary>
    public bool ReviewDelayEnabled { get; set; }

    /// <summary>
    /// Gets or sets the optional serialized JSON array of reviewed categories.
    /// </summary>
    public string? ReviewDelayCategoriesJson { get; set; }

    /// <summary>
    /// Gets or sets the default pre-air review delay in seconds.
    /// </summary>
    public int DefaultReviewDelaySeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional per-category review delay override JSON map.
    /// </summary>
    public string? PerCategoryReviewDelayJson { get; set; }

    /// <summary>
    /// Gets or sets the moderation hold TTL in seconds.
    /// </summary>
    public int ModerationHoldTtlSeconds { get; set; } = 1800;

    /// <summary>
    /// Gets or sets the maximum moderation hold queue depth.
    /// </summary>
    public int MaxModerationHoldDepth { get; set; } = 100;

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a countdown timer configuration.
/// </summary>
public sealed class PortableCountdownTimerDto
{
    /// <summary>
    /// Gets or sets the original countdown timer identifier for remapping platform trigger rules.
    /// </summary>
    public Guid OriginalTimerId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable timer name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the workspace-unique timer slug.
    /// </summary>
    public string TimerSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the initial duration in seconds.
    /// </summary>
    public long InitialDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum cumulative duration cap in seconds.
    /// </summary>
    public long? MaxTotalDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the display template string.
    /// </summary>
    public string DisplayTemplate { get; set; } = "{timeleft}";

    /// <summary>
    /// Gets or sets the zero-crossing behavior mode.
    /// </summary>
    public CountdownTimerZeroMode ZeroMode { get; set; }

    /// <summary>
    /// Gets or sets the optional custom zero text.
    /// </summary>
    public string? ZeroCustomText { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether increases are allowed while paused.
    /// </summary>
    public bool AllowIncreaseWhilePaused { get; set; }

    /// <summary>
    /// Gets or sets the fallback external API increase duration in seconds.
    /// </summary>
    public long DefaultExternalAppIncreaseSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a countdown timer per-platform trigger rule.
/// </summary>
public sealed class PortableCountdownTimerPlatformTriggerDto
{
    /// <summary>
    /// Gets or sets the original countdown timer identifier referenced by <see cref="PortableCountdownTimerDto.OriginalTimerId"/>.
    /// </summary>
    public Guid OriginalTimerId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this rule is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the serialized JSON trigger configuration.
    /// </summary>
    public string ConfigJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of an overlay 2D physics cup state.
/// </summary>
public sealed class PortableOverlayCupStateDto
{
    /// <summary>
    /// Gets or sets the cup slug.
    /// </summary>
    public string CupSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional original overlay identifier for remapping.
    /// </summary>
    public Guid? OriginalOverlayId { get; set; }

    /// <summary>
    /// Gets or sets the optional component identifier.
    /// </summary>
    public Guid? ComponentId { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of active bodies.
    /// </summary>
    public int MaxActiveBodies { get; set; } = 150;

    /// <summary>
    /// Gets or sets the maximum tokens per drop request.
    /// </summary>
    public int MaxTokensPerDrop { get; set; } = 50;

    /// <summary>
    /// Gets or sets the overflow policy.
    /// </summary>
    public CupOverflowBehavior OverflowBehavior { get; set; } = CupOverflowBehavior.SpillOver;

    /// <summary>
    /// Gets or sets the container geometry preset.
    /// </summary>
    public string ContainerPreset { get; set; } = "pint";

    /// <summary>
    /// Gets or sets the optional original background media asset identifier.
    /// </summary>
    public Guid? BackgroundAssetId { get; set; }

    /// <summary>
    /// Gets or sets the optional original foreground media asset identifier.
    /// </summary>
    public Guid? ForegroundAssetId { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of active cup tokens.
    /// </summary>
    public string TokensJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of workspace engagement concurrency settings.
/// </summary>
public sealed class PortableEngagementSettingsDto
{
    /// <summary>
    /// Gets or sets the maximum active queues.
    /// </summary>
    public int MaxActiveQueues { get; set; } = 5;

    /// <summary>
    /// Gets or sets the maximum active polls.
    /// </summary>
    public int MaxActivePolls { get; set; } = 5;

    /// <summary>
    /// Gets or sets the maximum active raffles.
    /// </summary>
    public int MaxActiveRaffles { get; set; } = 5;

    /// <summary>
    /// Gets or sets the next quote number sequence value.
    /// </summary>
    public int NextQuoteNumber { get; set; } = 1;

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a workspace quote.
/// </summary>
public sealed class PortableQuoteDto
{
    /// <summary>
    /// Gets or sets the sequential quote number.
    /// </summary>
    public int QuoteNumber { get; set; }

    /// <summary>
    /// Gets or sets the quote text.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the author display name.
    /// </summary>
    public string AuthorDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional game or category.
    /// </summary>
    public string? GameCategory { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of workspace loyalty settings.
/// </summary>
public sealed class PortableLoyaltySettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether loyalty features are enabled.
    /// </summary>
    public bool IsLoyaltyEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the singular currency name.
    /// </summary>
    public string CurrencySingularName { get; set; } = "point";

    /// <summary>
    /// Gets or sets the plural currency name.
    /// </summary>
    public string CurrencyPluralName { get; set; } = "points";

    /// <summary>
    /// Gets or sets the online payout interval in seconds.
    /// </summary>
    public int OnlineTickIntervalSeconds { get; set; } = 300;

    /// <summary>
    /// Gets or sets the offline payout interval in seconds.
    /// </summary>
    public int OfflineTickIntervalSeconds { get; set; }

    /// <summary>
    /// Gets or sets the base online watch payout.
    /// </summary>
    public long OnlineBasePayoutPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the base offline watch payout.
    /// </summary>
    public long OfflineBasePayoutPoints { get; set; }

    /// <summary>
    /// Gets or sets the Tier 1 subscriber multiplier.
    /// </summary>
    public decimal Tier1Multiplier { get; set; } = 1.5m;

    /// <summary>
    /// Gets or sets the Tier 2 subscriber multiplier.
    /// </summary>
    public decimal Tier2Multiplier { get; set; } = 2.0m;

    /// <summary>
    /// Gets or sets the Tier 3 subscriber multiplier.
    /// </summary>
    public decimal Tier3Multiplier { get; set; } = 3.0m;

    /// <summary>
    /// Gets or sets the base points for new subscriptions.
    /// </summary>
    public long SubBaseAwardPoints { get; set; } = 100;

    /// <summary>
    /// Gets or sets the base points for resubscriptions.
    /// </summary>
    public long ResubBaseAwardPoints { get; set; } = 100;

    /// <summary>
    /// Gets or sets the points awarded per gifted subscription to the giver.
    /// </summary>
    public long GiftSubGiverPointsPerSub { get; set; } = 100;

    /// <summary>
    /// Gets or sets a value indicating whether gift subscription recipients earn bonus points.
    /// </summary>
    public bool AwardGiftSubRecipientBonus { get; set; }

    /// <summary>
    /// Gets or sets the bonus points awarded to gift subscription recipients.
    /// </summary>
    public long GiftSubRecipientBonusPoints { get; set; } = 50;

    /// <summary>
    /// Gets or sets a value indicating whether inactivity decay is enabled.
    /// </summary>
    public bool InactivityDecayEnabled { get; set; }

    /// <summary>
    /// Gets or sets the number of inactive days before decay triggers.
    /// </summary>
    public int InactivityDecayDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets the inactivity decay calculation mode.
    /// </summary>
    public LoyaltyDecayMode InactivityDecayMode { get; set; } = LoyaltyDecayMode.Percentage;

    /// <summary>
    /// Gets or sets the inactivity decay value.
    /// </summary>
    public decimal InactivityDecayValue { get; set; } = 10m;

    /// <summary>
    /// Gets or sets the minimum balance preserved by decay.
    /// </summary>
    public long InactivityDecayFloorPoints { get; set; }

    /// <summary>
    /// Gets or sets the decay sweep interval in hours.
    /// </summary>
    public int InactivityDecayIntervalHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets a value indicating whether chat XP is enabled.
    /// </summary>
    public bool IsXpEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the XP awarded per chat message.
    /// </summary>
    public long XpPerChatMessage { get; set; } = 10;

    /// <summary>
    /// Gets or sets the chat XP cooldown in seconds.
    /// </summary>
    public int XpChatCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the XP base curve requirement.
    /// </summary>
    public double XpBaseRequirement { get; set; } = 100.0;

    /// <summary>
    /// Gets or sets the XP growth exponent.
    /// </summary>
    public double XpGrowthFactor { get; set; } = 1.5;

    /// <summary>
    /// Gets or sets a value indicating whether level-ups are announced in chat.
    /// </summary>
    public bool AnnounceLevelUpInChat { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON rank tier definitions.
    /// </summary>
    public string RankTiersJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the viewer identity link cooldown in hours.
    /// </summary>
    public int ViewerIdentityLinkCooldownHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets a value indicating whether point transfers are enabled.
    /// </summary>
    public bool AllowPointTransfers { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether portal point transfers are enabled.
    /// </summary>
    public bool AllowPortalPointTransfers { get; set; } = true;

    /// <summary>
    /// Gets or sets the minimum point transfer amount.
    /// </summary>
    public long MinPointTransferAmount { get; set; } = 1;

    /// <summary>
    /// Gets or sets the maximum point transfer amount (<c>0</c> means unlimited).
    /// </summary>
    public long MaxPointTransferAmount { get; set; }

    /// <summary>
    /// Gets or sets the point transfer cooldown in seconds.
    /// </summary>
    public int PointTransferCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a loyalty store item.
/// </summary>
public sealed class PortableLoyaltyStoreItemDto
{
    /// <summary>
    /// Gets or sets the workspace-unique item slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the description.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the store item behavior type.
    /// </summary>
    public LoyaltyStoreItemType ItemType { get; set; } = LoyaltyStoreItemType.CustomRoutine;

    /// <summary>
    /// Gets or sets the redemption cost in loyalty points.
    /// </summary>
    public long CostPoints { get; set; }

    /// <summary>
    /// Gets or sets the global cooldown in seconds.
    /// </summary>
    public int GlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the per-user cooldown in seconds.
    /// </summary>
    public int UserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional max redemptions per stream.
    /// </summary>
    public int? MaxRedemptionsPerStream { get; set; }

    /// <summary>
    /// Gets or sets the serialized action routine JSON.
    /// </summary>
    public string RoutineJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional original Action Block task identifier for remapping.
    /// </summary>
    public Guid? OriginalActionTaskId { get; set; }

    /// <summary>
    /// Gets or sets the optional sound asset key.
    /// </summary>
    public string? SoundAssetKey { get; set; }

    /// <summary>
    /// Gets or sets the optional overlay alert template text.
    /// </summary>
    public string? AlertTemplateText { get; set; }

    /// <summary>
    /// Gets or sets the optional countdown timer slug.
    /// </summary>
    public string? CountdownTimerSlug { get; set; }

    /// <summary>
    /// Gets or sets the optional countdown timer increase seconds.
    /// </summary>
    public int? CountdownTimerIncreaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the stream must be live.
    /// </summary>
    public bool RequireStreamLive { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the item is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of workspace song request settings.
/// </summary>
public sealed class PortableSongRequestSettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether song requests are enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum song duration in seconds.
    /// </summary>
    public int MaxDurationSeconds { get; set; } = 480;

    /// <summary>
    /// Gets or sets the minimum view count requirement.
    /// </summary>
    public long MinViewCount { get; set; }

    /// <summary>
    /// Gets or sets the minimum like-to-view ratio.
    /// </summary>
    public double MinLikeToViewRatio { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether videos must allow embedding.
    /// </summary>
    public bool RequireEmbeddable { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether live streams are blocked.
    /// </summary>
    public bool BlockLiveStreams { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether age-restricted videos are blocked.
    /// </summary>
    public bool BlockAgeRestricted { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum queue depth.
    /// </summary>
    public int MaxQueueSize { get; set; } = 50;

    /// <summary>
    /// Gets or sets the maximum requests per viewer.
    /// </summary>
    public int MaxRequestsPerViewer { get; set; } = 3;

    /// <summary>
    /// Gets or sets the loyalty points cost per request.
    /// </summary>
    public long RequestCostPoints { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <c>!wrongsong</c> refunds points.
    /// </summary>
    public bool RefundOnWrongSong { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether subscribers get priority promotion.
    /// </summary>
    public bool AllowPriorityPromotionForSubscribers { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether VIPs get priority promotion.
    /// </summary>
    public bool AllowPriorityPromotionForVips { get; set; } = true;

    /// <summary>
    /// Gets or sets the vote-skip threshold.
    /// </summary>
    public int VoteSkipThreshold { get; set; } = 3;

    /// <summary>
    /// Gets or sets a value indicating whether the backup playlist is enabled.
    /// </summary>
    public bool BackupPlaylistEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the backup playlist shuffles tracks.
    /// </summary>
    public bool BackupPlaylistShuffle { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a song request backup playlist item.
/// </summary>
public sealed class PortableSongBackupItemDto
{
    /// <summary>
    /// Gets or sets the video identifier.
    /// </summary>
    public string VideoId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the track title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the uploader channel identifier.
    /// </summary>
    public string ChannelId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the uploader channel title.
    /// </summary>
    public string ChannelTitle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the duration in seconds.
    /// </summary>
    public int DurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the playlist sort order.
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// Gets or sets the UTC addition timestamp.
    /// </summary>
    public DateTimeOffset AddedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a song request blocklist entry.
/// </summary>
public sealed class PortableSongBlocklistEntryDto
{
    /// <summary>
    /// Gets or sets the blocklist entry type.
    /// </summary>
    public SongBlocklistEntryType EntryType { get; set; } = SongBlocklistEntryType.VideoId;

    /// <summary>
    /// Gets or sets the blocked target identifier.
    /// </summary>
    public string TargetId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional moderator reason.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of chat minigame settings.
/// </summary>
public sealed class PortableMinigameSettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether minigames are enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the <c>!roll</c> cooldown in seconds.
    /// </summary>
    public int RollCooldownSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets the <c>!roll</c> cost in points.
    /// </summary>
    public long RollCostPoints { get; set; }

    /// <summary>
    /// Gets or sets the die sides for <c>!roll</c>.
    /// </summary>
    public int RollMaxSides { get; set; } = 6;

    /// <summary>
    /// Gets or sets the doubles bonus for <c>!roll</c>.
    /// </summary>
    public long RollDoublesBonusPoints { get; set; } = 50;

    /// <summary>
    /// Gets or sets the <c>!slot</c> cooldown in seconds.
    /// </summary>
    public int SlotCooldownSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets the <c>!slot</c> cost in points.
    /// </summary>
    public long SlotCostPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the jackpot multiplier for <c>!slot</c>.
    /// </summary>
    public int SlotJackpotMultiplier { get; set; } = 10;

    /// <summary>
    /// Gets or sets the pair multiplier for <c>!slot</c>.
    /// </summary>
    public int SlotPairMultiplier { get; set; } = 2;

    /// <summary>
    /// Gets or sets the <c>!roulette</c> cooldown in seconds.
    /// </summary>
    public int RouletteCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the total chambers for <c>!roulette</c>.
    /// </summary>
    public int RouletteChambers { get; set; } = 6;

    /// <summary>
    /// Gets or sets the survival reward points for <c>!roulette</c>.
    /// </summary>
    public long RouletteSurvivalRewardPoints { get; set; } = 25;

    /// <summary>
    /// Gets or sets the <c>!8ball</c> cooldown in seconds.
    /// </summary>
    public int EightBallCooldownSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the <c>!adventure</c> join window in seconds.
    /// </summary>
    public int AdventureJoinWindowSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the <c>!adventure</c> cooldown in seconds.
    /// </summary>
    public int AdventureCooldownSeconds { get; set; } = 180;

    /// <summary>
    /// Gets or sets the minimum <c>!adventure</c> bet in points.
    /// </summary>
    public long AdventureMinBetPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum <c>!adventure</c> bet in points.
    /// </summary>
    public long AdventureMaxBetPoints { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the <c>!adventure</c> win percentage chance.
    /// </summary>
    public int AdventureWinChancePercent { get; set; } = 55;

    /// <summary>
    /// Gets or sets the <c>!adventure</c> payout multiplier.
    /// </summary>
    public decimal AdventurePayoutMultiplier { get; set; } = 2.0m;

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a canonical viewer profile.
/// </summary>
public sealed class PortableViewerProfileDto
{
    /// <summary>
    /// Gets or sets the original canonical viewer profile identifier for mapping child records during import.
    /// </summary>
    public Guid OriginalProfileId { get; set; }

    /// <summary>
    /// Gets or sets the optional legacy primary platform identifier for archives lacking <see cref="WorkspacePortableArchive.ViewerIdentities"/>.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional legacy primary platform user identifier for archives lacking <see cref="WorkspacePortableArchive.ViewerIdentities"/>.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the last known login name.
    /// </summary>
    public string LastKnownLogin { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the last known display name.
    /// </summary>
    public string LastKnownDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the loyalty points balance.
    /// </summary>
    public long Points { get; set; }

    /// <summary>
    /// Gets or sets accumulated watch time in seconds.
    /// </summary>
    public long WatchTimeSeconds { get; set; }

    /// <summary>
    /// Gets or sets accumulated chat XP.
    /// </summary>
    public long ChatXp { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the viewer has ever followed.
    /// </summary>
    public bool HasEverFollowed { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the first follow.
    /// </summary>
    public DateTimeOffset? FirstFollowedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the last observed activity.
    /// </summary>
    public DateTimeOffset? LastActivityAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when an identity was last unlinked.
    /// </summary>
    public DateTimeOffset? LastIdentityUnlinkedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a linked viewer platform identity.
/// </summary>
public sealed class PortableViewerIdentityDto
{
    /// <summary>
    /// Gets or sets the original canonical viewer profile identifier referenced by <see cref="PortableViewerProfileDto.OriginalProfileId"/>.
    /// </summary>
    public Guid OriginalProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase login handle.
    /// </summary>
    public string NormalizedLogin { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the last known display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this identity is primary.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this identity was linked.
    /// </summary>
    public DateTimeOffset LinkedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when this identity was last unlinked.
    /// </summary>
    public DateTimeOffset? LastUnlinkedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a viewer queue.
/// </summary>
public sealed class PortableViewerQueueDto
{
    /// <summary>
    /// Gets or sets the original queue identifier for remapping entries.
    /// </summary>
    public Guid OriginalQueueId { get; set; }

    /// <summary>
    /// Gets or sets the queue title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the workspace-unique queue slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this queue is primary.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the queue lifecycle status.
    /// </summary>
    public EngagementInstanceStatus Status { get; set; } = EngagementInstanceStatus.Draft;

    /// <summary>
    /// Gets or sets the serialized eligibility rules JSON.
    /// </summary>
    public string EligibilityRulesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the optional maximum queue size.
    /// </summary>
    public int? MaxSize { get; set; }

    /// <summary>
    /// Gets or sets the loyalty points cost to join.
    /// </summary>
    public long EntryCostPoints { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether voluntary leave refunds points.
    /// </summary>
    public bool RefundOnLeave { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether cancellation refunds points.
    /// </summary>
    public bool RefundOnCancel { get; set; }

    /// <summary>
    /// Gets or sets the optional bound game category.
    /// </summary>
    public string? BoundGameCategory { get; set; }

    /// <summary>
    /// Gets or sets the optional normalized bound game category.
    /// </summary>
    public string? NormalizedBoundGameCategory { get; set; }

    /// <summary>
    /// Gets or sets the optional bound platform category identifier.
    /// </summary>
    public string? BoundPlatformCategoryId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the queue auto-activates on category match.
    /// </summary>
    public bool AutoActivateOnCategoryMatch { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auto-activation promotes the queue to primary.
    /// </summary>
    public bool PromoteToPrimaryOnAutoActivate { get; set; }

    /// <summary>
    /// Gets or sets the optional auto-close duration in seconds.
    /// </summary>
    public int? AutoCloseDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional close deadline timestamp.
    /// </summary>
    public DateTimeOffset? ClosesAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional remaining paused seconds.
    /// </summary>
    public int? PausedRemainingSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional warning-before-close seconds.
    /// </summary>
    public int? WarningBeforeCloseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional close warning sent timestamp.
    /// </summary>
    public DateTimeOffset? CloseWarningSentAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auto-close announces in chat.
    /// </summary>
    public bool AnnounceOnAutoClose { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close timestamp.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a viewer queue entry.
/// </summary>
public sealed class PortableViewerQueueEntryDto
{
    /// <summary>
    /// Gets or sets the original queue identifier.
    /// </summary>
    public Guid OriginalQueueId { get; set; }

    /// <summary>
    /// Gets or sets the optional original viewer profile identifier.
    /// </summary>
    public Guid? OriginalViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional note.
    /// </summary>
    public string? Note { get; set; }

    /// <summary>
    /// Gets or sets the entry status.
    /// </summary>
    public ViewerQueueEntryStatus Status { get; set; } = ViewerQueueEntryStatus.Waiting;

    /// <summary>
    /// Gets or sets the FIFO position.
    /// </summary>
    public int Position { get; set; }

    /// <summary>
    /// Gets or sets the loyalty points paid.
    /// </summary>
    public long PointsPaid { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether points were refunded.
    /// </summary>
    public bool PointsRefunded { get; set; }

    /// <summary>
    /// Gets or sets the UTC join timestamp.
    /// </summary>
    public DateTimeOffset JoinedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC picked timestamp.
    /// </summary>
    public DateTimeOffset? PickedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a poll.
/// </summary>
public sealed class PortablePollDto
{
    /// <summary>
    /// Gets or sets the original poll identifier.
    /// </summary>
    public Guid OriginalPollId { get; set; }

    /// <summary>
    /// Gets or sets the poll title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the poll slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this poll is primary.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle status.
    /// </summary>
    public EngagementInstanceStatus Status { get; set; } = EngagementInstanceStatus.Draft;

    /// <summary>
    /// Gets or sets the serialized eligibility rules JSON.
    /// </summary>
    public string EligibilityRulesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets a value indicating whether voters may change votes.
    /// </summary>
    public bool AllowVoteChange { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether voting requires a command.
    /// </summary>
    public bool RequireCommandToVote { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional custom voting command trigger.
    /// </summary>
    public string? CustomVotingCommand { get; set; }

    /// <summary>
    /// Gets or sets the maximum selectable options per voter.
    /// </summary>
    public int MaxChoices { get; set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether option-text voting is allowed.
    /// </summary>
    public bool AllowOptionTextVoting { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional auto-close duration in seconds.
    /// </summary>
    public int? AutoCloseDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close deadline.
    /// </summary>
    public DateTimeOffset? ClosesAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional remaining paused seconds.
    /// </summary>
    public int? PausedRemainingSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional warning-before-close seconds.
    /// </summary>
    public int? WarningBeforeCloseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close warning timestamp.
    /// </summary>
    public DateTimeOffset? CloseWarningSentAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auto-close announces in chat.
    /// </summary>
    public bool AnnounceOnAutoClose { get; set; } = true;

    /// <summary>
    /// Gets or sets results visibility mode.
    /// </summary>
    public PollResultsVisibility ResultsVisibility { get; set; } = PollResultsVisibility.Live;

    /// <summary>
    /// Gets or sets the display chart style.
    /// </summary>
    public PollDisplayType DisplayType { get; set; } = PollDisplayType.BarChart;

    /// <summary>
    /// Gets or sets a value indicating whether vote counts are shown.
    /// </summary>
    public bool ShowVoteCount { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether vote percentages are shown.
    /// </summary>
    public bool ShowVotePercent { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close timestamp.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a poll option.
/// </summary>
public sealed class PortablePollOptionDto
{
    /// <summary>
    /// Gets or sets the original option identifier.
    /// </summary>
    public Guid OriginalOptionId { get; set; }

    /// <summary>
    /// Gets or sets the original parent poll identifier.
    /// </summary>
    public Guid OriginalPollId { get; set; }

    /// <summary>
    /// Gets or sets the 1-based option number.
    /// </summary>
    public int OptionNumber { get; set; }

    /// <summary>
    /// Gets or sets the option label.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase label.
    /// </summary>
    public string NormalizedLabel { get; set; } = string.Empty;
}

/// <summary>
/// Portable representation of a poll vote.
/// </summary>
public sealed class PortablePollVoteDto
{
    /// <summary>
    /// Gets or sets the original poll identifier.
    /// </summary>
    public Guid OriginalPollId { get; set; }

    /// <summary>
    /// Gets or sets the original option identifier.
    /// </summary>
    public Guid OriginalOptionId { get; set; }

    /// <summary>
    /// Gets or sets the original viewer profile identifier.
    /// </summary>
    public Guid OriginalViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the voter display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC vote timestamp.
    /// </summary>
    public DateTimeOffset VotedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a raffle.
/// </summary>
public sealed class PortableRaffleDto
{
    /// <summary>
    /// Gets or sets the original raffle identifier.
    /// </summary>
    public Guid OriginalRaffleId { get; set; }

    /// <summary>
    /// Gets or sets the raffle title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the raffle slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this raffle is primary.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle status.
    /// </summary>
    public EngagementInstanceStatus Status { get; set; } = EngagementInstanceStatus.Draft;

    /// <summary>
    /// Gets or sets the optional chat entry keyword.
    /// </summary>
    public string? Keyword { get; set; }

    /// <summary>
    /// Gets or sets the serialized eligibility rules JSON.
    /// </summary>
    public string EligibilityRulesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the entry cost in points.
    /// </summary>
    public long EntryCostPoints { get; set; }

    /// <summary>
    /// Gets or sets the maximum purchased entries per viewer.
    /// </summary>
    public int MaxEntriesPerViewer { get; set; } = 1;

    /// <summary>
    /// Gets or sets the optional maximum total tickets per viewer.
    /// </summary>
    public int? MaxTotalTicketsPerViewer { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether cancellation before draw refunds points.
    /// </summary>
    public bool RefundOnCancelBeforeDraw { get; set; } = true;

    /// <summary>
    /// Gets or sets the ticket weight stacking mode.
    /// </summary>
    public RaffleWeightStackingMode WeightStackingMode { get; set; } = RaffleWeightStackingMode.HighestMatch;

    /// <summary>
    /// Gets or sets the serialized ticket weight rules JSON array.
    /// </summary>
    public string WeightRulesJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets a value indicating whether drawn winners are removed from redraw pools.
    /// </summary>
    public bool RemoveWinnerOnRedraw { get; set; } = true;

    /// <summary>
    /// Gets or sets the repeat winner cooldown in hours.
    /// </summary>
    public int RepeatWinnerCooldownHours { get; set; }

    /// <summary>
    /// Gets or sets the repeat winner cooldown in raffle count.
    /// </summary>
    public int RepeatWinnerCooldownRaffles { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether repeat winner cooldowns are bypassed.
    /// </summary>
    public bool AllowRepeatWinnersOverride { get; set; }

    /// <summary>
    /// Gets or sets the winner claim timeout in seconds.
    /// </summary>
    public int WinnerClaimTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the optional auto-close duration in seconds.
    /// </summary>
    public int? AutoCloseDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close deadline.
    /// </summary>
    public DateTimeOffset? ClosesAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional remaining paused seconds.
    /// </summary>
    public int? PausedRemainingSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional warning-before-close seconds.
    /// </summary>
    public int? WarningBeforeCloseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close warning sent timestamp.
    /// </summary>
    public DateTimeOffset? CloseWarningSentAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auto-close announces in chat.
    /// </summary>
    public bool AnnounceOnAutoClose { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC close timestamp.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a raffle entry.
/// </summary>
public sealed class PortableRaffleEntryDto
{
    /// <summary>
    /// Gets or sets the original raffle identifier.
    /// </summary>
    public Guid OriginalRaffleId { get; set; }

    /// <summary>
    /// Gets or sets the original viewer profile identifier.
    /// </summary>
    public Guid OriginalViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the purchased entries count.
    /// </summary>
    public int PurchasedEntries { get; set; }

    /// <summary>
    /// Gets or sets the bonus entries count.
    /// </summary>
    public int BonusEntries { get; set; }

    /// <summary>
    /// Gets or sets the effective ticket count.
    /// </summary>
    public int EffectiveTickets { get; set; }

    /// <summary>
    /// Gets or sets the loyalty points paid.
    /// </summary>
    public long PointsPaid { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether points were refunded.
    /// </summary>
    public bool PointsRefunded { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this entry was removed from the draw pool.
    /// </summary>
    public bool IsRemovedFromPool { get; set; }

    /// <summary>
    /// Gets or sets the UTC entry timestamp.
    /// </summary>
    public DateTimeOffset EnteredAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a raffle winner record.
/// </summary>
public sealed class PortableRaffleWinnerDto
{
    /// <summary>
    /// Gets or sets the original raffle identifier.
    /// </summary>
    public Guid OriginalRaffleId { get; set; }

    /// <summary>
    /// Gets or sets the original viewer profile identifier.
    /// </summary>
    public Guid OriginalViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the winner display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the 1-based draw sequence number.
    /// </summary>
    public int DrawSequence { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this draw was a reroll.
    /// </summary>
    public bool IsReroll { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC claim deadline.
    /// </summary>
    public DateTimeOffset? ClaimDeadlineUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC claimed timestamp.
    /// </summary>
    public DateTimeOffset? ClaimedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional claimed platform identifier.
    /// </summary>
    public string? ClaimedPlatformId { get; set; }

    /// <summary>
    /// Gets or sets the optional claimed message text.
    /// </summary>
    public string? ClaimedMessage { get; set; }

    /// <summary>
    /// Gets or sets the UTC draw timestamp.
    /// </summary>
    public DateTimeOffset DrawnAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a betting pool.
/// </summary>
public sealed class PortableBettingPoolDto
{
    /// <summary>
    /// Gets or sets the original betting pool identifier.
    /// </summary>
    public Guid OriginalPoolId { get; set; }

    /// <summary>
    /// Gets or sets the pool title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the workspace-unique slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the pool lifecycle status.
    /// </summary>
    public BettingPoolStatus Status { get; set; } = BettingPoolStatus.Open;

    /// <summary>
    /// Gets or sets the payout mode.
    /// </summary>
    public BettingPayoutMode PayoutMode { get; set; } = BettingPayoutMode.Parimutuel;

    /// <summary>
    /// Gets or sets the minimum bet points.
    /// </summary>
    public long MinBetPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum bet points (<c>0</c> means unlimited).
    /// </summary>
    public long MaxBetPoints { get; set; }

    /// <summary>
    /// Gets or sets the optional auto-lock duration in seconds.
    /// </summary>
    public int? LockDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC lock timestamp.
    /// </summary>
    public DateTimeOffset? LocksAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional original winning option identifier for two-pass remapping.
    /// </summary>
    public Guid? OriginalWinningOptionId { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC locked timestamp.
    /// </summary>
    public DateTimeOffset? LockedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC resolved timestamp.
    /// </summary>
    public DateTimeOffset? ResolvedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a betting pool option.
/// </summary>
public sealed class PortableBettingOptionDto
{
    /// <summary>
    /// Gets or sets the original option identifier.
    /// </summary>
    public Guid OriginalOptionId { get; set; }

    /// <summary>
    /// Gets or sets the original parent betting pool identifier.
    /// </summary>
    public Guid OriginalPoolId { get; set; }

    /// <summary>
    /// Gets or sets the 1-based option number.
    /// </summary>
    public int OptionNumber { get; set; }

    /// <summary>
    /// Gets or sets the display label.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase label.
    /// </summary>
    public string NormalizedLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the fixed-odds payout multiplier.
    /// </summary>
    public decimal FixedOddsMultiplier { get; set; } = 2.0m;
}

/// <summary>
/// Portable representation of a betting pool wager.
/// </summary>
public sealed class PortableBettingWagerDto
{
    /// <summary>
    /// Gets or sets the original betting pool identifier.
    /// </summary>
    public Guid OriginalPoolId { get; set; }

    /// <summary>
    /// Gets or sets the original betting option identifier.
    /// </summary>
    public Guid OriginalOptionId { get; set; }

    /// <summary>
    /// Gets or sets the original viewer profile identifier.
    /// </summary>
    public Guid OriginalViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the platform user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the wagered points amount.
    /// </summary>
    public long AmountPoints { get; set; }

    /// <summary>
    /// Gets or sets the resolved payout points.
    /// </summary>
    public long PayoutPoints { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the wager was refunded.
    /// </summary>
    public bool IsRefunded { get; set; }

    /// <summary>
    /// Gets or sets the UTC placed timestamp.
    /// </summary>
    public DateTimeOffset PlacedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a per-user moderation strike record.
/// </summary>
public sealed class PortableUserModerationRecordDto
{
    /// <summary>
    /// Gets or sets the normalized platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the last observed username.
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the moderation filter category.
    /// </summary>
    public ModerationFilterCategory FilterCategory { get; set; }

    /// <summary>
    /// Gets or sets the active strike count.
    /// </summary>
    public int StrikeCount { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC last offense timestamp.
    /// </summary>
    public DateTimeOffset? LastOffenseAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the most recent moderation action type.
    /// </summary>
    public ModerationActionType LastActionType { get; set; }

    /// <summary>
    /// Gets or sets the optional original matched filter rule identifier for remapping.
    /// </summary>
    public Guid? OriginalLastMatchedRuleId { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a workspace media VFS asset metadata record.
/// </summary>
public sealed class PortableMediaAssetDto
{
    /// <summary>
    /// Gets or sets the original media asset identifier for remapping overlay and cup asset references during import.
    /// </summary>
    public Guid OriginalAssetId { get; set; }

    /// <summary>
    /// Gets or sets the normalized relative VFS path.
    /// </summary>
    public string VfsPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name for the media asset.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server-sniffed MIME content type.
    /// </summary>
    public string MimeType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the file size in bytes.
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the lowercase hexadecimal SHA-256 digest.
    /// </summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional pixel width.
    /// </summary>
    public int? Width { get; set; }

    /// <summary>
    /// Gets or sets the optional pixel height.
    /// </summary>
    public int? Height { get; set; }

    /// <summary>
    /// Gets or sets the optional playback duration in milliseconds.
    /// </summary>
    public int? DurationMs { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a unified <c>WorkspaceOverlay</c>.
/// </summary>
public sealed class PortableOverlayDto
{
    /// <summary>
    /// Gets or sets the original overlay identifier for remapping physics cup states during import.
    /// </summary>
    public Guid OriginalOverlayId { get; set; }

    /// <summary>
    /// Gets or sets the overlay display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized overlay slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the canvas width in pixels.
    /// </summary>
    public int Width { get; set; } = 1920;

    /// <summary>
    /// Gets or sets the canvas height in pixels.
    /// </summary>
    public int Height { get; set; } = 1080;

    /// <summary>
    /// Gets or sets the viewport scaling mode.
    /// </summary>
    public OverlayScalingMode ScalingMode { get; set; } = OverlayScalingMode.ProportionalFit;

    /// <summary>
    /// Gets or sets the serialized overlay canvas definition JSON.
    /// </summary>
    public string DefinitionJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the optional canvas-wide custom CSS.
    /// </summary>
    public string? CustomCss { get; set; }

    /// <summary>
    /// Gets or sets the optional serialized JSON array of allowlisted external font URLs.
    /// </summary>
    public string? ExternalFontUrlsJson { get; set; }

    /// <summary>
    /// Gets or sets the optional editor reference Media VFS asset identifier.
    /// </summary>
    public Guid? EditorReferenceAssetId { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation timestamp.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
