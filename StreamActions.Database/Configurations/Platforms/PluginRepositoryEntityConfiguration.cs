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
/// Entity Framework Core configuration for <see cref="PluginRepositoryEntity"/>.
/// </summary>
internal sealed class PluginRepositoryEntityConfiguration : IEntityTypeConfiguration<PluginRepositoryEntity>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PluginRepositoryEntity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.ToTable("plugin_repositories");
        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.RepositoryId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.Name).HasMaxLength(256).IsRequired();
        _ = builder.Property(static x => x.IndexUrl).HasMaxLength(2048).IsRequired();
        _ = builder.Property(static x => x.LastETag).HasMaxLength(256);
        _ = builder.Property(static x => x.LastError).HasMaxLength(1024);

        _ = builder.HasIndex(static x => x.RepositoryId).IsUnique();
    }
}
