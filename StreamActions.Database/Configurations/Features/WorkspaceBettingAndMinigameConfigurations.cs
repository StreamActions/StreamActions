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
/// Entity Framework Core configuration for <see cref="WorkspaceBettingPool"/>.
/// </summary>
internal sealed class WorkspaceBettingPoolConfiguration : IEntityTypeConfiguration<WorkspaceBettingPool>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceBettingPool> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Title).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.Slug).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.Status).HasConversion<int>();
        _ = builder.Property(static x => x.PayoutMode).HasConversion<int>();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasMany(static x => x.Options)
            .WithOne()
            .HasForeignKey(static x => x.PoolId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasMany(static x => x.Wagers)
            .WithOne()
            .HasForeignKey(static x => x.PoolId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Slug }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Status });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceBettingOption"/>.
/// Cascade-deletes via <see cref="WorkspaceBettingPool"/> while omitting any direct <see cref="Workspace"/>
/// cascade FK to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspaceBettingOptionConfiguration : IEntityTypeConfiguration<WorkspaceBettingOption>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceBettingOption> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Label).HasMaxLength(160).IsRequired();
        _ = builder.Property(static x => x.NormalizedLabel).HasMaxLength(160).IsRequired();
        _ = builder.Property(static x => x.FixedOddsMultiplier).HasPrecision(10, 4);

        _ = builder.HasIndex(static x => new { x.PoolId, x.OptionNumber }).IsUnique();
        _ = builder.HasIndex(static x => new { x.PoolId, x.NormalizedLabel });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceBettingWager"/>.
/// Cascade-deletes via <see cref="WorkspaceBettingPool"/> while using <see cref="DeleteBehavior.NoAction"/>
/// on <see cref="WorkspaceBettingOption"/> and omitting any direct <see cref="Workspace"/> cascade FK
/// to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspaceBettingWagerConfiguration : IEntityTypeConfiguration<WorkspaceBettingWager>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceBettingWager> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.DisplayName).HasMaxLength(128).IsRequired();

        _ = builder.HasOne<WorkspaceBettingOption>()
            .WithMany()
            .HasForeignKey(static x => x.OptionId)
            .OnDelete(DeleteBehavior.NoAction);

        _ = builder.HasIndex(static x => new { x.PoolId, x.ViewerProfileId }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.ViewerProfileId });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PlatformId, x.PlatformUserId });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceMinigameSettings"/>.
/// </summary>
internal sealed class WorkspaceMinigameSettingsConfiguration : IEntityTypeConfiguration<WorkspaceMinigameSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceMinigameSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.AdventurePayoutMultiplier).HasPrecision(10, 4);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => x.WorkspaceId).IsUnique();
    }
}

