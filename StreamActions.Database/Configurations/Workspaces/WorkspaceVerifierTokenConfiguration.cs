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
/// Entity Framework Core configuration for <see cref="WorkspaceVerifierToken"/>.
/// </summary>
internal sealed class WorkspaceVerifierTokenConfiguration : IEntityTypeConfiguration<WorkspaceVerifierToken>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceVerifierToken> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.ScopeLevel);
        _ = builder.Property(static x => x.WorkspaceId);
        _ = builder.Property(static x => x.CreatedByUserId);
        _ = builder.Property(static x => x.Name).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.TokenHashSha256).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.ScopesJson).IsRequired();
        _ = builder.Property(static x => x.OverlayId);
        _ = builder.Property(static x => x.LastUsedAtUtc);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasOne<PanelUser>()
            .WithMany()
            .HasForeignKey(static x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        _ = builder.HasIndex(static x => x.TokenHashSha256).IsUnique();
        _ = builder.HasIndex(static x => new { x.ScopeLevel, x.WorkspaceId });
        _ = builder.HasIndex(static x => x.WorkspaceId);
        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.OverlayId });
    }
}
