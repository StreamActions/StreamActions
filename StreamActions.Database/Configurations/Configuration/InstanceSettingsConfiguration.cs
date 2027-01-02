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
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Database.Configurations.Configuration;

/// <summary>
/// Entity Framework Core configuration for <see cref="InstanceSettings"/>.
/// </summary>
internal sealed class InstanceSettingsConfiguration : IEntityTypeConfiguration<InstanceSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<InstanceSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.InstanceName).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.TotpIssuerName).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.InstanceOAuthAppPolicy).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.InstanceBotAccountPolicy).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformOAuthAppPoliciesJson).HasMaxLength(4096);
        _ = builder.Property(static x => x.DefaultTheme);
        _ = builder.Property(static x => x.DefaultUiCulture).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.RequireVerifierTokenExpiry);
        _ = builder.Property(static x => x.MaxVerifierTokenLifetimeDays);
        _ = builder.Property(static x => x.BroadcastMessage).HasMaxLength(2000);
        _ = builder.Property(static x => x.BroadcastSeverity);
        _ = builder.Property(static x => x.BroadcastExpiresAtUtc);
        _ = builder.Property(static x => x.DismissedUnsignedPluginFingerprint).HasMaxLength(128);
        _ = builder.Property(static x => x.DpapiRootKeyBackupFingerprint).HasMaxLength(128);
        _ = builder.Property(static x => x.PluginUpdateAutoScanEnabled);
        _ = builder.Property(static x => x.PluginUpdateScanIntervalMinutes);
        _ = builder.Property(static x => x.AppUpdateAutoScanEnabled);
        _ = builder.Property(static x => x.AppUpdateScanIntervalMinutes);
        _ = builder.Property(static x => x.PublicWebhookBaseUrl).HasMaxLength(512);
        _ = builder.Property(static x => x.PlatformShardingWorkspaceThreshold);
        _ = builder.Property(static x => x.TwitchEventSubTransportMode).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.MaxConcurrentGlobalBackups);
        _ = builder.Property(static x => x.MaxQueuedGlobalBackups);
        _ = builder.Property(static x => x.MaxGlobalBackupStorageBytes);
        _ = builder.Property(static x => x.WorkspaceBackupJobTimeoutMinutes);
        _ = builder.Property(static x => x.MaxDatabaseBackupStorageBytes);
        _ = builder.Property(static x => x.AuditLogRetentionDays);
        _ = builder.Property(static x => x.AccountLockoutThreshold);
        _ = builder.Property(static x => x.AccountLockoutBaseSeconds);
        _ = builder.Property(static x => x.AccountLockoutMaxSeconds);
        _ = builder.Property(static x => x.AccountLockoutFailureWindowMinutes);
    }
}
