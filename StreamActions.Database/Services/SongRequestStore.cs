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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.SongRequests;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="ISongRequestStore"/>.
/// </summary>
public sealed class SongRequestStore : ISongRequestStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Time provider used for default timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="SongRequestStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public SongRequestStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongRequestSettings?> GetSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongRequestSettings? entity = await db.WorkspaceSongRequestSettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneSettings(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongRequestSettings> GetSettingsOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceSongRequestSettings? existing = await this.GetSettingsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return existing ?? new WorkspaceSongRequestSettings
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongRequestSettings> UpsertSettingsAsync(
        WorkspaceSongRequestSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset updatedAt = settings.UpdatedAtUtc == default ? now : settings.UpdatedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongRequestSettings? existing = await db.WorkspaceSongRequestSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == settings.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceSongRequestSettings persisted;
            if (existing is null)
            {
                persisted = CloneSettings(settings);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                persisted.UpdatedAtUtc = updatedAt;
                _ = db.WorkspaceSongRequestSettings.Add(persisted);
            }
            else
            {
                CopySettingsValues(settings, existing, updatedAt);
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneSettings(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem?> GetQueueItemByIdAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongQueueItem? entity = await db.WorkspaceSongQueueItems
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == itemId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQueueItem(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem?> GetCurrentPlayingAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongQueueItem? entity = await db.WorkspaceSongQueueItems
                .Where(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Playing)
                .OrderBy(static x => x.Position)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQueueItem(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> ListQueuedItemsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceSongQueueItem> items = await db.WorkspaceSongQueueItems
                .Where(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued)
                .OrderByDescending(static x => x.PriorityTier)
                .ThenBy(static x => x.Position)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. items.Select(CloneQueueItem)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> GetRecentHistoryAsync(
        Guid workspaceId,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 100);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceSongQueueItem> items = await db.WorkspaceSongQueueItems
                .Where(x => x.WorkspaceId == workspaceId
                    && (x.Status == SongQueueItemStatus.Played || x.Status == SongQueueItemStatus.Skipped))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            // Order DateTimeOffset in memory for SQLite compatibility.
            return [.. items
                .OrderByDescending(static x => x.CompletedAtUtc ?? x.StartedAtUtc ?? x.RequestedAtUtc)
                .ThenByDescending(static x => x.Position)
                .Take(clampedLimit)
                .Select(CloneQueueItem)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> CountQueuedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceSongQueueItems
                .CountAsync(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<int> CountQueuedByViewerAsync(
        Guid workspaceId,
        Guid? viewerProfileId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUser = platformUserId.Trim().ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return viewerProfileId.HasValue
                ? await db.WorkspaceSongQueueItems
                    .CountAsync(
                        x => x.WorkspaceId == workspaceId
                            && x.Status == SongQueueItemStatus.Queued
                            && (x.RequesterViewerProfileId == viewerProfileId.Value
                                || (x.RequesterPlatformId == normalizedPlatform && x.RequesterPlatformUserId == normalizedUser)),
                        cancellationToken)
                    .ConfigureAwait(false)
                : await db.WorkspaceSongQueueItems
                    .CountAsync(
                        x => x.WorkspaceId == workspaceId
                            && x.Status == SongQueueItemStatus.Queued
                            && x.RequesterPlatformId == normalizedPlatform
                            && x.RequesterPlatformUserId == normalizedUser,
                        cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<WorkspaceSongQueueItem?> GetLastQueuedByViewerAsync(
        Guid workspaceId,
        Guid? viewerProfileId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUser = platformUserId.Trim().ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceSongQueueItem> query = viewerProfileId.HasValue
                ? db.WorkspaceSongQueueItems.Where(x =>
                    x.WorkspaceId == workspaceId
                    && x.Status == SongQueueItemStatus.Queued
                    && (x.RequesterViewerProfileId == viewerProfileId.Value
                        || (x.RequesterPlatformId == normalizedPlatform && x.RequesterPlatformUserId == normalizedUser)))
                : db.WorkspaceSongQueueItems.Where(x =>
                    x.WorkspaceId == workspaceId
                    && x.Status == SongQueueItemStatus.Queued
                    && x.RequesterPlatformId == normalizedPlatform
                    && x.RequesterPlatformUserId == normalizedUser);

            WorkspaceSongQueueItem? entity = await query
                .OrderByDescending(static x => x.Position)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQueueItem(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> GetNextQueuePositionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int? maxPosition = await db.WorkspaceSongQueueItems
                .Where(x => x.WorkspaceId == workspaceId)
                .MaxAsync(static x => (int?)x.Position, cancellationToken)
                .ConfigureAwait(false);

            return (maxPosition ?? 0) + 1;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem> AddQueueItemAsync(
        WorkspaceSongQueueItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        WorkspaceSongQueueItem toInsert = CloneQueueItem(item);
        if (toInsert.Id == Guid.Empty)
        {
            toInsert.Id = Guid.CreateVersion7();
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = db.WorkspaceSongQueueItems.Add(toInsert);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneQueueItem(toInsert);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem> UpdateQueueItemAsync(
        WorkspaceSongQueueItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongQueueItem existing = await db.WorkspaceSongQueueItems
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == item.WorkspaceId && x.Id == item.Id, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Queue item '{item.Id}' was not found.");

            existing.PriorityTier = item.PriorityTier;
            existing.Position = item.Position;
            existing.Status = item.Status;
            existing.PointsRefunded = item.PointsRefunded;
            existing.StartedAtUtc = item.StartedAtUtc;
            existing.CompletedAtUtc = item.CompletedAtUtc;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneQueueItem(existing);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceSongBackupItem> items = await db.WorkspaceSongBackupItems
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.SortOrder)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. items.OrderBy(static x => x.SortOrder).ThenBy(static x => x.AddedAtUtc).Select(CloneBackupItem)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongBackupItem> UpsertBackupItemAsync(
        WorkspaceSongBackupItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongBackupItem? existing = await db.WorkspaceSongBackupItems
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == item.WorkspaceId && x.VideoId == item.VideoId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceSongBackupItem persisted;
            if (existing is null)
            {
                persisted = CloneBackupItem(item);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                _ = db.WorkspaceSongBackupItems.Add(persisted);
            }
            else
            {
                existing.Title = item.Title;
                existing.ChannelId = item.ChannelId;
                existing.ChannelTitle = item.ChannelTitle;
                existing.DurationSeconds = item.DurationSeconds;
                existing.SortOrder = item.SortOrder;
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneBackupItem(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveBackupItemAsync(
        Guid workspaceId,
        Guid backupItemId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongBackupItem? existing = await db.WorkspaceSongBackupItems
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == backupItemId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            _ = db.WorkspaceSongBackupItems.Remove(existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceSongBlocklistEntry> entries = await db.WorkspaceSongBlocklistEntries
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entries.OrderByDescending(static x => x.CreatedAtUtc).Select(CloneBlocklistEntry)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<SongBlocklistEntryType?> GetMatchingBlockTypeAsync(
        Guid workspaceId,
        string videoId,
        string? channelId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool videoBlocked = await db.WorkspaceSongBlocklistEntries
                .AnyAsync(
                    x => x.WorkspaceId == workspaceId
                        && x.EntryType == SongBlocklistEntryType.VideoId
                        && x.TargetId == videoId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (videoBlocked)
            {
                return SongBlocklistEntryType.VideoId;
            }

            if (!string.IsNullOrWhiteSpace(channelId))
            {
                string trimmedChannel = channelId.Trim();
                bool channelBlocked = await db.WorkspaceSongBlocklistEntries
                    .AnyAsync(
                        x => x.WorkspaceId == workspaceId
                            && x.EntryType == SongBlocklistEntryType.ChannelId
                            && x.TargetId == trimmedChannel,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (channelBlocked)
                {
                    return SongBlocklistEntryType.ChannelId;
                }
            }

            return null;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongBlocklistEntry> UpsertBlocklistEntryAsync(
        WorkspaceSongBlocklistEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongBlocklistEntry? existing = await db.WorkspaceSongBlocklistEntries
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.WorkspaceId == entry.WorkspaceId
                        && x.EntryType == entry.EntryType
                        && x.TargetId == entry.TargetId,
                    cancellationToken)
                .ConfigureAwait(false);

            WorkspaceSongBlocklistEntry persisted;
            if (existing is null)
            {
                persisted = CloneBlocklistEntry(entry);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                _ = db.WorkspaceSongBlocklistEntries.Add(persisted);
            }
            else
            {
                existing.Reason = entry.Reason;
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneBlocklistEntry(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveBlocklistEntryAsync(
        Guid workspaceId,
        Guid entryId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceSongBlocklistEntry? existing = await db.WorkspaceSongBlocklistEntries
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == entryId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            _ = db.WorkspaceSongBlocklistEntries.Remove(existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <summary>
    /// Copies mutable fields from <paramref name="source"/> onto <paramref name="target"/>.
    /// </summary>
    private static void CopySettingsValues(
        WorkspaceSongRequestSettings source,
        WorkspaceSongRequestSettings target,
        DateTimeOffset updatedAt)
    {
        target.IsEnabled = source.IsEnabled;
        target.MaxDurationSeconds = source.MaxDurationSeconds;
        target.MinViewCount = source.MinViewCount;
        target.MinLikeToViewRatio = source.MinLikeToViewRatio;
        target.RequireEmbeddable = source.RequireEmbeddable;
        target.BlockLiveStreams = source.BlockLiveStreams;
        target.BlockAgeRestricted = source.BlockAgeRestricted;
        target.MaxQueueSize = source.MaxQueueSize;
        target.MaxRequestsPerViewer = source.MaxRequestsPerViewer;
        target.RequestCostPoints = source.RequestCostPoints;
        target.RefundOnWrongSong = source.RefundOnWrongSong;
        target.AllowPriorityPromotionForSubscribers = source.AllowPriorityPromotionForSubscribers;
        target.AllowPriorityPromotionForVips = source.AllowPriorityPromotionForVips;
        target.VoteSkipThreshold = source.VoteSkipThreshold;
        target.BackupPlaylistEnabled = source.BackupPlaylistEnabled;
        target.BackupPlaylistShuffle = source.BackupPlaylistShuffle;
        target.UpdatedAtUtc = updatedAt;
    }

    /// <summary>
    /// Creates a detached copy of <see cref="WorkspaceSongRequestSettings"/>.
    /// </summary>
    private static WorkspaceSongRequestSettings CloneSettings(WorkspaceSongRequestSettings source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            IsEnabled = source.IsEnabled,
            MaxDurationSeconds = source.MaxDurationSeconds,
            MinViewCount = source.MinViewCount,
            MinLikeToViewRatio = source.MinLikeToViewRatio,
            RequireEmbeddable = source.RequireEmbeddable,
            BlockLiveStreams = source.BlockLiveStreams,
            BlockAgeRestricted = source.BlockAgeRestricted,
            MaxQueueSize = source.MaxQueueSize,
            MaxRequestsPerViewer = source.MaxRequestsPerViewer,
            RequestCostPoints = source.RequestCostPoints,
            RefundOnWrongSong = source.RefundOnWrongSong,
            AllowPriorityPromotionForSubscribers = source.AllowPriorityPromotionForSubscribers,
            AllowPriorityPromotionForVips = source.AllowPriorityPromotionForVips,
            VoteSkipThreshold = source.VoteSkipThreshold,
            BackupPlaylistEnabled = source.BackupPlaylistEnabled,
            BackupPlaylistShuffle = source.BackupPlaylistShuffle,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

    /// <summary>
    /// Creates a detached copy of <see cref="WorkspaceSongQueueItem"/>.
    /// </summary>
    private static WorkspaceSongQueueItem CloneQueueItem(WorkspaceSongQueueItem source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            VideoId = source.VideoId,
            Title = source.Title,
            ChannelId = source.ChannelId,
            ChannelTitle = source.ChannelTitle,
            DurationSeconds = source.DurationSeconds,
            RequesterViewerProfileId = source.RequesterViewerProfileId,
            RequesterPlatformId = source.RequesterPlatformId,
            RequesterPlatformUserId = source.RequesterPlatformUserId,
            RequesterDisplayName = source.RequesterDisplayName,
            PriorityTier = source.PriorityTier,
            Position = source.Position,
            Status = source.Status,
            IsBackupPlaylistItem = source.IsBackupPlaylistItem,
            PointsPaid = source.PointsPaid,
            PointsRefunded = source.PointsRefunded,
            RequestedAtUtc = source.RequestedAtUtc,
            StartedAtUtc = source.StartedAtUtc,
            CompletedAtUtc = source.CompletedAtUtc,
        };

    /// <summary>
    /// Creates a detached copy of <see cref="WorkspaceSongBackupItem"/>.
    /// </summary>
    private static WorkspaceSongBackupItem CloneBackupItem(WorkspaceSongBackupItem source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            VideoId = source.VideoId,
            Title = source.Title,
            ChannelId = source.ChannelId,
            ChannelTitle = source.ChannelTitle,
            DurationSeconds = source.DurationSeconds,
            SortOrder = source.SortOrder,
            AddedAtUtc = source.AddedAtUtc,
        };

    /// <summary>
    /// Creates a detached copy of <see cref="WorkspaceSongBlocklistEntry"/>.
    /// </summary>
    private static WorkspaceSongBlocklistEntry CloneBlocklistEntry(WorkspaceSongBlocklistEntry source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            EntryType = source.EntryType,
            TargetId = source.TargetId,
            Reason = source.Reason,
            CreatedAtUtc = source.CreatedAtUtc,
        };
}
