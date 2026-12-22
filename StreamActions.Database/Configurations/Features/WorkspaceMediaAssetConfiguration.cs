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
/// Entity Framework Core configuration for <see cref="WorkspaceMediaAsset"/>.
/// </summary>
internal sealed class WorkspaceMediaAssetConfiguration : IEntityTypeConfiguration<WorkspaceMediaAsset>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceMediaAsset> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.VfsPath).HasMaxLength(256).IsRequired();
        _ = builder.Property(static x => x.DisplayName).HasMaxLength(256).IsRequired();
        _ = builder.Property(static x => x.MimeType).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.SizeBytes).IsRequired();
        _ = builder.Property(static x => x.Sha256).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.Width);
        _ = builder.Property(static x => x.Height);
        _ = builder.Property(static x => x.DurationMs);
        _ = builder.Property(static x => x.CreatedAtUtc).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.VfsPath }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Sha256 });
    }
}
