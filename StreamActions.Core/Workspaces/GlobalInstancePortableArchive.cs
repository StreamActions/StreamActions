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

using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Represents the portable root-only global instance manifest stored as <c>global-manifest.json</c> inside a <c>.sabackup</c> ZIP archive.
/// </summary>
public sealed class GlobalInstancePortableArchive
{
    /// <summary>
    /// Gets or sets the archive schema version (<c>1</c>).
    /// </summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Gets or sets the archive scope (<see cref="BackupArchiveScope.GlobalInstance"/>).
    /// </summary>
    public BackupArchiveScope ArchiveScope { get; set; } = BackupArchiveScope.GlobalInstance;

    /// <summary>
    /// Gets or sets the UTC timestamp when the archive was exported.
    /// </summary>
    public DateTimeOffset ExportedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether individual workspace archives are bundled inside this ZIP container.
    /// </summary>
    public bool IncludesWorkspaces { get; set; }

    /// <summary>
    /// Gets or sets the export options used to produce this archive.
    /// </summary>
    public GlobalInstanceBackupOptions? Options { get; set; }

    /// <summary>
    /// Gets or sets index entries describing bundled workspace manifests when <see cref="IncludesWorkspaces"/> is <see langword="true"/>.
    /// </summary>
    public IReadOnlyList<GlobalWorkspaceBundleEntryDto> Workspaces { get; set; } = [];

    /// <summary>
    /// Gets or sets portable instance-wide settings (excluding encrypted secrets, install ID, and local fingerprints).
    /// </summary>
    public PortableInstanceSettingsDto? InstanceSettings { get; set; }

    /// <summary>
    /// Gets or sets global Tier-1 permission groups (including workspace resource quotas).
    /// </summary>
    public IReadOnlyList<PortablePermissionGroupDto> GlobalPermissionGroups { get; set; } = [];

    /// <summary>
    /// Gets or sets permission grants belonging to <see cref="GlobalPermissionGroups"/>.
    /// </summary>
    public IReadOnlyList<PortablePermissionGrantDto> GlobalPermissionGrants { get; set; } = [];

    /// <summary>
    /// Gets or sets explicit platform user members belonging to <see cref="GlobalPermissionGroups"/>.
    /// </summary>
    public IReadOnlyList<PortablePermissionGroupMemberDto> GlobalPermissionGroupMembers { get; set; } = [];

    /// <summary>
    /// Gets or sets workspace assignments to global Tier-1 permission groups mapped by workspace slug and global group name.
    /// </summary>
    public IReadOnlyList<PortableWorkspaceGlobalGroupAssignmentDto> WorkspaceGlobalGroupAssignments { get; set; } = [];

    /// <summary>
    /// Gets or sets global blocklist subscriptions (configuration only; fetch caches omitted).
    /// </summary>
    public IReadOnlyList<PortableBlocklistSubscriptionDto> GlobalBlocklistSubscriptions { get; set; } = [];

    /// <summary>
    /// Gets or sets global plugin state entries.
    /// </summary>
    public IReadOnlyList<PortablePluginStateDto> GlobalPluginStates { get; set; } = [];

    /// <summary>
    /// Gets or sets configured remote plugin repositories (fetch cache metadata omitted).
    /// </summary>
    public IReadOnlyList<PortablePluginRepositoryDto> PluginRepositories { get; set; } = [];

    /// <summary>
    /// Gets or sets trusted plugin publisher public signing keys.
    /// </summary>
    public IReadOnlyList<PortablePluginTrustedKeyDto> PluginTrustedKeys { get; set; } = [];

    /// <summary>
    /// Gets or sets external HTTP private-endpoint allowlist rules with authorized workspaces mapped by slug.
    /// </summary>
    public IReadOnlyList<PortableExternalHttpAllowlistEntryDto> ExternalHttpAllowlistEntries { get; set; } = [];

    /// <summary>
    /// Gets or sets global external OIDC identity provider metadata (excluding client secrets).
    /// </summary>
    public IReadOnlyList<PortableExternalOidcProviderDto> GlobalOidcProviders { get; set; } = [];

    /// <summary>
    /// Gets or sets non-secret descriptors for excluded global secrets, tokens, and disaster-recovery keys.
    /// </summary>
    public IReadOnlyList<ExcludedSecretDescriptor> ExcludedSecrets { get; set; } = [];
}

/// <summary>
/// Index entry identifying a bundled workspace archive within a global instance <c>.sabackup</c> ZIP container.
/// </summary>
public sealed class GlobalWorkspaceBundleEntryDto
{
    /// <summary>
    /// Gets or sets the source workspace identifier.
    /// </summary>
    public Guid SourceWorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the normalized lowercase workspace slug used to match target workspaces on restore.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the workspace display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the primary platform identifier of the workspace.
    /// </summary>
    public string PrimaryPlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the relative ZIP entry path pointing to this workspace's manifest JSON.
    /// </summary>
    public string ManifestEntryPath { get; set; } = string.Empty;
}

/// <summary>
/// Portable subset of <see cref="InstanceSettings"/> excluding encrypted secrets, install identifiers, and host-local fingerprints.
/// </summary>
public sealed class PortableInstanceSettingsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether Sentry telemetry opt-in is enabled.
    /// </summary>
    public bool SentryOptIn { get; set; }

    /// <summary>
    /// Gets or sets the optional custom Sentry DSN override.
    /// </summary>
    public string? SentryCustomDsn { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Sentry telemetry is enabled.
    /// </summary>
    public bool SentryEnabled { get; set; }

    /// <summary>
    /// Gets or sets the Sentry performance traces sample rate.
    /// </summary>
    public double SentryTracesSampleRate { get; set; }

    /// <summary>
    /// Gets or sets the optional runtime log level overrides JSON map.
    /// </summary>
    public string? LogLevelsJson { get; set; }

    /// <summary>
    /// Gets or sets the interval in hours between automated database backups.
    /// </summary>
    public int BackupIntervalHours { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of rolling database backup files retained.
    /// </summary>
    public int MaxBackupFiles { get; set; }

    /// <summary>
    /// Gets or sets the instance display name.
    /// </summary>
    public string InstanceName { get; set; } = "StreamActions";

    /// <summary>
    /// Gets or sets the TOTP issuer label.
    /// </summary>
    public string TotpIssuerName { get; set; } = "StreamActions";

    /// <summary>
    /// Gets or sets the instance OAuth application policy.
    /// </summary>
    public string InstanceOAuthAppPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets optional per-platform OAuth application policy overrides JSON.
    /// </summary>
    public string? PlatformOAuthAppPoliciesJson { get; set; }

    /// <summary>
    /// Gets or sets the instance bot account policy.
    /// </summary>
    public string InstanceBotAccountPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether open self-registration is permitted.
    /// </summary>
    public bool AllowOpenRegistration { get; set; }

    /// <summary>
    /// Gets or sets the external OIDC login mode.
    /// </summary>
    public ExternalOidcLoginMode ExternalOidcLoginMode { get; set; } = ExternalOidcLoginMode.Allowed;

    /// <summary>
    /// Gets or sets the WebAuthn passkey availability policy.
    /// </summary>
    public MfaMethodAvailability MfaPasskeyAvailability { get; set; } = MfaMethodAvailability.Allowed;

    /// <summary>
    /// Gets or sets the TOTP availability policy.
    /// </summary>
    public MfaMethodAvailability MfaTotpAvailability { get; set; } = MfaMethodAvailability.Allowed;

    /// <summary>
    /// Gets or sets the panel login MFA requirement.
    /// </summary>
    public PanelLoginMfaRequirement LoginMfaRequirement { get; set; } = PanelLoginMfaRequirement.Optional;

    /// <summary>
    /// Gets or sets the step-up sudo MFA policy.
    /// </summary>
    public StepUpSudoPolicy StepUpSudoPolicy { get; set; } = StepUpSudoPolicy.Required;

    /// <summary>
    /// Gets or sets a value indicating whether verifier tokens must expire.
    /// </summary>
    public bool RequireVerifierTokenExpiry { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum verifier token lifetime in days.
    /// </summary>
    public int? MaxVerifierTokenLifetimeDays { get; set; }

    /// <summary>
    /// Gets or sets the post-stream grace period in minutes.
    /// </summary>
    public int PostStreamGracePeriodMinutes { get; set; } = 30;

    /// <summary>
    /// Gets or sets the off-stream script idle timeout in minutes.
    /// </summary>
    public int OffStreamScriptIdleTimeoutMinutes { get; set; } = 3;

    /// <summary>
    /// Gets or sets the ClearScript execution timeout in seconds.
    /// </summary>
    public int ClearScriptExecutionTimeoutSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets the maximum concurrent ClearScript executions per workspace.
    /// </summary>
    public int ClearScriptMaxConcurrencyPerWorkspace { get; set; } = 4;

    /// <summary>
    /// Gets or sets the optional global ClearScript RAM cap in bytes.
    /// </summary>
    public long? MaxGlobalClearScriptRamBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional global media storage ceiling in bytes.
    /// </summary>
    public long? MaxGlobalMediaStorageBytes { get; set; } = InstanceSettings.DefaultMaxGlobalMediaStorageBytes;

    /// <summary>
    /// Gets or sets the global ClearScript RAM cap percentage.
    /// </summary>
    public int MaxGlobalClearScriptRamPercent { get; set; } = 25;

    /// <summary>
    /// Gets or sets the ClearScript memory pressure high-watermark percentage.
    /// </summary>
    public int ClearScriptMemoryPressureHighWatermarkPercent { get; set; } = 85;

    /// <summary>
    /// Gets or sets the default UI color theme mode.
    /// </summary>
    public UiThemeMode DefaultTheme { get; set; } = UiThemeMode.SystemDefault;

    /// <summary>
    /// Gets or sets the default UI BCP-47 culture code.
    /// </summary>
    public string DefaultUiCulture { get; set; } = "en-US";

    /// <summary>
    /// Gets or sets the optional operator broadcast banner message.
    /// </summary>
    public string? BroadcastMessage { get; set; }

    /// <summary>
    /// Gets or sets the severity of <see cref="BroadcastMessage"/>.
    /// </summary>
    public InstanceBroadcastSeverity BroadcastSeverity { get; set; } = InstanceBroadcastSeverity.Info;

    /// <summary>
    /// Gets or sets the optional broadcast expiration timestamp.
    /// </summary>
    public DateTimeOffset? BroadcastExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether automatic plugin repository update scanning is enabled.
    /// </summary>
    public bool PluginUpdateAutoScanEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the plugin update scan interval in minutes.
    /// </summary>
    public int PluginUpdateScanIntervalMinutes { get; set; } = 360;

    /// <summary>
    /// Gets or sets a value indicating whether automatic application update checking is enabled.
    /// </summary>
    public bool AppUpdateAutoScanEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the application update check interval in minutes.
    /// </summary>
    public int AppUpdateScanIntervalMinutes { get; set; } = InstanceSettings.DefaultAppUpdateScanIntervalMinutes;

    /// <summary>
    /// Gets or sets the optional public webhook base URL string.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mirrors EF Core nullable string column in archive DTO.")]
    public string? PublicWebhookBaseUrl { get; set; }

    /// <summary>
    /// Gets or sets the platform sharding workspace threshold.
    /// </summary>
    public int PlatformShardingWorkspaceThreshold { get; set; } = 2;

    /// <summary>
    /// Gets or sets the Twitch EventSub transport selection mode.
    /// </summary>
    public string TwitchEventSubTransportMode { get; set; } = "Auto";

    /// <summary>
    /// Gets or sets the maximum concurrent global backup jobs.
    /// </summary>
    public int MaxConcurrentGlobalBackups { get; set; } = 2;

    /// <summary>
    /// Gets or sets the maximum queued global backup jobs.
    /// </summary>
    public int MaxQueuedGlobalBackups { get; set; } = 16;

    /// <summary>
    /// Gets or sets the global backup archive storage ceiling in bytes.
    /// </summary>
    public long MaxGlobalBackupStorageBytes { get; set; } = InstanceSettings.DefaultMaxGlobalBackupStorageBytes;

    /// <summary>
    /// Gets or sets the workspace backup job timeout in minutes.
    /// </summary>
    public int WorkspaceBackupJobTimeoutMinutes { get; set; } = 15;

    /// <summary>
    /// Gets or sets the rolling database backup storage ceiling in bytes.
    /// </summary>
    public long MaxDatabaseBackupStorageBytes { get; set; } = InstanceSettings.DefaultMaxDatabaseBackupStorageBytes;

    /// <summary>
    /// Gets or sets the workspace audit log retention period in days.
    /// </summary>
    public int AuditLogRetentionDays { get; set; } = 90;

    /// <summary>
    /// Gets or sets the account lockout consecutive failure threshold.
    /// </summary>
    public int AccountLockoutThreshold { get; set; } = 5;

    /// <summary>
    /// Gets or sets the initial account lockout duration in seconds.
    /// </summary>
    public int AccountLockoutBaseSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the maximum account lockout duration in seconds.
    /// </summary>
    public int AccountLockoutMaxSeconds { get; set; } = 3600;

    /// <summary>
    /// Gets or sets the sliding failure decay window in minutes.
    /// </summary>
    public int AccountLockoutFailureWindowMinutes { get; set; } = 1440;
}

/// <summary>
/// Portable workspace-to-global-permission-group assignment keyed by natural names.
/// </summary>
public sealed class PortableWorkspaceGlobalGroupAssignmentDto
{
    /// <summary>
    /// Gets or sets the normalized lowercase workspace slug.
    /// </summary>
    public string WorkspaceSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the global permission group name.
    /// </summary>
    public string GlobalGroupName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC assignment timestamp.
    /// </summary>
    public DateTimeOffset AssignedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of a plugin repository feed configuration (fetch cache omitted).
/// </summary>
public sealed class PortablePluginRepositoryDto
{
    /// <summary>
    /// Gets or sets the repository slug identifier.
    /// </summary>
    public string RepositoryId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the HTTPS index URL string.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mirrors EF Core string column in archive DTO.")]
    public string IndexUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the repository is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether this is a built-in repository.
    /// </summary>
    public bool IsBuiltIn { get; set; }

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
/// Portable representation of a trusted plugin publisher public key.
/// </summary>
public sealed class PortablePluginTrustedKeyDto
{
    /// <summary>
    /// Gets or sets the deterministic SHA-256 key identifier.
    /// </summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the publisher identifier.
    /// </summary>
    public string PublisherId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the canonical signature algorithm identifier.
    /// </summary>
    public string Algorithm { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the SubjectPublicKeyInfo PEM public key text.
    /// </summary>
    public string PublicKeyPem { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the key is revoked.
    /// </summary>
    public bool IsRevoked { get; set; }

    /// <summary>
    /// Gets or sets optional operator notes.
    /// </summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Gets or sets the UTC registration timestamp.
    /// </summary>
    public DateTimeOffset AddedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-update timestamp.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Portable representation of an external private-endpoint HTTP allowlist entry with workspace slugs.
/// </summary>
public sealed class PortableExternalHttpAllowlistEntryDto
{
    /// <summary>
    /// Gets or sets the operator label.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the allowed URI scheme.
    /// </summary>
    public string Scheme { get; set; } = Uri.UriSchemeHttp;

    /// <summary>
    /// Gets or sets the normalized <c>host:port</c> authority.
    /// </summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the exact canonical URI path.
    /// </summary>
    public string AbsolutePath { get; set; } = "/";

    /// <summary>
    /// Gets or sets the slugs of workspaces authorized to reach this endpoint.
    /// </summary>
    public IReadOnlyList<string> AuthorizedWorkspaceSlugs { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether <c>$secret.*</c> token injection is permitted.
    /// </summary>
    public bool AllowSecrets { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the rule is enabled.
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
/// Summarizes item counts, bundled workspace outcomes, and excluded secrets resulting from importing a global instance <c>.sabackup</c> archive.
/// </summary>
public sealed class GlobalInstanceArchiveImportSummary
{
    /// <summary>
    /// Gets or sets the UTC timestamp when the archive was exported.
    /// </summary>
    public DateTimeOffset ExportedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the conflict mode used during import.
    /// </summary>
    public WorkspaceArchiveConflictMode ConflictMode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the archive included bundled workspaces.
    /// </summary>
    public bool IncludedWorkspaces { get; set; }

    /// <summary>
    /// Gets or sets the per-entity count of global records inserted.
    /// </summary>
    public IReadOnlyDictionary<string, int> ImportedCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the per-entity count of global records updated.
    /// </summary>
    public IReadOnlyDictionary<string, int> UpdatedCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the per-entity count of global records skipped.
    /// </summary>
    public IReadOnlyDictionary<string, int> SkippedCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets import summaries for each bundled workspace restored during import.
    /// </summary>
    public IReadOnlyList<WorkspaceArchiveImportSummary> WorkspaceSummaries { get; set; } = [];

    /// <summary>
    /// Gets or sets slugs of bundled workspaces skipped because no owner panel user was available to create them.
    /// </summary>
    public IReadOnlyList<string> SkippedWorkspaceSlugs { get; set; } = [];

    /// <summary>
    /// Gets or sets the aggregated non-secret descriptors for global and bundled workspace excluded secrets.
    /// </summary>
    public IReadOnlyList<ExcludedSecretDescriptor> ExcludedSecrets { get; set; } = [];
}
