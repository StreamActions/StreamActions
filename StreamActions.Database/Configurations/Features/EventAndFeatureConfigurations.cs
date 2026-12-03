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
/// Entity Framework Core configuration for <see cref="ProcessedPlatformEvent"/>.
/// </summary>
internal sealed class ProcessedPlatformEventConfiguration : IEntityTypeConfiguration<ProcessedPlatformEvent>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ProcessedPlatformEvent> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.MessageId).HasMaxLength(256).IsRequired();
        _ = builder.Property(static x => x.EventType).HasMaxLength(128).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.PlatformId, x.MessageId }).IsUnique();
        _ = builder.HasIndex(static x => x.ExpiresAtUtc);
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceCommandGroup"/>.
/// </summary>
internal sealed class WorkspaceCommandGroupConfiguration : IEntityTypeConfiguration<WorkspaceCommandGroup>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceCommandGroup> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Name).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Description).HasMaxLength(512);
        _ = builder.Property(static x => x.DefaultPermissionKey).HasMaxLength(256);
        _ = builder.Property(static x => x.GameRestriction).HasMaxLength(256);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Name }).IsUnique();
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceKeyword"/>.
/// </summary>
internal sealed class WorkspaceKeywordConfiguration : IEntityTypeConfiguration<WorkspaceKeyword>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceKeyword> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Name).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Pattern).HasMaxLength(1024).IsRequired();
        _ = builder.Property(static x => x.GameRestriction).HasMaxLength(256);
        _ = builder.Property(static x => x.RequiredPermissionKey).HasMaxLength(256);
        _ = builder.Property(static x => x.RoutineJson).IsRequired();

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.Name }).IsUnique();
    }
}

/// <summary>
/// Entity Framework Core configuration for <see cref="WorkspaceEventSettings"/>.
/// </summary>
internal sealed class WorkspaceEventSettingsConfiguration : IEntityTypeConfiguration<WorkspaceEventSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceEventSettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.WorkspaceId);
        _ = builder.Property(static x => x.PreAirReviewCategoriesJson).IsRequired();
        _ = builder.Property(static x => x.AutoShoutoutMessageTemplate).HasMaxLength(1024);
        _ = builder.Property(static x => x.LurkMessageTemplate).HasMaxLength(1024);
        _ = builder.Property(static x => x.UnlurkMessageTemplate).HasMaxLength(1024);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
