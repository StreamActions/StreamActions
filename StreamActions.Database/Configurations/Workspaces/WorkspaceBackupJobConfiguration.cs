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
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Database.Configurations.Workspaces;

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceBackupJob"/>.
/// </summary>
internal sealed class WorkspaceBackupJobConfiguration : IEntityTypeConfiguration<WorkspaceBackupJob>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceBackupJob> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Scope);
        _ = builder.Property(static x => x.WorkspaceId);
        _ = builder.Property(static x => x.InitiatedByUserId);
        _ = builder.Property(static x => x.InitiatedByDisplayName).HasMaxLength(200);
        _ = builder.Property(static x => x.Status);
        _ = builder.Property(static x => x.ProgressPercent);
        _ = builder.Property(static x => x.StageKey).HasMaxLength(128);
        _ = builder.Property(static x => x.OptionsJson).IsRequired();
        _ = builder.Property(static x => x.FileName).HasMaxLength(260);
        _ = builder.Property(static x => x.BlobKey).HasMaxLength(512);
        _ = builder.Property(static x => x.SizeBytes);
        _ = builder.Property(static x => x.Sha256).HasMaxLength(64);
        _ = builder.Property(static x => x.ErrorMessage).HasMaxLength(2000);
        _ = builder.Property(static x => x.CreatedAtUtc);
        _ = builder.Property(static x => x.StartedAtUtc);
        _ = builder.Property(static x => x.CompletedAtUtc);
        _ = builder.Property(static x => x.ExpiresAtUtc);
        _ = builder.Property(static x => x.DeletedAtUtc);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasOne<PanelUser>()
            .WithMany()
            .HasForeignKey(static x => x.InitiatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        _ = builder.HasIndex(static x => new { x.Scope, x.WorkspaceId, x.Status });
        _ = builder.HasIndex(static x => new { x.Scope, x.WorkspaceId, x.CreatedAtUtc });
        _ = builder.HasIndex(static x => new { x.Status, x.ExpiresAtUtc });
    }
}
