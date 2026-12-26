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
using StreamActions.Core.Entities.Platforms;

namespace StreamActions.Database.Configurations.Platforms;

/// <summary>
/// Entity Framework Core configuration for <see cref="PluginTrustedKeyEntity"/>.
/// </summary>
internal sealed class PluginTrustedKeyEntityConfiguration : IEntityTypeConfiguration<PluginTrustedKeyEntity>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PluginTrustedKeyEntity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.ToTable("plugin_trusted_keys");
        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.KeyId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.PublisherId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Algorithm).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PublicKeyPem).IsRequired();
        _ = builder.Property(static x => x.Notes).HasMaxLength(512);

        _ = builder.HasIndex(static x => x.KeyId).IsUnique();
    }
}
