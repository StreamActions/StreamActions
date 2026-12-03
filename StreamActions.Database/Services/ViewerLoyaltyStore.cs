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
using Microsoft.EntityFrameworkCore.Storage;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IViewerLoyaltyStore"/> and <see cref="IViewerProfileStore"/>
/// with atomic balance updates, write-behind batch flushes, profile merges, and GDPR erasure.
/// </summary>
public sealed class ViewerLoyaltyStore : IViewerLoyaltyStore, IViewerProfileStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// The time provider used for UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Per-viewer semaphores serializing concurrent profile creations and balance updates.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _viewerLocks = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerLoyaltyStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">The time provider used for UTC timestamps.</param>
    public ViewerLoyaltyStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceViewerProfile? entity = await db.WorkspaceViewerProfiles
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && (x.PlatformId == normalizedPlatformId)
                        && (x.PlatformUserId == normalizedUserId),
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : ToProfile(entity);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "EF Core translates string.ToLower() to SQL LOWER() across SQLite, PostgreSQL, MySQL, and SQL Server.")]
    [SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "EF Core translates string.ToLower() to SQL LOWER() across SQLite, PostgreSQL, MySQL, and SQL Server.")]
    [SuppressMessage("Performance", "CA1862:Use the 'StringComparison' method overloads to perform case-insensitive string comparisons", Justification = "EF Core cannot translate StringComparison overloads to SQL on all supported providers.")]
    public async ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(
        Guid workspaceId,
        string platformId,
        string login,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedLogin) = NormalizeIdentity(platformId, login);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceViewerProfile> matches = await db.WorkspaceViewerProfiles
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.PlatformId == normalizedPlatformId)
                    && (x.LastKnownLogin.ToLower() == normalizedLogin))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            WorkspaceViewerProfile? entity = matches
                .OrderByDescending(static x => x.UpdatedAtUtc)
                .FirstOrDefault();

            return entity is null ? null : ToProfile(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(displayName);

        string normalizedLogin = login.Trim();
        string normalizedDisplayName = displayName.Trim();

        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceViewerProfile? existing = await db.WorkspaceViewerProfiles
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    WorkspaceViewerProfile created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        LastKnownLogin = normalizedLogin,
                        LastKnownDisplayName = normalizedDisplayName,
                        Points = 0L,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        UpdatedAtUtc = now,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(created);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(created);
                }

                existing.LastKnownLogin = normalizedLogin;
                existing.LastKnownDisplayName = normalizedDisplayName;
                existing.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return ToProfile(existing);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(
        Guid workspaceId,
        int count = 10,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (count == 0)
        {
            return [];
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceViewerProfile> profiles = await db.WorkspaceViewerProfiles
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. profiles
                    .OrderByDescending(static x => x.Points)
                    .ThenBy(static x => x.UpdatedAtUtc)
                    .ThenBy(static x => x.PlatformId, StringComparer.Ordinal)
                    .ThenBy(static x => x.PlatformUserId, StringComparer.Ordinal)
                    .Take(count)
                    .Select(ToProfile),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long delta,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceViewerProfile? existing = await db.WorkspaceViewerProfiles
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    WorkspaceViewerProfile created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        LastKnownLogin = string.Empty,
                        LastKnownDisplayName = string.Empty,
                        Points = delta,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        UpdatedAtUtc = now,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(created);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(created);
                }

                existing.Points += delta;
                existing.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return ToProfile(existing);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TrySpendPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long cost,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        ArgumentOutOfRangeException.ThrowIfNegative(cost);

        if (cost == 0L)
        {
            return true;
        }

        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                int rowsAffected = await db.WorkspaceViewerProfiles
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.PlatformId == normalizedPlatformId)
                        && (x.PlatformUserId == normalizedUserId)
                        && (x.Points >= cost))
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(static x => x.Points, x => x.Points - cost)
                            .SetProperty(static x => x.UpdatedAtUtc, now),
                        cancellationToken)
                    .ConfigureAwait(false);

                return rowsAffected > 0;
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask AddWatchTimeAndXpAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long watchTimeSecondsDelta,
        long chatXpDelta,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        ArgumentOutOfRangeException.ThrowIfNegative(watchTimeSecondsDelta);
        ArgumentOutOfRangeException.ThrowIfNegative(chatXpDelta);

        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                int updated = await db.WorkspaceViewerProfiles
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.PlatformId == normalizedPlatformId)
                        && (x.PlatformUserId == normalizedUserId))
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(static x => x.WatchTimeSeconds, x => x.WatchTimeSeconds + watchTimeSecondsDelta)
                            .SetProperty(static x => x.ChatXp, x => x.ChatXp + chatXpDelta)
                            .SetProperty(static x => x.UpdatedAtUtc, now),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (updated == 0)
                {
                    _ = db.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        LastKnownLogin = string.Empty,
                        LastKnownDisplayName = string.Empty,
                        Points = 0L,
                        WatchTimeSeconds = watchTimeSecondsDelta,
                        ChatXp = chatXpDelta,
                        UpdatedAtUtc = now,
                    });

                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask FlushIdentityUpdatesAsync(
        IReadOnlyList<ViewerIdentityFlushItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        Dictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), ViewerIdentityFlushItem> coalesced = [];
        foreach (ViewerIdentityFlushItem item in items)
        {
            (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(item.PlatformId, item.PlatformUserId);
            (Guid, string, string) key = (item.WorkspaceId, normalizedPlatformId, normalizedUserId);

            if (!coalesced.TryGetValue(key, out ViewerIdentityFlushItem? existing)
                || item.ObservedAtUtc >= existing.ObservedAtUtc)
            {
                coalesced[key] = item with
                {
                    PlatformId = normalizedPlatformId,
                    PlatformUserId = normalizedUserId,
                    LastKnownLogin = (item.LastKnownLogin ?? string.Empty).Trim().ToLowerInvariant(),
                    LastKnownDisplayName = (item.LastKnownDisplayName ?? string.Empty).Trim(),
                };
            }
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool hasInserts = false;
            foreach (ViewerIdentityFlushItem item in coalesced.Values)
            {
                SemaphoreSlim gate = this.GetViewerLock(item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    DateTimeOffset updatedAt = item.ObservedAtUtc == default
                        ? this._timeProvider.GetUtcNow()
                        : item.ObservedAtUtc;

                    int updated = await db.WorkspaceViewerProfiles
                        .Where(x => (x.WorkspaceId == item.WorkspaceId)
                            && (x.PlatformId == item.PlatformId)
                            && (x.PlatformUserId == item.PlatformUserId))
                        .ExecuteUpdateAsync(
                            setters => setters
                                .SetProperty(static x => x.LastKnownLogin, item.LastKnownLogin)
                                .SetProperty(static x => x.LastKnownDisplayName, item.LastKnownDisplayName)
                                .SetProperty(static x => x.UpdatedAtUtc, updatedAt),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (updated == 0)
                    {
                        _ = db.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = item.WorkspaceId,
                            PlatformId = item.PlatformId,
                            PlatformUserId = item.PlatformUserId,
                            LastKnownLogin = item.LastKnownLogin,
                            LastKnownDisplayName = item.LastKnownDisplayName,
                            Points = 0L,
                            WatchTimeSeconds = 0L,
                            ChatXp = 0L,
                            UpdatedAtUtc = updatedAt,
                        });
                        hasInserts = true;
                    }
                }
                finally
                {
                    _ = gate.Release();
                }
            }

            if (hasInserts)
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask FlushTelemetryDeltasAsync(
        IReadOnlyList<ViewerTelemetryFlushItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        Dictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), ViewerTelemetryFlushItem> coalesced = [];
        foreach (ViewerTelemetryFlushItem item in items)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(item.WatchTimeSecondsDelta);
            ArgumentOutOfRangeException.ThrowIfNegative(item.ChatXpDelta);

            if (item.WatchTimeSecondsDelta == 0L && item.ChatXpDelta == 0L && !item.LastActivityAtUtc.HasValue)
            {
                continue;
            }

            (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(item.PlatformId, item.PlatformUserId);
            (Guid, string, string) key = (item.WorkspaceId, normalizedPlatformId, normalizedUserId);

            coalesced[key] = coalesced.TryGetValue(key, out ViewerTelemetryFlushItem? existing)
                ? new ViewerTelemetryFlushItem(
                    item.WorkspaceId,
                    normalizedPlatformId,
                    normalizedUserId,
                    existing.WatchTimeSecondsDelta + item.WatchTimeSecondsDelta,
                    existing.ChatXpDelta + item.ChatXpDelta,
                    LatestTimestamp(existing.LastActivityAtUtc, item.LastActivityAtUtc))
                : (item with
                {
                    PlatformId = normalizedPlatformId,
                    PlatformUserId = normalizedUserId,
                });
        }

        if (coalesced.Count == 0)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool hasInserts = false;
            foreach (ViewerTelemetryFlushItem item in coalesced.Values)
            {
                SemaphoreSlim gate = this.GetViewerLock(item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    int updated = item.LastActivityAtUtc.HasValue
                        ? await db.WorkspaceViewerProfiles
                            .Where(x => (x.WorkspaceId == item.WorkspaceId)
                                && (x.PlatformId == item.PlatformId)
                                && (x.PlatformUserId == item.PlatformUserId))
                            .ExecuteUpdateAsync(
                                setters => setters
                                    .SetProperty(static x => x.WatchTimeSeconds, x => x.WatchTimeSeconds + item.WatchTimeSecondsDelta)
                                    .SetProperty(static x => x.ChatXp, x => x.ChatXp + item.ChatXpDelta)
                                    .SetProperty(static x => x.LastActivityAtUtc, item.LastActivityAtUtc)
                                    .SetProperty(static x => x.UpdatedAtUtc, now),
                                cancellationToken)
                            .ConfigureAwait(false)
                        : await db.WorkspaceViewerProfiles
                            .Where(x => (x.WorkspaceId == item.WorkspaceId)
                                && (x.PlatformId == item.PlatformId)
                                && (x.PlatformUserId == item.PlatformUserId))
                            .ExecuteUpdateAsync(
                                setters => setters
                                    .SetProperty(static x => x.WatchTimeSeconds, x => x.WatchTimeSeconds + item.WatchTimeSecondsDelta)
                                    .SetProperty(static x => x.ChatXp, x => x.ChatXp + item.ChatXpDelta)
                                    .SetProperty(static x => x.UpdatedAtUtc, now),
                                cancellationToken)
                            .ConfigureAwait(false);

                    if (updated == 0)
                    {
                        _ = db.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = item.WorkspaceId,
                            PlatformId = item.PlatformId,
                            PlatformUserId = item.PlatformUserId,
                            LastKnownLogin = string.Empty,
                            LastKnownDisplayName = string.Empty,
                            Points = 0L,
                            WatchTimeSeconds = item.WatchTimeSecondsDelta,
                            ChatXp = item.ChatXpDelta,
                            LastActivityAtUtc = item.LastActivityAtUtc,
                            UpdatedAtUtc = now,
                        });
                        hasInserts = true;
                    }
                }
                finally
                {
                    _ = gate.Release();
                }
            }

            if (hasInserts)
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<FollowRecordResult> RecordFollowAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? login,
        string? displayName,
        DateTimeOffset followedAtUtc,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        string? trimmedLogin = string.IsNullOrWhiteSpace(login) ? null : login.Trim().ToLowerInvariant();
        string? trimmedDisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();

        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceViewerProfile? existing = await db.WorkspaceViewerProfiles
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    WorkspaceViewerProfile created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        LastKnownLogin = trimmedLogin ?? string.Empty,
                        LastKnownDisplayName = trimmedDisplayName ?? string.Empty,
                        Points = 0L,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        HasEverFollowed = true,
                        FirstFollowedAtUtc = followedAtUtc,
                        UpdatedAtUtc = now,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(created);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return new FollowRecordResult(true, followedAtUtc, ToProfile(created));
                }

                bool isFirstEverFollow = !existing.HasEverFollowed;
                bool changed = false;

                if (isFirstEverFollow)
                {
                    existing.HasEverFollowed = true;
                    existing.FirstFollowedAtUtc ??= followedAtUtc;
                    changed = true;
                }

                if (trimmedLogin is not null && !string.Equals(existing.LastKnownLogin, trimmedLogin, StringComparison.Ordinal))
                {
                    existing.LastKnownLogin = trimmedLogin;
                    changed = true;
                }

                if (trimmedDisplayName is not null && !string.Equals(existing.LastKnownDisplayName, trimmedDisplayName, StringComparison.Ordinal))
                {
                    existing.LastKnownDisplayName = trimmedDisplayName;
                    changed = true;
                }

                if (changed)
                {
                    existing.UpdatedAtUtc = now;
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                return new FollowRecordResult(
                    isFirstEverFollow,
                    existing.FirstFollowedAtUtc ?? followedAtUtc,
                    ToProfile(existing));
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> HasEverFollowedAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceViewerProfiles
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.PlatformId == normalizedPlatformId)
                    && (x.PlatformUserId == normalizedUserId))
                .Select(static x => x.HasEverFollowed)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile> SetPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long points,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceViewerProfile? existing = await db.WorkspaceViewerProfiles
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    WorkspaceViewerProfile created = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        LastKnownLogin = string.Empty,
                        LastKnownDisplayName = string.Empty,
                        Points = points,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        UpdatedAtUtc = now,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(created);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(created);
                }

                existing.Points = points;
                existing.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return ToProfile(existing);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<PointTransferResult> TryTransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedFromUserId) = NormalizeIdentity(platformId, fromPlatformUserId);
        (_, string normalizedToUserId) = NormalizeIdentity(platformId, toPlatformUserId);

        if (amount <= 0L)
        {
            return new PointTransferResult(false, "Transfer amount must be positive.");
        }

        if (string.Equals(normalizedFromUserId, normalizedToUserId, StringComparison.Ordinal))
        {
            return new PointTransferResult(false, "Cannot transfer points to the same viewer.");
        }

        (SemaphoreSlim firstGate, SemaphoreSlim secondGate) = this.GetOrderedViewerLocks(
            workspaceId,
            normalizedPlatformId,
            normalizedFromUserId,
            normalizedPlatformId,
            normalizedToUserId);

        await firstGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await secondGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                DateTimeOffset now = this._timeProvider.GetUtcNow();
                StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
                await using (db.ConfigureAwait(false))
                {
                    IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        int debited = await db.WorkspaceViewerProfiles
                            .Where(x => (x.WorkspaceId == workspaceId)
                                && (x.PlatformId == normalizedPlatformId)
                                && (x.PlatformUserId == normalizedFromUserId)
                                && (x.Points >= amount))
                            .ExecuteUpdateAsync(
                                setters => setters
                                    .SetProperty(static x => x.Points, x => x.Points - amount)
                                    .SetProperty(static x => x.UpdatedAtUtc, now),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (debited == 0)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new PointTransferResult(false, "Insufficient points.");
                        }

                        int credited = await db.WorkspaceViewerProfiles
                            .Where(x => (x.WorkspaceId == workspaceId)
                                && (x.PlatformId == normalizedPlatformId)
                                && (x.PlatformUserId == normalizedToUserId))
                            .ExecuteUpdateAsync(
                                setters => setters
                                    .SetProperty(static x => x.Points, x => x.Points + amount)
                                    .SetProperty(static x => x.UpdatedAtUtc, now),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (credited == 0)
                        {
                            _ = db.WorkspaceViewerProfiles.Add(new WorkspaceViewerProfile
                            {
                                Id = Guid.CreateVersion7(),
                                WorkspaceId = workspaceId,
                                PlatformId = normalizedPlatformId,
                                PlatformUserId = normalizedToUserId,
                                LastKnownLogin = string.Empty,
                                LastKnownDisplayName = string.Empty,
                                Points = amount,
                                WatchTimeSeconds = 0L,
                                ChatXp = 0L,
                                UpdatedAtUtc = now,
                            });

                            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        }

                        WorkspaceViewerProfile? fromEntity = await db.WorkspaceViewerProfiles
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normalizedPlatformId)
                                    && (x.PlatformUserId == normalizedFromUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        WorkspaceViewerProfile? toEntity = await db.WorkspaceViewerProfiles
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normalizedPlatformId)
                                    && (x.PlatformUserId == normalizedToUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                        return new PointTransferResult(
                            true,
                            null,
                            fromEntity is null ? null : ToProfile(fromEntity),
                            toEntity is null ? null : ToProfile(toEntity));
                    }
                }
            }
            finally
            {
                _ = secondGate.Release();
            }
        }
        finally
        {
            _ = firstGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(
        Guid workspaceId,
        DateTimeOffset inactiveBeforeUtc,
        LoyaltyDecayMode mode,
        decimal decayValue,
        long floorPoints,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decayValue);
        ArgumentOutOfRangeException.ThrowIfNegative(floorPoints);

        if (decayValue == 0m)
        {
            return new InactivityDecayResult(0, 0L);
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceViewerProfile> candidates = await db.WorkspaceViewerProfiles
                .AsTracking()
                .Where(x => (x.WorkspaceId == workspaceId) && (x.Points > floorPoints))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            int affectedCount = 0;
            long totalDecayed = 0L;

            foreach (WorkspaceViewerProfile profile in candidates)
            {
                DateTimeOffset effectiveActivity = profile.LastActivityAtUtc ?? profile.UpdatedAtUtc;
                if (effectiveActivity >= inactiveBeforeUtc)
                {
                    continue;
                }

                long deduction = mode switch
                {
                    LoyaltyDecayMode.Percentage => (long)Math.Floor(profile.Points * (Math.Clamp(decayValue, 0m, 100m) / 100m)),
                    LoyaltyDecayMode.Flat => (long)Math.Floor(decayValue),
                    _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
                };

                if (deduction <= 0L)
                {
                    continue;
                }

                long newPoints = Math.Max(floorPoints, profile.Points - deduction);
                long actualDecayed = profile.Points - newPoints;
                if (actualDecayed <= 0L)
                {
                    continue;
                }

                profile.Points = newPoints;
                affectedCount++;
                totalDecayed += actualDecayed;
            }

            if (affectedCount > 0)
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return new InactivityDecayResult(affectedCount, totalDecayed);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(
        Guid workspaceId,
        string sourcePlatformId,
        string sourcePlatformUserId,
        string targetPlatformId,
        string targetPlatformUserId,
        CancellationToken cancellationToken = default)
    {
        (string normSourcePlatformId, string normSourceUserId) = NormalizeIdentity(sourcePlatformId, sourcePlatformUserId);
        (string normTargetPlatformId, string normTargetUserId) = NormalizeIdentity(targetPlatformId, targetPlatformUserId);

        if (string.Equals(normSourcePlatformId, normTargetPlatformId, StringComparison.Ordinal)
            && string.Equals(normSourceUserId, normTargetUserId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Source and target viewer identities must differ.", nameof(targetPlatformUserId));
        }

        (SemaphoreSlim firstGate, SemaphoreSlim secondGate) = this.GetOrderedViewerLocks(
            workspaceId,
            normSourcePlatformId,
            normSourceUserId,
            normTargetPlatformId,
            normTargetUserId);

        await firstGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await secondGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                DateTimeOffset now = this._timeProvider.GetUtcNow();

                StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
                await using (db.ConfigureAwait(false))
                {
                    IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        WorkspaceViewerProfile? source = await db.WorkspaceViewerProfiles
                            .AsTracking()
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normSourcePlatformId)
                                    && (x.PlatformUserId == normSourceUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        WorkspaceViewerProfile? target = await db.WorkspaceViewerProfiles
                            .AsTracking()
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normTargetPlatformId)
                                    && (x.PlatformUserId == normTargetUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        List<Guid> customGroupIds = await db.PermissionGroups
                            .Where(g => (g.WorkspaceId == workspaceId) && (g.MappedPlatformDesignation == null))
                            .Select(static g => g.Id)
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        int transferredGroupCount = 0;
                        if (customGroupIds.Count > 0)
                        {
                            List<PermissionGroupMember> sourceMemberships = await db.PermissionGroupMembers
                                .AsTracking()
                                .Where(m => customGroupIds.Contains(m.GroupId)
                                    && (m.PlatformId == normSourcePlatformId)
                                    && (m.PlatformUserId == normSourceUserId))
                                .ToListAsync(cancellationToken)
                                .ConfigureAwait(false);

                            HashSet<Guid> targetGroupIds =
                            [
                                .. await db.PermissionGroupMembers
                                    .Where(m => customGroupIds.Contains(m.GroupId)
                                        && (m.PlatformId == normTargetPlatformId)
                                        && (m.PlatformUserId == normTargetUserId))
                                    .Select(static m => m.GroupId)
                                    .ToListAsync(cancellationToken)
                                    .ConfigureAwait(false),
                            ];

                            foreach (PermissionGroupMember member in sourceMemberships)
                            {
                                if (targetGroupIds.Contains(member.GroupId))
                                {
                                    _ = db.PermissionGroupMembers.Remove(member);
                                    continue;
                                }

                                member.PlatformId = normTargetPlatformId;
                                member.PlatformUserId = normTargetUserId;
                                if (target is not null && !string.IsNullOrWhiteSpace(target.LastKnownLogin))
                                {
                                    member.LastKnownUsername = target.LastKnownLogin;
                                }

                                _ = targetGroupIds.Add(member.GroupId);
                                transferredGroupCount++;
                            }
                        }

                        if (source is null)
                        {
                            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerProfileMergeResult(
                                false,
                                target is null ? null : ToProfile(target),
                                transferredGroupCount);
                        }

                        if (target is null)
                        {
                            target = new WorkspaceViewerProfile
                            {
                                Id = Guid.CreateVersion7(),
                                WorkspaceId = workspaceId,
                                PlatformId = normTargetPlatformId,
                                PlatformUserId = normTargetUserId,
                                LastKnownLogin = source.LastKnownLogin,
                                LastKnownDisplayName = source.LastKnownDisplayName,
                                Points = source.Points,
                                WatchTimeSeconds = source.WatchTimeSeconds,
                                ChatXp = source.ChatXp,
                                HasEverFollowed = source.HasEverFollowed,
                                FirstFollowedAtUtc = source.FirstFollowedAtUtc,
                                LastActivityAtUtc = source.LastActivityAtUtc,
                                UpdatedAtUtc = now,
                            };

                            _ = db.WorkspaceViewerProfiles.Add(target);
                        }
                        else
                        {
                            target.Points += source.Points;
                            target.WatchTimeSeconds += source.WatchTimeSeconds;
                            target.ChatXp += source.ChatXp;
                            target.HasEverFollowed = target.HasEverFollowed || source.HasEverFollowed;
                            target.FirstFollowedAtUtc = EarliestTimestamp(target.FirstFollowedAtUtc, source.FirstFollowedAtUtc);
                            target.LastActivityAtUtc = LatestTimestamp(target.LastActivityAtUtc, source.LastActivityAtUtc);

                            if (string.IsNullOrWhiteSpace(target.LastKnownLogin) && !string.IsNullOrWhiteSpace(source.LastKnownLogin))
                            {
                                target.LastKnownLogin = source.LastKnownLogin;
                            }

                            if (string.IsNullOrWhiteSpace(target.LastKnownDisplayName) && !string.IsNullOrWhiteSpace(source.LastKnownDisplayName))
                            {
                                target.LastKnownDisplayName = source.LastKnownDisplayName;
                            }

                            target.UpdatedAtUtc = now;
                        }

                        _ = db.WorkspaceViewerProfiles.Remove(source);
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                        return new ViewerProfileMergeResult(true, ToProfile(target), transferredGroupCount);
                    }
                }
            }
            finally
            {
                _ = secondGate.Release();
            }
        }
        finally
        {
            _ = firstGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        string trimmedUserId = platformUserId.Trim();
        string compositeEntityId = $"{normalizedPlatformId}:{normalizedUserId}";
        Guid? parsedActorUserId = Guid.TryParse(normalizedUserId, out Guid parsedGuid) ? parsedGuid : null;

        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    int profilesDeleted = await db.WorkspaceViewerProfiles
                        .Where(x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    int moderationRecordsDeleted = await db.UserModerationRecords
                        .Where(x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    int moderationPermitsDeleted = await db.ModerationPermits
                        .Where(x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    List<Guid> workspaceGroupIds = await db.PermissionGroups
                        .Where(g => g.WorkspaceId == workspaceId)
                        .Select(static g => g.Id)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    int groupMembershipsDeleted = workspaceGroupIds.Count == 0
                        ? 0
                        : await db.PermissionGroupMembers
                            .Where(m => workspaceGroupIds.Contains(m.GroupId)
                                && (m.PlatformId == normalizedPlatformId)
                                && (m.PlatformUserId == normalizedUserId))
                            .ExecuteDeleteAsync(cancellationToken)
                            .ConfigureAwait(false);

                    int permissionOverridesDeleted = await db.UserPermissionOverrides
                        .Where(x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    int platformRoleRostersDeleted = await db.WorkspacePlatformRoleRosters
                        .Where(x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    int redemptionsDeleted = await db.WorkspaceLoyaltyRedemptions
                        .Where(x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    int auditLogsDeleted = parsedActorUserId.HasValue
                        ? await db.WorkspaceAuditLogs
                            .Where(x => (x.WorkspaceId == workspaceId)
                                && (x.Source == AuditSource.ChatCommand)
                                && ((x.ActorUserId == parsedActorUserId.Value)
                                    || ((x.EntityId != null)
                                        && ((x.EntityId == normalizedUserId)
                                            || (x.EntityId == trimmedUserId)
                                            || (x.EntityId == compositeEntityId)))))
                            .ExecuteDeleteAsync(cancellationToken)
                            .ConfigureAwait(false)
                        : await db.WorkspaceAuditLogs
                            .Where(x => (x.WorkspaceId == workspaceId)
                                && (x.Source == AuditSource.ChatCommand)
                                && (x.EntityId != null)
                                && ((x.EntityId == normalizedUserId)
                                    || (x.EntityId == trimmedUserId)
                                    || (x.EntityId == compositeEntityId)))
                            .ExecuteDeleteAsync(cancellationToken)
                            .ConfigureAwait(false);

                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                    return new ViewerDataErasureResult(
                        profilesDeleted,
                        moderationRecordsDeleted,
                        moderationPermitsDeleted,
                        groupMembershipsDeleted,
                        permissionOverridesDeleted,
                        platformRoleRostersDeleted,
                        redemptionsDeleted,
                        auditLogsDeleted);
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Validates and normalizes the platform identifier and platform user identifier.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <param name="platformUserId">The raw platform user identifier.</param>
    /// <returns>A tuple containing the normalized platform identifier and user identifier.</returns>
    private static (string PlatformId, string PlatformUserId) NormalizeIdentity(string platformId, string platformUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        return (platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// Maps a persisted <see cref="WorkspaceViewerProfile"/> entity to an immutable <see cref="ViewerLoyaltyProfile"/> snapshot.
    /// </summary>
    /// <param name="entity">The persisted entity.</param>
    /// <returns>The immutable <see cref="ViewerLoyaltyProfile"/> snapshot.</returns>
    private static ViewerLoyaltyProfile ToProfile(WorkspaceViewerProfile entity) => new(
        entity.Id,
        entity.WorkspaceId,
        entity.PlatformId,
        entity.PlatformUserId,
        entity.LastKnownLogin,
        entity.LastKnownDisplayName,
        entity.Points,
        entity.WatchTimeSeconds,
        entity.ChatXp,
        entity.UpdatedAtUtc,
        entity.HasEverFollowed,
        entity.FirstFollowedAtUtc,
        entity.LastActivityAtUtc);

    /// <summary>
    /// Returns the earlier of two optional UTC timestamps.
    /// </summary>
    private static DateTimeOffset? EarliestTimestamp(DateTimeOffset? a, DateTimeOffset? b) =>
        (a, b) switch
        {
            (null, null) => null,
            (not null, null) => a,
            (null, not null) => b,
            (not null, not null) => a.Value <= b.Value ? a.Value : b.Value,
        };

    /// <summary>
    /// Returns the later of two optional UTC timestamps.
    /// </summary>
    private static DateTimeOffset? LatestTimestamp(DateTimeOffset? a, DateTimeOffset? b) =>
        (a, b) switch
        {
            (null, null) => null,
            (not null, null) => a,
            (null, not null) => b,
            (not null, not null) => a.Value >= b.Value ? a.Value : b.Value,
        };

    /// <summary>
    /// Acquires two distinct viewer locks in deterministic ordinal key order to prevent deadlocks.
    /// </summary>
    private (SemaphoreSlim First, SemaphoreSlim Second) GetOrderedViewerLocks(
        Guid workspaceId,
        string firstPlatformId,
        string firstUserId,
        string secondPlatformId,
        string secondUserId)
    {
        string firstKey = $"{workspaceId:N}:{firstPlatformId}:{firstUserId}";
        string secondKey = $"{workspaceId:N}:{secondPlatformId}:{secondUserId}";

        if (string.Compare(firstKey, secondKey, StringComparison.Ordinal) <= 0)
        {
            return (
                this._viewerLocks.GetOrAdd(firstKey, static _ => new SemaphoreSlim(1, 1)),
                this._viewerLocks.GetOrAdd(secondKey, static _ => new SemaphoreSlim(1, 1)));
        }

        return (
            this._viewerLocks.GetOrAdd(secondKey, static _ => new SemaphoreSlim(1, 1)),
            this._viewerLocks.GetOrAdd(firstKey, static _ => new SemaphoreSlim(1, 1)));
    }

    /// <summary>
    /// Gets or creates the per-viewer semaphore serializing concurrent mutations for a specific viewer key.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="normalizedPlatformId">The normalized platform identifier.</param>
    /// <param name="normalizedUserId">The normalized platform user identifier.</param>
    /// <returns>The <see cref="SemaphoreSlim"/> protecting the viewer key.</returns>
    private SemaphoreSlim GetViewerLock(Guid workspaceId, string normalizedPlatformId, string normalizedUserId)
    {
        string lockKey = $"{workspaceId:N}:{normalizedPlatformId}:{normalizedUserId}";
        return this._viewerLocks.GetOrAdd(lockKey, static _ => new SemaphoreSlim(1, 1));
    }
}
