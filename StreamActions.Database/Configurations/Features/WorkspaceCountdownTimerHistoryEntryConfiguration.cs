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

namespace StreamActions.Database.Configurations.Features;

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceCountdownTimerHistoryEntry"/>.
/// Cascade-deletes via <see cref="WorkspaceCountdownTimer"/> without a direct <c>Workspace</c> cascade FK
/// to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspaceCountdownTimerHistoryEntryConfiguration
    : IEntityTypeConfiguration<WorkspaceCountdownTimerHistoryEntry>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceCountdownTimerHistoryEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Origin).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.ExternalAppName).HasMaxLength(128);
        _ = builder.Property(static x => x.ViewerName).HasMaxLength(128);
        _ = builder.Property(static x => x.EventType).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.EventDescription).HasMaxLength(512).IsRequired();
        _ = builder.Property(static x => x.RawAmount).HasPrecision(18, 4);
        _ = builder.Property(static x => x.RawCurrency).HasMaxLength(16);

        _ = builder.HasIndex(static x => new { x.TimerId, x.TimestampUtc });
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.TimerId, x.TimestampUtc });
    }
}
