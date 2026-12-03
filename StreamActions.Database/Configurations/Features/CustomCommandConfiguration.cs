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
/// Entity Framework Core configuration for <see cref="CustomCommand"/>.
/// </summary>
internal sealed class CustomCommandConfiguration : IEntityTypeConfiguration<CustomCommand>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<CustomCommand> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Trigger).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.AliasesJson).IsRequired();
        _ = builder.Property(static x => x.BoundCounterName).HasMaxLength(128);
        _ = builder.Property(static x => x.BoundCounterScopeMode).HasConversion<int?>();
        _ = builder.Property(static x => x.RoutineJson).IsRequired();

        _ = builder.ComplexProperty(static x => x.Metadata, static b =>
        {
            _ = b.ToJson();
            _ = b.Property(static m => m.ExtraSettings)
                .HasConversion(JsonValueConverters.StringDictionaryConverter, JsonValueConverters.StringDictionaryComparer);
        });

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasOne<WorkspaceCommandGroup>()
            .WithMany()
            .HasForeignKey(static x => x.CommandGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Trigger }).IsUnique();
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.CommandGroupId });
    }
}
