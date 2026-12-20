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
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Database.Configurations.Workspaces;

/// <summary>
/// Entity Framework Core configuration for <see cref="Workspace"/>.
/// </summary>
internal sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Workspace> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.Name).HasMaxLength(200).IsRequired();
        _ = builder.Property(static x => x.Slug).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.PrimaryPlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.AllowAnonymousPublicPages);
        _ = builder.Property(static x => x.AllowViewerLogin);
        _ = builder.Property(static x => x.RequireVerifierTokenExpiry);
        _ = builder.Property(static x => x.MaxVerifierTokenLifetimeDays);
        _ = builder.Property(static x => x.BotCulture).HasMaxLength(32).IsRequired();
        _ = builder.Property(static x => x.TimeZoneId).HasMaxLength(64).IsRequired();

        _ = builder.HasOne<PanelUser>()
            .WithMany()
            .HasForeignKey(static x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict);

        _ = builder.HasIndex(static x => x.OwnerUserId);
        _ = builder.HasIndex(static x => x.Slug).IsUnique();
    }
}
