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
using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Database.Configurations.Configuration;

/// <summary>
/// Entity Framework Core configuration for <see cref="PlatformConduitStateEntity"/>.
/// </summary>
internal sealed class PlatformConduitStateEntityConfiguration : IEntityTypeConfiguration<PlatformConduitStateEntity>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PlatformConduitStateEntity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.ToTable("platform_conduit_states");
        _ = builder.HasKey(static x => new { x.PlatformId, x.ScopeKey });
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.ScopeKey).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.ConduitId).HasMaxLength(128);
        _ = builder.Property(static x => x.PreferredTransportKind).HasConversion<int>();
        _ = builder.Property(static x => x.ProtectedWebhookSecret).HasMaxLength(1024);
    }
}
