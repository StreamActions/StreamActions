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
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Database.Configurations.Features;

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceLoyaltyRedemption"/>.
/// </summary>
internal sealed class WorkspaceLoyaltyRedemptionConfiguration : IEntityTypeConfiguration<WorkspaceLoyaltyRedemption>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceLoyaltyRedemption> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.ItemSlug).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.ItemTitle).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.RedeemerLogin).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.RedeemerDisplayName).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.UserInput).HasMaxLength(500);
        _ = builder.Property(static x => x.Status).HasConversion<int>();
        _ = builder.Property(static x => x.CancellationReason).HasMaxLength(500);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasOne<PanelUser>()
            .WithMany()
            .HasForeignKey(static x => x.ModeratedByPanelUserId)
            .OnDelete(DeleteBehavior.SetNull);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.RedeemedAtUtc });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.StoreItemId, x.StreamSessionId, x.Status });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PlatformId, x.PlatformUserId });
    }
}
