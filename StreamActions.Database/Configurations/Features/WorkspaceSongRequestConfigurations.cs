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
/// Entity Framework Core configuration for <see cref="WorkspaceSongRequestSettings"/>.
/// </summary>
internal sealed class WorkspaceSongRequestSettingsConfiguration : IEntityTypeConfiguration<WorkspaceSongRequestSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceSongRequestSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);

        _ = builder.HasOne<Workspace>()
            .WithOne()
            .HasForeignKey<WorkspaceSongRequestSettings>(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => x.WorkspaceId).IsUnique();
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceSongQueueItem"/>.
/// </summary>
internal sealed class WorkspaceSongQueueItemConfiguration : IEntityTypeConfiguration<WorkspaceSongQueueItem>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceSongQueueItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.VideoId).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.Title).HasMaxLength(256).IsRequired();
        _ = builder.Property(static x => x.ChannelId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.ChannelTitle).HasMaxLength(160).IsRequired();
        _ = builder.Property(static x => x.RequesterPlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.RequesterPlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.RequesterDisplayName).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Status).HasConversion<int>();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Status, x.PriorityTier, x.Position });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.RequesterViewerProfileId, x.Status });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.RequesterPlatformId, x.RequesterPlatformUserId, x.Status });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceSongBackupItem"/>.
/// </summary>
internal sealed class WorkspaceSongBackupItemConfiguration : IEntityTypeConfiguration<WorkspaceSongBackupItem>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceSongBackupItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.VideoId).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.Title).HasMaxLength(256).IsRequired();
        _ = builder.Property(static x => x.ChannelId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.ChannelTitle).HasMaxLength(160).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.VideoId }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.SortOrder });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceSongBlocklistEntry"/>.
/// </summary>
internal sealed class WorkspaceSongBlocklistEntryConfiguration : IEntityTypeConfiguration<WorkspaceSongBlocklistEntry>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceSongBlocklistEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.EntryType).HasConversion<int>();
        _ = builder.Property(static x => x.TargetId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Reason).HasMaxLength(256);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.EntryType, x.TargetId }).IsUnique();
    }
}
