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
/// Entity Framework Core configuration for <see cref="WorkspaceAnnouncementQueueItem"/>.
/// </summary>
internal sealed class WorkspaceAnnouncementQueueItemConfiguration : IEntityTypeConfiguration<WorkspaceAnnouncementQueueItem>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceAnnouncementQueueItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _ = builder.HasKey(static x => x.Id);
        _ = builder.Property(static x => x.ChannelName).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.PlatformId).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.PlatformChannelId).HasMaxLength(128).IsRequired();
        _ = builder.Property(static x => x.IndependentChatChannelId).HasMaxLength(128);
        _ = builder.Property(static x => x.EventCategory).HasMaxLength(64).IsRequired();
        _ = builder.Property(static x => x.SourcePluginId).HasMaxLength(128);
        _ = builder.Property(static x => x.ActorUserId).HasMaxLength(128);
        _ = builder.Property(static x => x.ActorDisplayName).HasMaxLength(256);
        _ = builder.Property(static x => x.ViewerMessageText).HasMaxLength(2048);
        _ = builder.Property(static x => x.SummaryText).HasMaxLength(2048);
        _ = builder.Property(static x => x.OverlayPayloadJson).IsRequired();
        _ = builder.Property(static x => x.ModerationMatchedRuleId).HasMaxLength(256);
        _ = builder.Property(static x => x.ModerationFilterCategory).HasMaxLength(128);
        _ = builder.Property(static x => x.ModerationReason).HasMaxLength(512);
        _ = builder.Property(static x => x.NormalizedMatchedText).HasMaxLength(1024);
        _ = builder.Property(static x => x.RedactedMessageOverride).HasMaxLength(2048);

        _ = builder.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(static x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = builder.HasIndex(static x => new { x.WorkspaceId, x.ChannelName, x.Status, x.SortOrder });
    }
}
