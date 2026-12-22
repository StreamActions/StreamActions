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
/// Entity Framework Core configuration for <see cref="WorkspaceOverlayCupState"/>.
/// </summary>
internal sealed class WorkspaceOverlayCupStateConfiguration : IEntityTypeConfiguration<WorkspaceOverlayCupState>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceOverlayCupState> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.WorkspaceId).IsRequired();
        _ = builder.Property(static x => x.CupSlug).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.OverlayId);
        _ = builder.Property(static x => x.ComponentId);
        _ = builder.Property(static x => x.MaxActiveBodies).IsRequired();
        _ = builder.Property(static x => x.MaxTokensPerDrop).IsRequired();
        _ = builder.Property(static x => x.OverflowBehavior).HasConversion<int>().IsRequired();
        _ = builder.Property(static x => x.ContainerPreset).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.BackgroundAssetId);
        _ = builder.Property(static x => x.ForegroundAssetId);
        _ = builder.Property(static x => x.TokensJson).IsRequired();
        _ = builder.Property(static x => x.UpdatedAtUtc).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.CupSlug }).IsUnique();
    }
}
