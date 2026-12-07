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
/// Entity Framework Core configuration for <see cref="WorkspaceRaffle"/>.
/// </summary>
internal sealed class WorkspaceRaffleConfiguration : IEntityTypeConfiguration<WorkspaceRaffle>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRaffle> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Title).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.Slug).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.Status).HasConversion<int>();
        _ = builder.Property(static x => x.Keyword).HasMaxLength(64);
        _ = builder.Property(static x => x.EligibilityRulesJson).IsRequired();
        _ = builder.Property(static x => x.WeightStackingMode).HasConversion<int>();
        _ = builder.Property(static x => x.WeightRulesJson).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasMany(static x => x.Entries)
            .WithOne()
            .HasForeignKey(static x => x.RaffleId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasMany(static x => x.Winners)
            .WithOne()
            .HasForeignKey(static x => x.RaffleId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Slug }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Status });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceRaffleEntry"/>.
/// Cascade-deletes via <see cref="WorkspaceRaffle"/> while omitting any direct <see cref="Workspace"/>
/// cascade FK to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspaceRaffleEntryConfiguration : IEntityTypeConfiguration<WorkspaceRaffleEntry>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRaffleEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.DisplayName).HasMaxLength(128).IsRequired();

        _ = builder.HasIndex(static x => new { x.RaffleId, x.ViewerProfileId }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.ViewerProfileId });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PlatformId, x.PlatformUserId });
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceRaffleWinner"/>.
/// Cascade-deletes via <see cref="WorkspaceRaffle"/> while omitting any direct <see cref="Workspace"/>
/// cascade FK to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspaceRaffleWinnerConfiguration : IEntityTypeConfiguration<WorkspaceRaffleWinner>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRaffleWinner> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.DisplayName).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.ClaimedPlatformId).HasMaxLength(64);
        _ = builder.Property(static x => x.ClaimedMessage).HasMaxLength(500);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.ViewerProfileId, x.DrawnAtUtc });
    }
}

