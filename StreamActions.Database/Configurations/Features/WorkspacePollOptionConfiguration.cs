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
/// Entity Framework Core configuration for <see cref="WorkspacePollOption"/>.
/// Cascade-deletes via <see cref="WorkspacePoll"/> without a direct <c>Workspace</c> cascade FK
/// to prevent multiple cascade paths on SQL Server.
/// </summary>
internal sealed class WorkspacePollOptionConfiguration : IEntityTypeConfiguration<WorkspacePollOption>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspacePollOption> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Label).HasMaxLength(160).IsRequired();
        _ = builder.Property(static x => x.NormalizedLabel).HasMaxLength(160).IsRequired();

        _ = builder.HasIndex(static x => new { x.PollId, x.OptionNumber }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PollId });
    }
}
