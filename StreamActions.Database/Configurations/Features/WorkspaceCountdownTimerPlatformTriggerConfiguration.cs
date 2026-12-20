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
/// Entity Framework Core configuration for <see cref="WorkspaceCountdownTimerPlatformTrigger"/>.
/// Cascade-deletes via <see cref="WorkspaceCountdownTimer"/> without a direct <c>Workspace</c> cascade FK
/// to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspaceCountdownTimerPlatformTriggerConfiguration
    : IEntityTypeConfiguration<WorkspaceCountdownTimerPlatformTrigger>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceCountdownTimerPlatformTrigger> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.ConfigJson).IsRequired();

        _ = builder.HasIndex(static x => new { x.TimerId, x.PlatformId }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.TimerId });
    }
}
