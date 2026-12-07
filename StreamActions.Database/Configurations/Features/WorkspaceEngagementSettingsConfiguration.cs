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
/// Entity Framework Core configuration for <see cref="WorkspaceEngagementSettings"/>.
/// </summary>
internal sealed class WorkspaceEngagementSettingsConfiguration : IEntityTypeConfiguration<WorkspaceEngagementSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceEngagementSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);

        _ = builder.HasOne<Workspace>()
            .WithOne()
            .HasForeignKey<WorkspaceEngagementSettings>(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => x.WorkspaceId).IsUnique();
    }
}
