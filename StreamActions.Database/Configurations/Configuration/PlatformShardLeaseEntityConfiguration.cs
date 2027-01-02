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
using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Database.Configurations.Configuration;

/// <summary>
/// Entity Framework Core configuration for <see cref="PlatformShardLeaseEntity"/>.
/// </summary>
internal sealed class PlatformShardLeaseEntityConfiguration : IEntityTypeConfiguration<PlatformShardLeaseEntity>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PlatformShardLeaseEntity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.ToTable("platform_shard_leases");
        _ = builder.HasKey(static x => new { x.PlatformId, x.ScopeKey, x.ShardIndex });
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.ScopeKey).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.ExternalCoordinatorId).HasMaxLength(128);
        _ = builder.Property(static x => x.OwnerInstanceId).HasMaxLength(128);
        _ = builder.Property(static x => x.TransportKind).HasConversion<int>();
        _ = builder.Property(static x => x.ShardStatus).HasMaxLength(64);
        _ = builder.Property(static x => x.PendingOwnerInstanceId).HasMaxLength(128);

        _ = builder.HasIndex(static x => x.OwnerInstanceId);
    }
}
