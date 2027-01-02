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
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Represents global instance-wide settings persisted in the database.
/// </summary>
public sealed class InstanceSettings
{
    /// <summary>
    /// Gets or sets the unique settings row identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the anonymous installation identifier for opt-in telemetry.
    /// </summary>
    public Guid AnonymousInstallId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the operator has opted into Sentry telemetry.
    /// </summary>
    public bool SentryOptIn { get; set; }

    /// <summary>
    /// Gets or sets an optional custom Sentry DSN override.
    /// </summary>
    public string? SentryCustomDsn { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Sentry telemetry is currently enabled.
    /// </summary>
    public bool SentryEnabled { get; set; }

    /// <summary>
    /// Gets or sets the Sentry performance traces sample rate.
    /// </summary>
    public double SentryTracesSampleRate { get; set; }

    /// <summary>
    /// Gets or sets the optional serialized JSON map of runtime log level overrides.
    /// </summary>
    public string? LogLevelsJson { get; set; }

    /// <summary>
    /// Gets or sets the interval in hours between automated database backups.
    /// </summary>
    public int BackupIntervalHours { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of rolling database backup files to retain.
    /// </summary>
    public int MaxBackupFiles { get; set; }

    /// <summary>
    /// Gets or sets the operator-configured display name for this instance.
    /// </summary>
    public string InstanceName { get; set; } = "StreamActions";

    /// <summary>
    /// Gets or sets the issuer label displayed in generated <c>otpauth://</c> TOTP provisioning URIs.
    /// </summary>
    public string TotpIssuerName { get; set; } = "StreamActions";

    /// <summary>
    /// Gets or sets the instance-wide OAuth application policy.
    /// </summary>
    public string InstanceOAuthAppPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional serialized JSON map of per-platform OAuth application policy overrides (<c>platformId -&gt; policy</c>).
    /// </summary>
    public string? PlatformOAuthAppPoliciesJson { get; set; }

    /// <summary>
    /// Gets or sets the instance-wide bot account policy.
    /// </summary>
    public string InstanceBotAccountPolicy { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional encrypted JSON containing platform OAuth client configurations.
    /// </summary>
    public string? EncryptedPlatformOAuthConfigJson { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether open self-registration via external OIDC is permitted.
    /// </summary>
    public bool AllowOpenRegistration { get; set; }

    /// <summary>
    /// Gets or sets the external OpenID Connect login mode for panel authentication.
    /// </summary>
    public ExternalOidcLoginMode ExternalOidcLoginMode { get; set; } = ExternalOidcLoginMode.Allowed;

    /// <summary>
    /// Gets or sets the instance-wide availability policy for WebAuthn passkeys.
    /// </summary>
    public MfaMethodAvailability MfaPasskeyAvailability { get; set; } = MfaMethodAvailability.Allowed;

    /// <summary>
    /// Gets or sets the instance-wide availability policy for TOTP authenticator apps.
    /// </summary>
    public MfaMethodAvailability MfaTotpAvailability { get; set; } = MfaMethodAvailability.Allowed;

    /// <summary>
    /// Gets or sets the instance-wide panel login MFA requirement.
    /// </summary>
    public PanelLoginMfaRequirement LoginMfaRequirement { get; set; } = PanelLoginMfaRequirement.Optional;

    /// <summary>
    /// Gets or sets the instance-wide step-up ("Sudo Mode") MFA policy for sensitive actions.
    /// </summary>
    public StepUpSudoPolicy StepUpSudoPolicy { get; set; } = StepUpSudoPolicy.Required;

    /// <summary>
    /// Gets or sets a value indicating whether all workspace verifier tokens on this instance must have an expiration timestamp.
    /// </summary>
    public bool RequireVerifierTokenExpiry { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum allowed lifetime in days (1 to 3650) for workspace verifier tokens on this instance.
    /// </summary>
    public int? MaxVerifierTokenLifetimeDays { get; set; }

    /// <summary>
    /// Gets or sets the post-stream grace period in minutes during which stream-session scripts and schedules remain active after <c>stream.offline</c>.
    /// </summary>
    public int PostStreamGracePeriodMinutes { get; set; } = 30;

    /// <summary>
    /// Gets or sets the inactivity timeout in minutes before off-stream event-triggered ClearScript isolates are automatically unloaded.
    /// </summary>
    public int OffStreamScriptIdleTimeoutMinutes { get; set; } = 3;

    /// <summary>
    /// Gets or sets the per-invocation CPU execution timeout in seconds for ClearScript V8 script calls.
    /// </summary>
    public int ClearScriptExecutionTimeoutSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets the maximum number of concurrent ClearScript V8 executions allowed per workspace.
    /// </summary>
    public int ClearScriptMaxConcurrencyPerWorkspace { get; set; } = 4;

    /// <summary>
    /// Default instance-wide ceiling in bytes for total uploaded media storage across all workspaces (5 GiB).
    /// </summary>
    public const long DefaultMaxGlobalMediaStorageBytes = 5L * 1024L * 1024L * 1024L;

    /// <summary>
    /// Default instance-wide ceiling in bytes for total stored backup archive jobs (4 GiB).
    /// </summary>
    public const long DefaultMaxGlobalBackupStorageBytes = 4L * 1024L * 1024L * 1024L;

    /// <summary>
    /// Minimum allowed instance-wide ceiling in bytes for total stored backup archive jobs (512 MiB).
    /// </summary>
    public const long MinMaxGlobalBackupStorageBytes = 512L * 1024L * 1024L;

    /// <summary>
    /// Default instance-wide ceiling in bytes for rolling database backups (2 GiB).
    /// </summary>
    public const long DefaultMaxDatabaseBackupStorageBytes = 2L * 1024L * 1024L * 1024L;

    /// <summary>
    /// Minimum allowed instance-wide ceiling in bytes for rolling database backups (64 MiB).
    /// </summary>
    public const long MinMaxDatabaseBackupStorageBytes = 64L * 1024L * 1024L;

    /// <summary>
    /// Gets or sets the optional global ClearScript V8 RAM cap across all workspaces in bytes; <see langword="null"/> derives the cap from <see cref="MaxGlobalClearScriptRamPercent"/>.
    /// </summary>
    public long? MaxGlobalClearScriptRamBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional instance-wide ceiling in bytes for total uploaded media storage across all workspaces; <see langword="null"/> defaults to 5 GiB.
    /// </summary>
    public long? MaxGlobalMediaStorageBytes { get; set; } = DefaultMaxGlobalMediaStorageBytes;

    /// <summary>
    /// Gets or sets the global ClearScript V8 RAM cap expressed as a percentage (1 to 90%) of total available host memory when <see cref="MaxGlobalClearScriptRamBytes"/> is unset.
    /// </summary>
    public int MaxGlobalClearScriptRamPercent { get; set; } = 25;

    /// <summary>
    /// Gets or sets the host process memory load high-watermark percentage (50 to 95%) that triggers proactive ClearScript V8 isolate shedding.
    /// </summary>
    public int ClearScriptMemoryPressureHighWatermarkPercent { get; set; } = 85;

    /// <summary>
    /// Gets or sets the instance-wide default UI color theme mode for panel users without an explicit preference.
    /// </summary>
    public UiThemeMode DefaultTheme { get; set; } = UiThemeMode.SystemDefault;

    /// <summary>
    /// Gets or sets the instance-wide default BCP-47 UI culture code for pre-workspace and fallback localization.
    /// </summary>
    public string DefaultUiCulture { get; set; } = "en-US";

    /// <summary>
    /// Gets or sets the optional instance-wide operator broadcast banner message displayed across panel layouts.
    /// </summary>
    public string? BroadcastMessage { get; set; }

    /// <summary>
    /// Gets or sets the severity level of <see cref="BroadcastMessage"/>.
    /// </summary>
    public InstanceBroadcastSeverity BroadcastSeverity { get; set; } = InstanceBroadcastSeverity.Info;

    /// <summary>
    /// Gets or sets the optional UTC timestamp after which <see cref="BroadcastMessage"/> automatically expires.
    /// </summary>
    public DateTimeOffset? BroadcastExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 fingerprint of the active unsigned plugin set whose warning banner was acknowledged by a root operator.
    /// </summary>
    public string? DismissedUnsignedPluginFingerprint { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 fingerprint of the Windows DPAPI-protected Data Protection root key whose <c>.sarootkey</c> backup was exported.
    /// </summary>
    public string? DpapiRootKeyBackupFingerprint { get; set; }

    /// <summary>
    /// Default interval in minutes between background application update checks (6 hours).
    /// </summary>
    public const int DefaultAppUpdateScanIntervalMinutes = 360;

    /// <summary>
    /// Minimum allowed interval in minutes between background application update checks.
    /// </summary>
    public const int MinAppUpdateScanIntervalMinutes = 15;

    /// <summary>
    /// Maximum allowed interval in minutes between background application update checks (7 days).
    /// </summary>
    public const int MaxAppUpdateScanIntervalMinutes = 10080;

    /// <summary>
    /// Gets or sets a value indicating whether periodic background plugin repository update scanning is enabled.
    /// </summary>
    public bool PluginUpdateAutoScanEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the interval in minutes between background plugin repository update scans.
    /// </summary>
    public int PluginUpdateScanIntervalMinutes { get; set; } = 360;

    /// <summary>
    /// Gets or sets a value indicating whether periodic background application update checking is enabled.
    /// </summary>
    public bool AppUpdateAutoScanEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the interval in minutes between background application update checks (15 to 10080).
    /// </summary>
    public int AppUpdateScanIntervalMinutes { get; set; } = DefaultAppUpdateScanIntervalMinutes;

    /// <summary>
    /// Gets or sets the optional externally reachable base URL used for platform webhook callbacks.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "PublicWebhookBaseUrl is configured and persisted as a raw nullable base URL string before transport endpoint composition.")]
    public string? PublicWebhookBaseUrl { get; set; }

    /// <summary>
    /// Gets or sets the workspace count threshold guiding platform-managed shard scaling decisions.
    /// </summary>
    public int PlatformShardingWorkspaceThreshold { get; set; } = 2;

    /// <summary>
    /// Gets or sets the transport selection mode for Twitch EventSub (<c>Auto</c>, <c>WebSocket</c>, <c>Webhook</c>, <c>ConduitWebSocket</c>, or <c>ConduitWebhook</c>).
    /// </summary>
    public string TwitchEventSubTransportMode { get; set; } = "Auto";

    /// <summary>
    /// Gets or sets the maximum number of backup jobs allowed to execute concurrently across the instance (1 to 16).
    /// </summary>
    public int MaxConcurrentGlobalBackups { get; set; } = 2;

    /// <summary>
    /// Gets or sets the maximum number of queued backup jobs permitted across the instance (1 to 128).
    /// </summary>
    public int MaxQueuedGlobalBackups { get; set; } = 16;

    /// <summary>
    /// Gets or sets the instance-wide ceiling in bytes for total stored backup archive jobs (minimum 512 MiB).
    /// </summary>
    public long MaxGlobalBackupStorageBytes { get; set; } = DefaultMaxGlobalBackupStorageBytes;

    /// <summary>
    /// Gets or sets the execution timeout in minutes before an in-flight workspace backup job is marked failed (1 to 120).
    /// </summary>
    public int WorkspaceBackupJobTimeoutMinutes { get; set; } = 15;

    /// <summary>
    /// Gets or sets the instance-wide ceiling in bytes for rolling database backup storage (minimum 64 MiB).
    /// </summary>
    public long MaxDatabaseBackupStorageBytes { get; set; } = DefaultMaxDatabaseBackupStorageBytes;

    /// <summary>
    /// Gets or sets the number of days to retain workspace audit log entries before pruning (7 to 3650).
    /// </summary>
    public int AuditLogRetentionDays { get; set; } = 90;

    /// <summary>
    /// Gets or sets the number of consecutive failed authentication attempts required to lock a panel account (3 to 20).
    /// </summary>
    public int AccountLockoutThreshold { get; set; } = 5;

    /// <summary>
    /// Gets or sets the initial lockout duration in seconds applied when the failure threshold is reached (10 to 3600).
    /// </summary>
    public int AccountLockoutBaseSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the maximum capped lockout duration in seconds for repeated lockouts (60 to 86400, and at least <see cref="AccountLockoutBaseSeconds"/>).
    /// </summary>
    public int AccountLockoutMaxSeconds { get; set; } = 3600;

    /// <summary>
    /// Gets or sets the sliding failure window in minutes after which prior failed authentication attempts decay (15 to 10080).
    /// </summary>
    public int AccountLockoutFailureWindowMinutes { get; set; } = 1440;

    /// <summary>
    /// Gets or sets the UTC timestamp when settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
