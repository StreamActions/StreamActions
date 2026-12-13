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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Default implementation of <see cref="ISongRequestService"/> coordinating YouTube metadata validation,
/// guardrails, blocklists, VIP/Subscriber priority ordering, loyalty point spend/refund, vote-skip deduplication,
/// backup playlist playback fallback, and live <see cref="IEventBus"/> updates.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SongRequestService"/> class.
/// </para>
/// </remarks>
/// <param name="store">The song request persistence store.</param>
/// <param name="metadataResolver">Optional YouTube metadata resolver.</param>
/// <param name="identityService">Optional canonical viewer identity service.</param>
/// <param name="profileStore">Optional viewer profile store for canonical profile lookup and atomic point spend/refund.</param>
/// <param name="eventBus">Optional event bus for publishing <see cref="SongQueueUpdatedEvent"/>.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class SongRequestService(
    ISongRequestStore? store = null,
    IYouTubeVideoMetadataResolver? metadataResolver = null,
    IViewerIdentityService? identityService = null,
    IViewerProfileStore? profileStore = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : ISongRequestService
{
    /// <summary>
    /// Priority tier assigned to VIP requesters when VIP priority promotion is enabled.
    /// </summary>
    public const int VipPriorityTier = 2;

    /// <summary>
    /// Priority tier assigned to Subscriber requesters when subscriber priority promotion is enabled.
    /// </summary>
    public const int SubscriberPriorityTier = 1;

    /// <summary>
    /// Optional song request persistence store.
    /// </summary>
    private readonly ISongRequestStore? _store = store;

    /// <summary>
    /// Optional YouTube metadata resolver.
    /// </summary>
    private readonly IYouTubeVideoMetadataResolver? _metadataResolver = metadataResolver;

    /// <summary>
    /// Optional canonical viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional viewer loyalty profile store.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional event bus.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-workspace semaphores serializing queue, skip-vote, and backup-cursor mutations.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <summary>
    /// Per-playing-item sets of canonical voter keys that have voted to skip.
    /// </summary>
    private readonly Dictionary<Guid, HashSet<string>> _skipVotes = [];

    /// <summary>
    /// Sequential backup playlist cursor index per workspace.
    /// </summary>
    private readonly Dictionary<Guid, int> _backupCursors = [];

    /// <summary>
    /// Last backup video identifier played per workspace to prevent consecutive shuffle repeats.
    /// </summary>
    private readonly Dictionary<Guid, string> _lastBackupVideoIds = [];

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<SongRequestResult> RequestSongAsync(
        SongRequestSubmission request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(request));
        }

        ISongRequestStore store = this.RequireStore();
        string normalizedPlatform = NormalizeIdentifier(request.PlatformId, "unknown");
        string normalizedUserId = NormalizeIdentifier(request.PlatformUserId, "unknown");
        string displayName = Truncate(
            string.IsNullOrWhiteSpace(request.DisplayName) ? normalizedUserId : request.DisplayName.Trim(),
            128);

        if (string.IsNullOrWhiteSpace(request.Input))
        {
            return new SongRequestResult(false, FailureReason: "empty_input");
        }

        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(request.WorkspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceSongRequestSettings settings = await store
                .GetSettingsOrDefaultAsync(request.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (!settings.IsEnabled && !request.BypassGuardrails)
            {
                return new SongRequestResult(false, FailureReason: "song_requests_disabled");
            }

            Guid? canonicalProfileId = request.ViewerProfileId
                ?? await this.ResolveCanonicalProfileIdAsync(
                    request.WorkspaceId,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false);

            if (!request.BypassGuardrails)
            {
                if (settings.MaxQueueSize > 0)
                {
                    int currentQueueCount = await store.CountQueuedAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
                    if (currentQueueCount >= settings.MaxQueueSize)
                    {
                        return new SongRequestResult(false, FailureReason: "queue_full");
                    }
                }

                if (settings.MaxRequestsPerViewer > 0)
                {
                    int viewerCount = await store
                        .CountQueuedByViewerAsync(
                            request.WorkspaceId,
                            canonicalProfileId,
                            normalizedPlatform,
                            normalizedUserId,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (viewerCount >= settings.MaxRequestsPerViewer)
                    {
                        return new SongRequestResult(false, FailureReason: "viewer_limit_reached");
                    }
                }
            }

            bool hasDirectId = YouTubeVideoIdParser.TryParseVideoId(request.Input, out string directVideoId);
            if (hasDirectId && !request.BypassGuardrails)
            {
                SongBlocklistEntryType? preBlock = await store
                    .GetMatchingBlockTypeAsync(request.WorkspaceId, directVideoId, channelId: null, cancellationToken)
                    .ConfigureAwait(false);
                if (preBlock == SongBlocklistEntryType.VideoId)
                {
                    return new SongRequestResult(false, FailureReason: "video_blocked");
                }
            }

            (YouTubeVideoMetadata? metadata, string? resolveFailure) = await this.ResolveForSubmissionAsync(
                request.WorkspaceId,
                request.Input,
                hasDirectId,
                directVideoId,
                cancellationToken).ConfigureAwait(false);

            if (metadata is null)
            {
                return new SongRequestResult(false, FailureReason: resolveFailure ?? "video_not_found");
            }

            if (!request.BypassGuardrails)
            {
                SongBlocklistEntryType? blockType = await store
                    .GetMatchingBlockTypeAsync(request.WorkspaceId, metadata.VideoId, metadata.ChannelId, cancellationToken)
                    .ConfigureAwait(false);

                if (blockType == SongBlocklistEntryType.VideoId)
                {
                    return new SongRequestResult(false, FailureReason: "video_blocked");
                }

                if (blockType == SongBlocklistEntryType.ChannelId)
                {
                    return new SongRequestResult(false, FailureReason: "channel_blocked");
                }

                string? guardrailFailure = EvaluateGuardrails(settings, metadata);
                if (guardrailFailure is not null)
                {
                    return new SongRequestResult(false, FailureReason: guardrailFailure);
                }
            }

            long pointsToCharge = !request.BypassGuardrails && settings.RequestCostPoints > 0
                ? settings.RequestCostPoints
                : 0L;

            bool pointsSpent = false;
            if (pointsToCharge > 0)
            {
                if (this._profileStore is null)
                {
                    return new SongRequestResult(false, FailureReason: "points_unavailable");
                }

                pointsSpent = await this._profileStore
                    .TrySpendPointsAsync(
                        request.WorkspaceId,
                        normalizedPlatform,
                        normalizedUserId,
                        pointsToCharge,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!pointsSpent)
                {
                    return new SongRequestResult(false, FailureReason: "insufficient_points");
                }
            }

            int priorityTier = ComputePriorityTier(settings, request.Designations);
            int nextPosition = await store.GetNextQueuePositionAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            WorkspaceSongQueueItem item = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                VideoId = metadata.VideoId,
                Title = Truncate(metadata.Title, 256),
                ChannelId = Truncate(metadata.ChannelId, 128),
                ChannelTitle = Truncate(metadata.ChannelTitle, 160),
                DurationSeconds = Math.Max(0, metadata.DurationSeconds),
                RequesterViewerProfileId = canonicalProfileId,
                RequesterPlatformId = Truncate(normalizedPlatform, 64),
                RequesterPlatformUserId = Truncate(normalizedUserId, 128),
                RequesterDisplayName = displayName,
                PriorityTier = priorityTier,
                Position = nextPosition,
                Status = SongQueueItemStatus.Queued,
                IsBackupPlaylistItem = false,
                PointsPaid = pointsToCharge,
                PointsRefunded = false,
                RequestedAtUtc = now,
            };

            WorkspaceSongQueueItem persisted;
            try
            {
                persisted = await store.AddQueueItemAsync(item, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (pointsSpent && this._profileStore is not null)
                {
                    _ = await this._profileStore
                        .AdjustPointsAsync(
                            request.WorkspaceId,
                            normalizedPlatform,
                            normalizedUserId,
                            pointsToCharge,
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw;
            }

            IReadOnlyList<WorkspaceSongQueueItem> queued = await store
                .ListQueuedItemsAsync(request.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            int rank = 0;
            for (int i = 0; i < queued.Count; i++)
            {
                if (queued[i].Id == persisted.Id)
                {
                    rank = i + 1;
                    break;
                }
            }

            WorkspaceSongQueueItem? current = await store
                .GetCurrentPlayingAsync(request.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            await this.PublishQueueUpdatedAsync(
                request.WorkspaceId,
                "Requested",
                current,
                queued.Count,
                now,
                cancellationToken).ConfigureAwait(false);

            return new SongRequestResult(true, persisted, QueuePosition: rank);
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WrongSongResult> RemoveLastViewerRequestAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        Guid? viewerProfileId = null,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        string normalizedPlatform = NormalizeIdentifier(platformId, "unknown");
        string normalizedUserId = NormalizeIdentifier(platformUserId, "unknown");

        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(workspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Guid? canonicalProfileId = viewerProfileId
                ?? await this.ResolveCanonicalProfileIdAsync(
                    workspaceId,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false);

            WorkspaceSongQueueItem? lastQueued = await store
                .GetLastQueuedByViewerAsync(
                    workspaceId,
                    canonicalProfileId,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (lastQueued is null)
            {
                return new WrongSongResult(false, FailureReason: "no_queued_request");
            }

            WorkspaceSongRequestSettings settings = await store
                .GetSettingsOrDefaultAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            long refundedPoints = 0;

            if (settings.RefundOnWrongSong && lastQueued.PointsPaid > 0 && !lastQueued.PointsRefunded && this._profileStore is not null)
            {
                _ = await this._profileStore
                    .AdjustPointsAsync(
                        workspaceId,
                        lastQueued.RequesterPlatformId,
                        lastQueued.RequesterPlatformUserId,
                        lastQueued.PointsPaid,
                        cancellationToken)
                    .ConfigureAwait(false);

                refundedPoints = lastQueued.PointsPaid;
                lastQueued.PointsRefunded = true;
            }

            lastQueued.Status = SongQueueItemStatus.Removed;
            lastQueued.CompletedAtUtc = now;

            WorkspaceSongQueueItem updated = await store.UpdateQueueItemAsync(lastQueued, cancellationToken).ConfigureAwait(false);
            await this.PublishSnapshotEventAsync(workspaceId, "WrongSongRemoved", now, cancellationToken).ConfigureAwait(false);

            return new WrongSongResult(true, updated, refundedPoints);
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<VoteSkipResult> VoteSkipAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        Guid? viewerProfileId = null,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        string normalizedPlatform = NormalizeIdentifier(platformId, "unknown");
        string normalizedUserId = NormalizeIdentifier(platformUserId, "unknown");

        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(workspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceSongQueueItem? playing = await store
                .GetCurrentPlayingAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (playing is null)
            {
                return new VoteSkipResult(false, FailureReason: "nothing_playing");
            }

            Guid? canonicalProfileId = viewerProfileId
                ?? await this.ResolveCanonicalProfileIdAsync(
                    workspaceId,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false);

            string voterKey = canonicalProfileId.HasValue
                ? $"p:{canonicalProfileId.Value:N}"
                : $"u:{normalizedPlatform}:{normalizedUserId}";

            if (!this._skipVotes.TryGetValue(playing.Id, out HashSet<string>? voters))
            {
                voters = new HashSet<string>(StringComparer.Ordinal);
                this._skipVotes[playing.Id] = voters;
            }

            bool added = voters.Add(voterKey);
            WorkspaceSongRequestSettings settings = await store
                .GetSettingsOrDefaultAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            int threshold = Math.Max(1, settings.VoteSkipThreshold);
            int currentVotes = voters.Count;

            if (currentVotes < threshold)
            {
                return new VoteSkipResult(
                    Succeeded: true,
                    CurrentVotes: currentVotes,
                    Threshold: threshold,
                    SkippedAndAdvanced: false,
                    AlreadyVoted: !added);
            }

            _ = this._skipVotes.Remove(playing.Id);
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            playing.Status = SongQueueItemStatus.Skipped;
            playing.CompletedAtUtc = now;
            WorkspaceSongQueueItem skippedItem = await store.UpdateQueueItemAsync(playing, cancellationToken).ConfigureAwait(false);

            (WorkspaceSongQueueItem? nextItem, _) = await this.ActivateNextSongCoreAsync(
                store,
                workspaceId,
                settings,
                now,
                cancellationToken).ConfigureAwait(false);

            int queuedCount = await store.CountQueuedAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            await this.PublishQueueUpdatedAsync(
                workspaceId,
                "VoteSkipped",
                nextItem,
                queuedCount,
                now,
                cancellationToken).ConfigureAwait(false);

            return new VoteSkipResult(
                Succeeded: true,
                CurrentVotes: currentVotes,
                Threshold: threshold,
                SkippedAndAdvanced: true,
                SkippedItem: skippedItem,
                NextItem: nextItem,
                AlreadyVoted: !added);
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem?> AdvanceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(workspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspaceSongQueueItem? current = await store
                .GetCurrentPlayingAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (current is not null)
            {
                _ = this._skipVotes.Remove(current.Id);
                current.Status = SongQueueItemStatus.Played;
                current.CompletedAtUtc = now;
                _ = await store.UpdateQueueItemAsync(current, cancellationToken).ConfigureAwait(false);
            }

            WorkspaceSongRequestSettings settings = await store
                .GetSettingsOrDefaultAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            (WorkspaceSongQueueItem? nextItem, string eventType) = await this.ActivateNextSongCoreAsync(
                store,
                workspaceId,
                settings,
                now,
                cancellationToken).ConfigureAwait(false);

            int queuedCount = await store.CountQueuedAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            await this.PublishQueueUpdatedAsync(
                workspaceId,
                eventType,
                nextItem,
                queuedCount,
                now,
                cancellationToken).ConfigureAwait(false);

            return nextItem;
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem?> SkipCurrentAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(workspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspaceSongQueueItem? current = await store
                .GetCurrentPlayingAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (current is not null)
            {
                _ = this._skipVotes.Remove(current.Id);
                current.Status = SongQueueItemStatus.Skipped;
                current.CompletedAtUtc = now;
                _ = await store.UpdateQueueItemAsync(current, cancellationToken).ConfigureAwait(false);
            }

            WorkspaceSongRequestSettings settings = await store
                .GetSettingsOrDefaultAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            (WorkspaceSongQueueItem? nextItem, _) = await this.ActivateNextSongCoreAsync(
                store,
                workspaceId,
                settings,
                now,
                cancellationToken).ConfigureAwait(false);

            int queuedCount = await store.CountQueuedAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            await this.PublishQueueUpdatedAsync(
                workspaceId,
                "Skipped",
                nextItem,
                queuedCount,
                now,
                cancellationToken).ConfigureAwait(false);

            return nextItem;
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public ValueTask<WorkspaceSongQueueItem?> GetCurrentSongAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetCurrentPlayingAsync(workspaceId, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<SongQueueSnapshot> GetQueueAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        WorkspaceSongQueueItem? current = await store.GetCurrentPlayingAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<WorkspaceSongQueueItem> queued = await store.ListQueuedItemsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return new SongQueueSnapshot(current, queued);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> GetRecentHistoryAsync(
        Guid workspaceId,
        int limit = 25,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetRecentHistoryAsync(workspaceId, Math.Clamp(limit, 1, 100), cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongQueueItem?> PromoteItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(workspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceSongQueueItem? item = await store.GetQueueItemByIdAsync(workspaceId, itemId, cancellationToken).ConfigureAwait(false);
            if (item is null || item.Status != SongQueueItemStatus.Queued)
            {
                return null;
            }

            IReadOnlyList<WorkspaceSongQueueItem> queued = await store.ListQueuedItemsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            int maxTier = queued.Count > 0 ? queued.Max(static q => q.PriorityTier) : item.PriorityTier;
            item.PriorityTier = Math.Max(maxTier + 1, item.PriorityTier + 1);

            WorkspaceSongQueueItem updated = await store.UpdateQueueItemAsync(item, cancellationToken).ConfigureAwait(false);
            await this.PublishSnapshotEventAsync(workspaceId, "Promoted", this._timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        ISongRequestStore store = this.RequireStore();
        SemaphoreSlim workspaceLock = this.GetWorkspaceLock(workspaceId);
        await workspaceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceSongQueueItem? item = await store.GetQueueItemByIdAsync(workspaceId, itemId, cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                return false;
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (item.Status == SongQueueItemStatus.Playing)
            {
                _ = this._skipVotes.Remove(item.Id);
                item.Status = SongQueueItemStatus.Skipped;
                item.CompletedAtUtc = now;
                _ = await store.UpdateQueueItemAsync(item, cancellationToken).ConfigureAwait(false);
                await this.PublishSnapshotEventAsync(workspaceId, "Skipped", now, cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (item.Status != SongQueueItemStatus.Queued)
            {
                return false;
            }

            item.Status = SongQueueItemStatus.Removed;
            item.CompletedAtUtc = now;
            _ = await store.UpdateQueueItemAsync(item, cancellationToken).ConfigureAwait(false);
            await this.PublishSnapshotEventAsync(workspaceId, "Removed", now, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _ = workspaceLock.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongBlocklistEntry> BlockVideoAsync(
        Guid workspaceId,
        string videoInput,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (!YouTubeVideoIdParser.TryParseVideoId(videoInput, out string videoId))
        {
            throw new ArgumentException("A valid 11-character YouTube video ID or URL is required.", nameof(videoInput));
        }

        ISongRequestStore store = this.RequireStore();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        WorkspaceSongBlocklistEntry entry = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            EntryType = SongBlocklistEntryType.VideoId,
            TargetId = videoId,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : Truncate(reason.Trim(), 256),
            CreatedAtUtc = now,
        };

        WorkspaceSongBlocklistEntry persisted = await store.UpsertBlocklistEntryAsync(entry, cancellationToken).ConfigureAwait(false);
        await this.PublishSnapshotEventAsync(workspaceId, "BlocklistUpdated", now, cancellationToken).ConfigureAwait(false);
        return persisted;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongBlocklistEntry> BlockChannelAsync(
        Guid workspaceId,
        string channelId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        ISongRequestStore store = this.RequireStore();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        WorkspaceSongBlocklistEntry entry = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            EntryType = SongBlocklistEntryType.ChannelId,
            TargetId = Truncate(channelId.Trim(), 128),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : Truncate(reason.Trim(), 256),
            CreatedAtUtc = now,
        };

        WorkspaceSongBlocklistEntry persisted = await store.UpsertBlocklistEntryAsync(entry, cancellationToken).ConfigureAwait(false);
        await this.PublishSnapshotEventAsync(workspaceId, "BlocklistUpdated", now, cancellationToken).ConfigureAwait(false);
        return persisted;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongBackupItem> AddBackupItemAsync(
        Guid workspaceId,
        string trackInput,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackInput);
        ISongRequestStore store = this.RequireStore();

        bool hasDirectId = YouTubeVideoIdParser.TryParseVideoId(trackInput, out string directVideoId);
        (YouTubeVideoMetadata? metadata, string? failure) = await this.ResolveForSubmissionAsync(
            workspaceId,
            trackInput,
            hasDirectId,
            directVideoId,
            cancellationToken).ConfigureAwait(false);

        if (metadata is null)
        {
            throw new InvalidOperationException($"Could not resolve YouTube video for backup playlist ({failure ?? "unknown"}).");
        }

        IReadOnlyList<WorkspaceSongBackupItem> existing = await store.ListBackupItemsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        int nextOrder = existing.Count > 0 ? existing.Max(static x => x.SortOrder) + 1 : 1;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        WorkspaceSongBackupItem backupItem = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = metadata.VideoId,
            Title = Truncate(metadata.Title, 256),
            ChannelId = Truncate(metadata.ChannelId, 128),
            ChannelTitle = Truncate(metadata.ChannelTitle, 160),
            DurationSeconds = Math.Max(0, metadata.DurationSeconds),
            SortOrder = nextOrder,
            AddedAtUtc = now,
        };

        WorkspaceSongBackupItem persisted = await store.UpsertBackupItemAsync(backupItem, cancellationToken).ConfigureAwait(false);
        await this.PublishSnapshotEventAsync(workspaceId, "BackupUpdated", now, cancellationToken).ConfigureAwait(false);
        return persisted;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveBackupItemAsync(
        Guid workspaceId,
        Guid backupItemId,
        CancellationToken cancellationToken = default)
    {
        bool removed = await this.RequireStore().RemoveBackupItemAsync(workspaceId, backupItemId, cancellationToken).ConfigureAwait(false);
        if (removed)
        {
            await this.PublishSnapshotEventAsync(workspaceId, "BackupUpdated", this._timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }

        return removed;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().ListBackupItemsAsync(workspaceId, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().ListBlocklistAsync(workspaceId, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveBlocklistEntryAsync(
        Guid workspaceId,
        Guid entryId,
        CancellationToken cancellationToken = default)
    {
        bool removed = await this.RequireStore().RemoveBlocklistEntryAsync(workspaceId, entryId, cancellationToken).ConfigureAwait(false);
        if (removed)
        {
            await this.PublishSnapshotEventAsync(workspaceId, "BlocklistUpdated", this._timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }

        return removed;
    }

    /// <inheritdoc/>
    public ValueTask<WorkspaceSongRequestSettings> GetSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetSettingsOrDefaultAsync(workspaceId, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSongRequestSettings> UpdateSettingsAsync(
        WorkspaceSongRequestSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        settings.UpdatedAtUtc = now;

        WorkspaceSongRequestSettings persisted = await this.RequireStore().UpsertSettingsAsync(settings, cancellationToken).ConfigureAwait(false);
        await this.PublishSnapshotEventAsync(settings.WorkspaceId, "SettingsUpdated", now, cancellationToken).ConfigureAwait(false);
        return persisted;
    }

    /// <summary>
    /// Selects and activates the next queued song, or falls back to the backup playlist when enabled and the queue is empty.
    /// </summary>
    private async ValueTask<(WorkspaceSongQueueItem? NextItem, string EventType)> ActivateNextSongCoreAsync(
        ISongRequestStore store,
        Guid workspaceId,
        WorkspaceSongRequestSettings settings,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceSongQueueItem> queued = await store.ListQueuedItemsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (queued.Count > 0)
        {
            WorkspaceSongQueueItem next = queued[0];
            next.Status = SongQueueItemStatus.Playing;
            next.StartedAtUtc = now;
            WorkspaceSongQueueItem persisted = await store.UpdateQueueItemAsync(next, cancellationToken).ConfigureAwait(false);
            return (persisted, "Advanced");
        }

        if (!settings.BackupPlaylistEnabled)
        {
            return (null, "QueueEnded");
        }

        IReadOnlyList<WorkspaceSongBackupItem> backupItems = await store.ListBackupItemsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (backupItems.Count == 0)
        {
            return (null, "QueueEnded");
        }

        WorkspaceSongBackupItem chosen = this.SelectNextBackupItem(workspaceId, backupItems, settings.BackupPlaylistShuffle);
        int nextPosition = await store.GetNextQueuePositionAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        WorkspaceSongQueueItem backupQueueItem = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = chosen.VideoId,
            Title = chosen.Title,
            ChannelId = chosen.ChannelId,
            ChannelTitle = chosen.ChannelTitle,
            DurationSeconds = chosen.DurationSeconds,
            RequesterViewerProfileId = null,
            RequesterPlatformId = "system",
            RequesterPlatformUserId = "backup",
            RequesterDisplayName = "Backup Playlist",
            PriorityTier = 0,
            Position = nextPosition,
            Status = SongQueueItemStatus.Playing,
            IsBackupPlaylistItem = true,
            PointsPaid = 0,
            PointsRefunded = false,
            RequestedAtUtc = now,
            StartedAtUtc = now,
        };

        WorkspaceSongQueueItem persistedBackup = await store.AddQueueItemAsync(backupQueueItem, cancellationToken).ConfigureAwait(false);
        return (persistedBackup, "BackupPlaying");
    }

    /// <summary>
    /// Selects the next backup playlist track either sequentially with wrap-around or via cryptographic shuffle.
    /// </summary>
    private WorkspaceSongBackupItem SelectNextBackupItem(
        Guid workspaceId,
        IReadOnlyList<WorkspaceSongBackupItem> backupItems,
        bool shuffle)
    {
        if (backupItems.Count == 1)
        {
            this._backupCursors[workspaceId] = 0;
            this._lastBackupVideoIds[workspaceId] = backupItems[0].VideoId;
            return backupItems[0];
        }

        if (shuffle)
        {
            int index = RandomNumberGenerator.GetInt32(backupItems.Count);
            if (this._lastBackupVideoIds.TryGetValue(workspaceId, out string? lastVideoId)
                && string.Equals(backupItems[index].VideoId, lastVideoId, StringComparison.Ordinal))
            {
                int offset = 1 + RandomNumberGenerator.GetInt32(backupItems.Count - 1);
                index = (index + offset) % backupItems.Count;
            }

            WorkspaceSongBackupItem selected = backupItems[index];
            this._lastBackupVideoIds[workspaceId] = selected.VideoId;
            return selected;
        }

        int currentIndex = this._backupCursors.TryGetValue(workspaceId, out int storedIndex)
            ? (storedIndex + 1) % backupItems.Count
            : 0;

        this._backupCursors[workspaceId] = currentIndex;
        WorkspaceSongBackupItem sequential = backupItems[currentIndex];
        this._lastBackupVideoIds[workspaceId] = sequential.VideoId;
        return sequential;
    }

    /// <summary>
    /// Resolves metadata via <see cref="IYouTubeVideoMetadataResolver"/> when available, falling back to URL/ID-only metadata when unconfigured.
    /// </summary>
    private async ValueTask<(YouTubeVideoMetadata? Metadata, string? FailureReason)> ResolveForSubmissionAsync(
        Guid workspaceId,
        string input,
        bool hasDirectId,
        string directVideoId,
        CancellationToken cancellationToken)
    {
        if (this._metadataResolver is not null)
        {
            YouTubeMetadataResolutionResult lookup = await this._metadataResolver
                .ResolveAsync(workspaceId, input, cancellationToken)
                .ConfigureAwait(false);

            switch (lookup.Status)
            {
                case YouTubeMetadataResolutionStatus.Resolved when lookup.Metadata is not null:
                    return (lookup.Metadata, null);

                case YouTubeMetadataResolutionStatus.NotConfigured when hasDirectId:
                    return (CreateFallbackMetadata(directVideoId), null);
                case YouTubeMetadataResolutionStatus.Resolved:
                    break;
                case YouTubeMetadataResolutionStatus.NotConfigured:
                    break;
                case YouTubeMetadataResolutionStatus.NotFound:
                    break;
                case YouTubeMetadataResolutionStatus.InvalidInput:
                    break;
                case YouTubeMetadataResolutionStatus.Error:
                    break;
                default:
                    return (null, lookup.FailureReason ?? "video_not_found");
            }
        }

        return hasDirectId
            ? (CreateFallbackMetadata(directVideoId), null)
            : (null, "youtube_api_not_configured");
    }

    /// <summary>
    /// Evaluates configured YouTube metadata guardrails against resolved video metadata.
    /// </summary>
    internal static string? EvaluateGuardrails(WorkspaceSongRequestSettings settings, YouTubeVideoMetadata metadata)
    {
        if (settings.RequireEmbeddable && !metadata.IsEmbeddable)
        {
            return "not_embeddable";
        }

        if (settings.BlockLiveStreams && metadata.IsLiveStream)
        {
            return "live_stream_blocked";
        }

        if (settings.BlockAgeRestricted && metadata.IsAgeRestricted)
        {
            return "age_restricted_blocked";
        }

        if (settings.MaxDurationSeconds > 0 && metadata.DurationSeconds > settings.MaxDurationSeconds)
        {
            return "duration_exceeded";
        }

        if (settings.MinViewCount > 0 && metadata.ViewCount < settings.MinViewCount)
        {
            return "min_views_not_met";
        }

        if (settings.MinLikeToViewRatio > 0.0)
        {
            double ratio = metadata.ViewCount > 0
                ? (double)metadata.LikeCount / metadata.ViewCount
                : 0.0;

            if (ratio < settings.MinLikeToViewRatio)
            {
                return "min_like_ratio_not_met";
            }
        }

        return null;
    }

    /// <summary>
    /// Computes the queue priority tier for a requester based on VIP/Subscriber flags and workspace settings.
    /// </summary>
    internal static int ComputePriorityTier(
        WorkspaceSongRequestSettings settings,
        PlatformUserDesignations designations) =>
        settings.AllowPriorityPromotionForVips && designations.HasFlag(PlatformUserDesignations.Vip)
            ? VipPriorityTier
            : settings.AllowPriorityPromotionForSubscribers && designations.HasFlag(PlatformUserDesignations.Subscriber)
                ? SubscriberPriorityTier
                : 0;

    /// <summary>
    /// Resolves the canonical viewer profile identifier for a platform identity when available.
    /// </summary>
    private async ValueTask<Guid?> ResolveCanonicalProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken)
    {
        if (this._identityService is not null)
        {
            Guid? id = await this._identityService
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false);
            if (id.HasValue)
            {
                return id;
            }
        }

        return this._profileStore is not null
            ? await this._profileStore
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Queries the current queue snapshot and publishes a <see cref="SongQueueUpdatedEvent"/>.
    /// </summary>
    private async ValueTask PublishSnapshotEventAsync(
        Guid workspaceId,
        string eventType,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null || this._store is null)
        {
            return;
        }

        WorkspaceSongQueueItem? current = await this._store.GetCurrentPlayingAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        int queuedCount = await this._store.CountQueuedAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await this.PublishQueueUpdatedAsync(workspaceId, eventType, current, queuedCount, occurredAtUtc, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a <see cref="SongQueueUpdatedEvent"/> when <see cref="IEventBus"/> is available.
    /// </summary>
    private ValueTask PublishQueueUpdatedAsync(
        Guid workspaceId,
        string eventType,
        WorkspaceSongQueueItem? currentSong,
        int queuedCount,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken) =>
        this._eventBus is null
            ? ValueTask.CompletedTask
            : this._eventBus.PublishAsync(
                new SongQueueUpdatedEvent(workspaceId, eventType, currentSong, queuedCount, occurredAtUtc),
                cancellationToken);

    /// <summary>
    /// Gets or creates the workspace-scoped mutation semaphore.
    /// </summary>
    private SemaphoreSlim GetWorkspaceLock(Guid workspaceId) =>
        this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Ensures a song request store has been configured.
    /// </summary>
    private ISongRequestStore RequireStore() =>
        this._store ?? throw new InvalidOperationException("Song request persistence store is not configured.");

    /// <summary>
    /// Creates fallback metadata for a validated 11-character YouTube video ID when YouTube Data API lookup is unconfigured.
    /// </summary>
    private static YouTubeVideoMetadata CreateFallbackMetadata(string videoId) =>
        new(
            VideoId: videoId,
            Title: $"YouTube ({videoId})",
            ChannelId: string.Empty,
            ChannelTitle: string.Empty,
            DurationSeconds: 0,
            ViewCount: 0,
            LikeCount: 0,
            IsEmbeddable: true,
            IsLiveStream: false,
            IsAgeRestricted: false);

    /// <summary>
    /// Normalizes a platform or user identifier to lowercase invariant, falling back when blank.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static string NormalizeIdentifier(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToLowerInvariant();

    /// <summary>
    /// Truncates a string to at most <paramref name="maxLength"/> characters.
    /// </summary>
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
