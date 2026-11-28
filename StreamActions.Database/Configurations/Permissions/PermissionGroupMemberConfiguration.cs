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
using StreamActions.Core.Entities.Permissions;

namespace StreamActions.Database.Configurations.Permissions;

/// <summary>
/// Entity Framework Core configuration for <see cref="PermissionGroupMember"/>.
/// </summary>
internal sealed class PermissionGroupMemberConfiguration : IEntityTypeConfiguration<PermissionGroupMember>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PermissionGroupMember> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformUserId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.LastKnownUsername).HasMaxLength(128);

        _ = builder.HasOne<PermissionGroup>()
            .WithMany()
            .HasForeignKey(static x => x.GroupId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.GroupId, x.PlatformId, x.PlatformUserId }).IsUnique();
    }
}
