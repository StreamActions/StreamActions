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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Database.Configurations.Features;

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceModerationSettings"/>.
/// </summary>
internal sealed class WorkspaceModerationSettingsConfiguration : IEntityTypeConfiguration<WorkspaceModerationSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceModerationSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.WorkspaceId);
        _ = builder.Property(static x => x.LinkFilterMode).HasConversion<int>();
        _ = builder.Property(static x => x.AllowedDomainsJson).IsRequired();
        _ = builder.Property(static x => x.LockdownReason).HasMaxLength(500);
        _ = builder.Property(static x => x.CategoryPoliciesJson).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithOne()
            .HasForeignKey<WorkspaceModerationSettings>(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="ModerationFilterRule"/>.
/// </summary>
internal sealed class ModerationFilterRuleConfiguration : IEntityTypeConfiguration<ModerationFilterRule>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ModerationFilterRule> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Name).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.Pattern).HasMaxLength(2000).IsRequired();
        _ = builder.Property(static x => x.RequiredGamePattern).HasMaxLength(500);
        _ = builder.Property(static x => x.RequiredTitlePattern).HasMaxLength(500);
        _ = builder.Property(static x => x.ExemptGamePattern).HasMaxLength(500);
        _ = builder.Property(static x => x.ExemptTitlePattern).HasMaxLength(500);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Priority });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="UserModerationRecord"/>.
/// </summary>
internal sealed class UserModerationRecordConfiguration : IEntityTypeConfiguration<UserModerationRecord>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UserModerationRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Username).HasMaxLength(128).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PlatformId, x.PlatformUserId, x.FilterCategory }).IsUnique();
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="ModerationPermit"/>.
/// </summary>
internal sealed class ModerationPermitConfiguration : IEntityTypeConfiguration<ModerationPermit>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ModerationPermit> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Username).HasMaxLength(128);
        _ = builder.Property(static x => x.GrantedByUserId).HasMaxLength(128);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PlatformId, x.PlatformUserId, x.FilterCategory });
        _ = builder.HasIndex(static x => x.ExpiresAtUtc);
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="BlocklistSubscription"/>.
/// </summary>
internal sealed class BlocklistSubscriptionConfiguration : IEntityTypeConfiguration<BlocklistSubscription>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BlocklistSubscription> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Name).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.SourceUrl).HasMaxLength(2048).IsRequired();
        _ = builder.Property(static x => x.ETag).HasMaxLength(256);
        _ = builder.Property(static x => x.LastError).HasMaxLength(1000);
        _ = builder.Property(static x => x.CachedEntriesJson).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.IsEnabled });
    }
}
