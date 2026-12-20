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
/// Entity Framework Core configuration for <see cref="WorkspaceCountdownTimer"/>.
/// </summary>
internal sealed class WorkspaceCountdownTimerConfiguration : IEntityTypeConfiguration<WorkspaceCountdownTimer>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceCountdownTimer> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Name).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.TimerSlug).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.DisplayTemplate).HasMaxLength(512).IsRequired();
        _ = builder.Property(static x => x.ZeroMode).HasConversion<int>();
        _ = builder.Property(static x => x.ZeroCustomText).HasMaxLength(512);
        _ = builder.Property(static x => x.RunStatus).HasConversion<int>();
        _ = builder.Property(static x => x.SessionState).HasConversion<int>();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasMany(static x => x.PlatformTriggers)
            .WithOne()
            .HasForeignKey(static x => x.TimerId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasMany(static x => x.HistoryEntries)
            .WithOne()
            .HasForeignKey(static x => x.TimerId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.TimerSlug }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.RunStatus });
        _ = builder.HasIndex(static x => new { x.RunStatus, x.SessionState });
    }
}
