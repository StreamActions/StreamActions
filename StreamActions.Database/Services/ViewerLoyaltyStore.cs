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
/// managing canonical <see cref="WorkspaceViewerProfile"/> records and linked <see cref="WorkspaceViewerIdentity"/> rows
/// with atomic balance updates, write-behind batch flushes, identity linking/unlinking, profile merges, and GDPR erasure.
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
    /// Per-identity semaphores serializing concurrent identity creations and link mutations.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _viewerLocks = new(StringComparer.Ordinal);

    /// <summary>
    /// Per-canonical-profile semaphores serializing concurrent balance and telemetry mutations across linked identities.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _profileLocks = new();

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
            WorkspaceViewerIdentity? identity = await db.WorkspaceViewerIdentities
                .Include(static x => x.ViewerProfile)
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && (x.PlatformId == normalizedPlatformId)
                        && (x.PlatformUserId == normalizedUserId),
                    cancellationToken)
                .ConfigureAwait(false);

            return identity?.ViewerProfile is null
                ? null
                : ToProfile(identity.ViewerProfile, identity);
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
            List<WorkspaceViewerIdentity> matches = await db.WorkspaceViewerIdentities
                .Include(static x => x.ViewerProfile)
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.PlatformId == normalizedPlatformId)
                    && (x.NormalizedLogin.ToLower() == normalizedLogin))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            WorkspaceViewerIdentity? identity = matches
                .Where(static x => x.ViewerProfile is not null)
                .OrderByDescending(static x => x.ViewerProfile!.UpdatedAtUtc)
                .FirstOrDefault();

            return identity?.ViewerProfile is null
                ? null
                : ToProfile(identity.ViewerProfile, identity);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes login handles to lowercase invariant.")]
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

        string normalizedLogin = login.Trim().ToLowerInvariant();
        string normalizedDisplayName = displayName.Trim();

        SemaphoreSlim gate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceViewerIdentity? existingIdentity = await db.WorkspaceViewerIdentities
                    .AsTracking()
                    .Include(static x => x.ViewerProfile)
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existingIdentity is null)
                {
                    WorkspaceViewerProfile createdProfile = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        LastKnownLogin = normalizedLogin,
                        LastKnownDisplayName = normalizedDisplayName,
                        Points = 0L,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        UpdatedAtUtc = now,
                    };

                    WorkspaceViewerIdentity createdIdentity = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = createdProfile.Id,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        NormalizedLogin = normalizedLogin,
                        DisplayName = normalizedDisplayName,
                        IsPrimary = true,
                        LinkedAtUtc = now,
                        ViewerProfile = createdProfile,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                    _ = db.WorkspaceViewerIdentities.Add(createdIdentity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(createdProfile, createdIdentity);
                }

                SemaphoreSlim profileGate = this.GetProfileLock(existingIdentity.ViewerProfileId);
                await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    WorkspaceViewerProfile profile = existingIdentity.ViewerProfile
                        ?? await db.WorkspaceViewerProfiles
                            .AsTracking()
                            .FirstAsync(x => x.Id == existingIdentity.ViewerProfileId, cancellationToken)
                            .ConfigureAwait(false);

                    existingIdentity.NormalizedLogin = normalizedLogin;
                    existingIdentity.DisplayName = normalizedDisplayName;

                    if (existingIdentity.IsPrimary || string.IsNullOrWhiteSpace(profile.LastKnownLogin))
                    {
                        profile.LastKnownLogin = normalizedLogin;
                    }

                    if (existingIdentity.IsPrimary || string.IsNullOrWhiteSpace(profile.LastKnownDisplayName))
                    {
                        profile.LastKnownDisplayName = normalizedDisplayName;
                    }

                    profile.UpdatedAtUtc = now;

                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(profile, existingIdentity);
                }
                finally
                {
                    _ = profileGate.Release();
                }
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
                .Include(static x => x.Identities)
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<ViewerLoyaltyProfile> projected = new(profiles.Count);
            foreach (WorkspaceViewerProfile profile in profiles)
            {
                WorkspaceViewerIdentity? primary = SelectPrimaryIdentity(profile.Identities);
                projected.Add(ToProfile(profile, primary));
            }

            return
            [
                .. projected
                    .OrderByDescending(static x => x.Points)
                    .ThenBy(static x => x.UpdatedAtUtc)
                    .ThenBy(static x => x.PlatformId, StringComparer.Ordinal)
                    .ThenBy(static x => x.PlatformUserId, StringComparer.Ordinal)
                    .Take(count),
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
                WorkspaceViewerIdentity? existingIdentity = await db.WorkspaceViewerIdentities
                    .Include(static x => x.ViewerProfile)
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existingIdentity is null)
                {
                    WorkspaceViewerProfile createdProfile = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        LastKnownLogin = string.Empty,
                        LastKnownDisplayName = string.Empty,
                        Points = delta,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        UpdatedAtUtc = now,
                    };

                    WorkspaceViewerIdentity createdIdentity = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = createdProfile.Id,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        NormalizedLogin = string.Empty,
                        DisplayName = string.Empty,
                        IsPrimary = true,
                        LinkedAtUtc = now,
                        ViewerProfile = createdProfile,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                    _ = db.WorkspaceViewerIdentities.Add(createdIdentity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(createdProfile, createdIdentity);
                }

                SemaphoreSlim profileGate = this.GetProfileLock(existingIdentity.ViewerProfileId);
                await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    WorkspaceViewerProfile profile = await db.WorkspaceViewerProfiles
                        .AsTracking()
                        .FirstAsync(x => x.Id == existingIdentity.ViewerProfileId, cancellationToken)
                        .ConfigureAwait(false);

                    profile.Points += delta;
                    profile.UpdatedAtUtc = now;

                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(profile, existingIdentity);
                }
                finally
                {
                    _ = profileGate.Release();
                }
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
                Guid? profileId = await db.WorkspaceViewerIdentities
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.PlatformId == normalizedPlatformId)
                        && (x.PlatformUserId == normalizedUserId))
                    .Select(static x => (Guid?)x.ViewerProfileId)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (!profileId.HasValue)
                {
                    return false;
                }

                SemaphoreSlim profileGate = this.GetProfileLock(profileId.Value);
                await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    int rowsAffected = await db.WorkspaceViewerProfiles
                        .Where(x => (x.Id == profileId.Value) && (x.Points >= cost))
                        .ExecuteUpdateAsync(
                            setters => setters
                                .SetProperty(static x => x.Points, x => x.Points - cost)
                                .SetProperty(static x => x.UpdatedAtUtc, now),
                            cancellationToken)
                        .ConfigureAwait(false);

                    return rowsAffected > 0;
                }
                finally
                {
                    _ = profileGate.Release();
                }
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
                Guid? profileId = await db.WorkspaceViewerIdentities
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.PlatformId == normalizedPlatformId)
                        && (x.PlatformUserId == normalizedUserId))
                    .Select(static x => (Guid?)x.ViewerProfileId)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (!profileId.HasValue)
                {
                    WorkspaceViewerProfile createdProfile = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        LastKnownLogin = string.Empty,
                        LastKnownDisplayName = string.Empty,
                        Points = 0L,
                        WatchTimeSeconds = watchTimeSecondsDelta,
                        ChatXp = chatXpDelta,
                        UpdatedAtUtc = now,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                    _ = db.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = createdProfile.Id,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        NormalizedLogin = string.Empty,
                        DisplayName = string.Empty,
                        IsPrimary = true,
                        LinkedAtUtc = now,
                    });

                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }

                SemaphoreSlim profileGate = this.GetProfileLock(profileId.Value);
                await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    _ = await db.WorkspaceViewerProfiles
                        .Where(x => x.Id == profileId.Value)
                        .ExecuteUpdateAsync(
                            setters => setters
                                .SetProperty(static x => x.WatchTimeSeconds, x => x.WatchTimeSeconds + watchTimeSecondsDelta)
                                .SetProperty(static x => x.ChatXp, x => x.ChatXp + chatXpDelta)
                                .SetProperty(static x => x.UpdatedAtUtc, now),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                finally
                {
                    _ = profileGate.Release();
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes login handles to lowercase invariant.")]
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
            foreach (ViewerIdentityFlushItem item in coalesced.Values)
            {
                SemaphoreSlim gate = this.GetViewerLock(item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    DateTimeOffset updatedAt = item.ObservedAtUtc == default
                        ? this._timeProvider.GetUtcNow()
                        : item.ObservedAtUtc;

                    WorkspaceViewerIdentity? existingIdentity = await db.WorkspaceViewerIdentities
                        .AsTracking()
                        .Include(static x => x.ViewerProfile)
                        .FirstOrDefaultAsync(
                            x => (x.WorkspaceId == item.WorkspaceId)
                                && (x.PlatformId == item.PlatformId)
                                && (x.PlatformUserId == item.PlatformUserId),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (existingIdentity is null)
                    {
                        WorkspaceViewerProfile createdProfile = new()
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = item.WorkspaceId,
                            LastKnownLogin = item.LastKnownLogin,
                            LastKnownDisplayName = item.LastKnownDisplayName,
                            Points = 0L,
                            WatchTimeSeconds = 0L,
                            ChatXp = 0L,
                            UpdatedAtUtc = updatedAt,
                        };

                        _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                        _ = db.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = item.WorkspaceId,
                            ViewerProfileId = createdProfile.Id,
                            PlatformId = item.PlatformId,
                            PlatformUserId = item.PlatformUserId,
                            NormalizedLogin = item.LastKnownLogin,
                            DisplayName = item.LastKnownDisplayName,
                            IsPrimary = true,
                            LinkedAtUtc = updatedAt,
                        });
                    }
                    else
                    {
                        SemaphoreSlim profileGate = this.GetProfileLock(existingIdentity.ViewerProfileId);
                        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            existingIdentity.NormalizedLogin = item.LastKnownLogin;
                            existingIdentity.DisplayName = item.LastKnownDisplayName;

                            WorkspaceViewerProfile? profile = existingIdentity.ViewerProfile;
                            if (profile is not null)
                            {
                                if (existingIdentity.IsPrimary || string.IsNullOrWhiteSpace(profile.LastKnownLogin))
                                {
                                    profile.LastKnownLogin = item.LastKnownLogin;
                                }

                                if (existingIdentity.IsPrimary || string.IsNullOrWhiteSpace(profile.LastKnownDisplayName))
                                {
                                    profile.LastKnownDisplayName = item.LastKnownDisplayName;
                                }

                                profile.UpdatedAtUtc = updatedAt;
                            }
                        }
                        finally
                        {
                            _ = profileGate.Release();
                        }
                    }
                }
                finally
                {
                    _ = gate.Release();
                }
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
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
            foreach (ViewerTelemetryFlushItem item in coalesced.Values)
            {
                SemaphoreSlim gate = this.GetViewerLock(item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    Guid? profileId = await db.WorkspaceViewerIdentities
                        .Where(x => (x.WorkspaceId == item.WorkspaceId)
                            && (x.PlatformId == item.PlatformId)
                            && (x.PlatformUserId == item.PlatformUserId))
                        .Select(static x => (Guid?)x.ViewerProfileId)
                        .FirstOrDefaultAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (!profileId.HasValue)
                    {
                        WorkspaceViewerProfile createdProfile = new()
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = item.WorkspaceId,
                            LastKnownLogin = string.Empty,
                            LastKnownDisplayName = string.Empty,
                            Points = 0L,
                            WatchTimeSeconds = item.WatchTimeSecondsDelta,
                            ChatXp = item.ChatXpDelta,
                            LastActivityAtUtc = item.LastActivityAtUtc,
                            UpdatedAtUtc = now,
                        };

                        _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                        _ = db.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = item.WorkspaceId,
                            ViewerProfileId = createdProfile.Id,
                            PlatformId = item.PlatformId,
                            PlatformUserId = item.PlatformUserId,
                            NormalizedLogin = string.Empty,
                            DisplayName = string.Empty,
                            IsPrimary = true,
                            LinkedAtUtc = now,
                        });
                    }
                    else
                    {
                        SemaphoreSlim profileGate = this.GetProfileLock(profileId.Value);
                        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            WorkspaceViewerProfile profile = await db.WorkspaceViewerProfiles
                                .AsTracking()
                                .FirstAsync(x => x.Id == profileId.Value, cancellationToken)
                                .ConfigureAwait(false);

                            profile.WatchTimeSeconds += item.WatchTimeSecondsDelta;
                            profile.ChatXp += item.ChatXpDelta;
                            if (item.LastActivityAtUtc.HasValue
                                && (!profile.LastActivityAtUtc.HasValue || item.LastActivityAtUtc.Value > profile.LastActivityAtUtc.Value))
                            {
                                profile.LastActivityAtUtc = item.LastActivityAtUtc.Value;
                            }

                            profile.UpdatedAtUtc = now;
                        }
                        finally
                        {
                            _ = profileGate.Release();
                        }
                    }
                }
                finally
                {
                    _ = gate.Release();
                }
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes login handles to lowercase invariant.")]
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
                WorkspaceViewerIdentity? existingIdentity = await db.WorkspaceViewerIdentities
                    .AsTracking()
                    .Include(static x => x.ViewerProfile)
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existingIdentity is null)
                {
                    WorkspaceViewerProfile createdProfile = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        LastKnownLogin = trimmedLogin ?? string.Empty,
                        LastKnownDisplayName = trimmedDisplayName ?? string.Empty,
                        Points = 0L,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        HasEverFollowed = true,
                        FirstFollowedAtUtc = followedAtUtc,
                        UpdatedAtUtc = now,
                    };

                    WorkspaceViewerIdentity createdIdentity = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = createdProfile.Id,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        NormalizedLogin = trimmedLogin ?? string.Empty,
                        DisplayName = trimmedDisplayName ?? string.Empty,
                        IsPrimary = true,
                        LinkedAtUtc = now,
                        ViewerProfile = createdProfile,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                    _ = db.WorkspaceViewerIdentities.Add(createdIdentity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return new FollowRecordResult(true, followedAtUtc, ToProfile(createdProfile, createdIdentity));
                }

                SemaphoreSlim profileGate = this.GetProfileLock(existingIdentity.ViewerProfileId);
                await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    WorkspaceViewerProfile profile = existingIdentity.ViewerProfile
                        ?? await db.WorkspaceViewerProfiles
                            .AsTracking()
                            .FirstAsync(x => x.Id == existingIdentity.ViewerProfileId, cancellationToken)
                            .ConfigureAwait(false);

                    bool isFirstEverFollow = !profile.HasEverFollowed;
                    bool changed = false;

                    if (isFirstEverFollow)
                    {
                        profile.HasEverFollowed = true;
                        profile.FirstFollowedAtUtc ??= followedAtUtc;
                        changed = true;
                    }

                    if (trimmedLogin is not null && !string.Equals(existingIdentity.NormalizedLogin, trimmedLogin, StringComparison.Ordinal))
                    {
                        existingIdentity.NormalizedLogin = trimmedLogin;
                        if (existingIdentity.IsPrimary || string.IsNullOrWhiteSpace(profile.LastKnownLogin))
                        {
                            profile.LastKnownLogin = trimmedLogin;
                        }

                        changed = true;
                    }

                    if (trimmedDisplayName is not null && !string.Equals(existingIdentity.DisplayName, trimmedDisplayName, StringComparison.Ordinal))
                    {
                        existingIdentity.DisplayName = trimmedDisplayName;
                        if (existingIdentity.IsPrimary || string.IsNullOrWhiteSpace(profile.LastKnownDisplayName))
                        {
                            profile.LastKnownDisplayName = trimmedDisplayName;
                        }

                        changed = true;
                    }

                    if (changed)
                    {
                        profile.UpdatedAtUtc = now;
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }

                    return new FollowRecordResult(
                        isFirstEverFollow,
                        profile.FirstFollowedAtUtc ?? followedAtUtc,
                        ToProfile(profile, existingIdentity));
                }
                finally
                {
                    _ = profileGate.Release();
                }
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
            return await db.WorkspaceViewerIdentities
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.PlatformId == normalizedPlatformId)
                    && (x.PlatformUserId == normalizedUserId))
                .Select(static x => x.ViewerProfile!.HasEverFollowed)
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
                WorkspaceViewerIdentity? existingIdentity = await db.WorkspaceViewerIdentities
                    .Include(static x => x.ViewerProfile)
                    .FirstOrDefaultAsync(
                        x => (x.WorkspaceId == workspaceId)
                            && (x.PlatformId == normalizedPlatformId)
                            && (x.PlatformUserId == normalizedUserId),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existingIdentity is null)
                {
                    WorkspaceViewerProfile createdProfile = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        LastKnownLogin = string.Empty,
                        LastKnownDisplayName = string.Empty,
                        Points = points,
                        WatchTimeSeconds = 0L,
                        ChatXp = 0L,
                        UpdatedAtUtc = now,
                    };

                    WorkspaceViewerIdentity createdIdentity = new()
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        ViewerProfileId = createdProfile.Id,
                        PlatformId = normalizedPlatformId,
                        PlatformUserId = normalizedUserId,
                        NormalizedLogin = string.Empty,
                        DisplayName = string.Empty,
                        IsPrimary = true,
                        LinkedAtUtc = now,
                        ViewerProfile = createdProfile,
                    };

                    _ = db.WorkspaceViewerProfiles.Add(createdProfile);
                    _ = db.WorkspaceViewerIdentities.Add(createdIdentity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(createdProfile, createdIdentity);
                }

                SemaphoreSlim profileGate = this.GetProfileLock(existingIdentity.ViewerProfileId);
                await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    WorkspaceViewerProfile profile = await db.WorkspaceViewerProfiles
                        .AsTracking()
                        .FirstAsync(x => x.Id == existingIdentity.ViewerProfileId, cancellationToken)
                        .ConfigureAwait(false);

                    profile.Points = points;
                    profile.UpdatedAtUtc = now;

                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return ToProfile(profile, existingIdentity);
                }
                finally
                {
                    _ = profileGate.Release();
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public ValueTask<PointTransferResult> TryTransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default) =>
        this.TryTransferPointsAsync(
            workspaceId,
            platformId,
            fromPlatformUserId,
            platformId,
            toPlatformUserId,
            amount,
            cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<PointTransferResult> TryTransferPointsAsync(
        Guid workspaceId,
        string fromPlatformId,
        string fromPlatformUserId,
        string toPlatformId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default)
    {
        (string normFromPlatformId, string normFromUserId) = NormalizeIdentity(fromPlatformId, fromPlatformUserId);
        (string normToPlatformId, string normToUserId) = NormalizeIdentity(toPlatformId, toPlatformUserId);

        if (amount <= 0L)
        {
            return new PointTransferResult(false, "Transfer amount must be positive.");
        }

        if (string.Equals(normFromPlatformId, normToPlatformId, StringComparison.Ordinal)
            && string.Equals(normFromUserId, normToUserId, StringComparison.Ordinal))
        {
            return new PointTransferResult(false, "Cannot transfer points to the same viewer.");
        }

        (SemaphoreSlim firstGate, SemaphoreSlim secondGate) = this.GetOrderedViewerLocks(
            workspaceId,
            normFromPlatformId,
            normFromUserId,
            normToPlatformId,
            normToUserId);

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
                        WorkspaceViewerIdentity? fromIdentity = await db.WorkspaceViewerIdentities
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normFromPlatformId)
                                    && (x.PlatformUserId == normFromUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (fromIdentity is null)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new PointTransferResult(false, "Insufficient points.");
                        }

                        WorkspaceViewerIdentity? toIdentity = await db.WorkspaceViewerIdentities
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normToPlatformId)
                                    && (x.PlatformUserId == normToUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (toIdentity is not null && toIdentity.ViewerProfileId == fromIdentity.ViewerProfileId)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new PointTransferResult(false, "Cannot transfer points between your own linked identities.");
                        }

                        (SemaphoreSlim firstProfileGate, SemaphoreSlim? secondProfileGate) = this.GetOrderedProfileLocks(
                            fromIdentity.ViewerProfileId,
                            toIdentity?.ViewerProfileId);

                        await firstProfileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            if (secondProfileGate is not null)
                            {
                                await secondProfileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                            }

                            try
                            {
                                int debited = await db.WorkspaceViewerProfiles
                                    .Where(x => (x.Id == fromIdentity.ViewerProfileId) && (x.Points >= amount))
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

                                Guid recipientProfileId;
                                if (toIdentity is not null)
                                {
                                    recipientProfileId = toIdentity.ViewerProfileId;
                                    _ = await db.WorkspaceViewerProfiles
                                        .Where(x => x.Id == recipientProfileId)
                                        .ExecuteUpdateAsync(
                                            setters => setters
                                                .SetProperty(static x => x.Points, x => x.Points + amount)
                                                .SetProperty(static x => x.UpdatedAtUtc, now),
                                            cancellationToken)
                                        .ConfigureAwait(false);
                                }
                                else
                                {
                                    WorkspaceViewerProfile createdRecipient = new()
                                    {
                                        Id = Guid.CreateVersion7(),
                                        WorkspaceId = workspaceId,
                                        LastKnownLogin = string.Empty,
                                        LastKnownDisplayName = string.Empty,
                                        Points = amount,
                                        WatchTimeSeconds = 0L,
                                        ChatXp = 0L,
                                        UpdatedAtUtc = now,
                                    };

                                    toIdentity = new WorkspaceViewerIdentity
                                    {
                                        Id = Guid.CreateVersion7(),
                                        WorkspaceId = workspaceId,
                                        ViewerProfileId = createdRecipient.Id,
                                        PlatformId = normToPlatformId,
                                        PlatformUserId = normToUserId,
                                        NormalizedLogin = string.Empty,
                                        DisplayName = string.Empty,
                                        IsPrimary = true,
                                        LinkedAtUtc = now,
                                    };

                                    recipientProfileId = createdRecipient.Id;
                                    _ = db.WorkspaceViewerProfiles.Add(createdRecipient);
                                    _ = db.WorkspaceViewerIdentities.Add(toIdentity);
                                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                                }

                                WorkspaceViewerProfile? fromProfile = await db.WorkspaceViewerProfiles
                                    .FirstOrDefaultAsync(x => x.Id == fromIdentity.ViewerProfileId, cancellationToken)
                                    .ConfigureAwait(false);

                                WorkspaceViewerProfile? toProfile = await db.WorkspaceViewerProfiles
                                    .FirstOrDefaultAsync(x => x.Id == recipientProfileId, cancellationToken)
                                    .ConfigureAwait(false);

                                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                                return new PointTransferResult(
                                    true,
                                    null,
                                    fromProfile is null ? null : ToProfile(fromProfile, fromIdentity),
                                    toProfile is null ? null : ToProfile(toProfile, toIdentity));
                            }
                            finally
                            {
                                if (secondProfileGate is not null)
                                {
                                    _ = secondProfileGate.Release();
                                }
                            }
                        }
                        finally
                        {
                            _ = firstProfileGate.Release();
                        }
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
    public async ValueTask<Guid?> ResolveProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceViewerIdentities
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.PlatformId == normalizedPlatformId)
                    && (x.PlatformUserId == normalizedUserId))
                .Select(static x => (Guid?)x.ViewerProfileId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        CancellationToken cancellationToken = default)
    {
        if (viewerProfileId == Guid.Empty)
        {
            return [];
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceViewerIdentity> identities = await db.WorkspaceViewerIdentities
                .Where(x => (x.WorkspaceId == workspaceId) && (x.ViewerProfileId == viewerProfileId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. identities
                    .OrderByDescending(static x => x.IsPrimary)
                    .ThenBy(static x => x.LinkedAtUtc)
                    .ThenBy(static x => x.PlatformId, StringComparer.Ordinal)
                    .ThenBy(static x => x.PlatformUserId, StringComparer.Ordinal)
                    .Select(CloneIdentity),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        CancellationToken cancellationToken = default)
    {
        if (viewerProfileId == Guid.Empty)
        {
            return null;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceViewerProfile? profile = await db.WorkspaceViewerProfiles
                .Include(static x => x.Identities)
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId) && (x.Id == viewerProfileId),
                    cancellationToken)
                .ConfigureAwait(false);

            return profile is null ? null : CloneCanonicalProfile(profile);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes login handles to lowercase invariant.")]
    public async ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(
        Guid workspaceId,
        Guid targetProfileId,
        string platformId,
        string platformUserId,
        string? login,
        string? displayName,
        DateTimeOffset linkedAtUtc,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        string? trimmedLogin = string.IsNullOrWhiteSpace(login) ? null : login.Trim().ToLowerInvariant();
        string? trimmedDisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();

        SemaphoreSlim viewerGate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await viewerGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    WorkspaceViewerProfile? targetProfile = await db.WorkspaceViewerProfiles
                        .AsTracking()
                        .Include(static x => x.Identities)
                        .FirstOrDefaultAsync(
                            x => (x.WorkspaceId == workspaceId) && (x.Id == targetProfileId),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (targetProfile is null)
                    {
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                        return new ViewerIdentityLinkResult(false, "Target viewer profile was not found.");
                    }

                    WorkspaceViewerIdentity? existingIdentity = await db.WorkspaceViewerIdentities
                        .AsTracking()
                        .Include(static x => x.ViewerProfile)
                        .ThenInclude(static p => p!.Identities)
                        .FirstOrDefaultAsync(
                            x => (x.WorkspaceId == workspaceId)
                                && (x.PlatformId == normalizedPlatformId)
                                && (x.PlatformUserId == normalizedUserId),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (existingIdentity is not null)
                    {
                        if (existingIdentity.ViewerProfileId == targetProfileId)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerIdentityLinkResult(false, "This platform identity is already linked to the target profile.");
                        }

                        WorkspaceViewerProfile? sourceProfile = existingIdentity.ViewerProfile;
                        if (sourceProfile is not null && sourceProfile.Identities.Count > 1)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerIdentityLinkResult(false, "This platform identity is already linked to another multi-identity profile.");
                        }

                        (SemaphoreSlim firstProfileGate, SemaphoreSlim? secondProfileGate) = this.GetOrderedProfileLocks(
                            targetProfileId,
                            sourceProfile?.Id);

                        await firstProfileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            if (secondProfileGate is not null)
                            {
                                await secondProfileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                            }

                            try
                            {
                                existingIdentity.ViewerProfileId = targetProfile.Id;
                                existingIdentity.ViewerProfile = targetProfile;
                                existingIdentity.IsPrimary = false;
                                existingIdentity.LinkedAtUtc = linkedAtUtc;

                                if (trimmedLogin is not null)
                                {
                                    existingIdentity.NormalizedLogin = trimmedLogin;
                                }

                                if (trimmedDisplayName is not null)
                                {
                                    existingIdentity.DisplayName = trimmedDisplayName;
                                }

                                bool removedOrphaned = false;
                                if (sourceProfile is not null)
                                {
                                    _ = sourceProfile.Identities.Remove(existingIdentity);
                                    _ = db.WorkspaceViewerProfiles.Remove(sourceProfile);
                                    removedOrphaned = true;
                                }

                                targetProfile.UpdatedAtUtc = linkedAtUtc;
                                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                                return new ViewerIdentityLinkResult(
                                    true,
                                    null,
                                    targetProfile.Id,
                                    CloneIdentity(existingIdentity),
                                    removedOrphaned);
                            }
                            finally
                            {
                                if (secondProfileGate is not null)
                                {
                                    _ = secondProfileGate.Release();
                                }
                            }
                        }
                        finally
                        {
                            _ = firstProfileGate.Release();
                        }
                    }

                    SemaphoreSlim targetGate = this.GetProfileLock(targetProfileId);
                    await targetGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        WorkspaceViewerIdentity created = new()
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = workspaceId,
                            ViewerProfileId = targetProfile.Id,
                            PlatformId = normalizedPlatformId,
                            PlatformUserId = normalizedUserId,
                            NormalizedLogin = trimmedLogin ?? string.Empty,
                            DisplayName = trimmedDisplayName ?? string.Empty,
                            IsPrimary = false,
                            LinkedAtUtc = linkedAtUtc,
                        };

                        targetProfile.UpdatedAtUtc = linkedAtUtc;
                        _ = db.WorkspaceViewerIdentities.Add(created);
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                        return new ViewerIdentityLinkResult(
                            true,
                            null,
                            targetProfile.Id,
                            CloneIdentity(created),
                            RemovedOrphanedProfile: false);
                    }
                    finally
                    {
                        _ = targetGate.Release();
                    }
                }
            }
        }
        finally
        {
            _ = viewerGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        DateTimeOffset unlinkedAtUtc,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatformId, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        SemaphoreSlim viewerGate = this.GetViewerLock(workspaceId, normalizedPlatformId, normalizedUserId);
        await viewerGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SemaphoreSlim profileGate = this.GetProfileLock(viewerProfileId);
            await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
                await using (db.ConfigureAwait(false))
                {
                    IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        WorkspaceViewerProfile? canonicalProfile = await db.WorkspaceViewerProfiles
                            .AsTracking()
                            .Include(static x => x.Identities)
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId) && (x.Id == viewerProfileId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (canonicalProfile is null)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerIdentityUnlinkResult(false, "Viewer profile was not found.");
                        }

                        WorkspaceViewerIdentity? identity = canonicalProfile.Identities.FirstOrDefault(i =>
                            string.Equals(i.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                            && string.Equals(i.PlatformUserId, normalizedUserId, StringComparison.Ordinal));

                        if (identity is null)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerIdentityUnlinkResult(false, "Platform identity is not linked to the specified profile.");
                        }

                        if (canonicalProfile.Identities.Count <= 1)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerIdentityUnlinkResult(false, "Cannot disconnect the last remaining identity from a viewer profile.");
                        }

                        WorkspaceViewerIdentity? promotedPrimary = null;
                        if (identity.IsPrimary)
                        {
                            promotedPrimary = canonicalProfile.Identities
                                .Where(i => i.Id != identity.Id)
                                .OrderBy(static i => i.LinkedAtUtc)
                                .ThenBy(static i => i.PlatformId, StringComparer.Ordinal)
                                .ThenBy(static i => i.PlatformUserId, StringComparer.Ordinal)
                                .First();

                            promotedPrimary.IsPrimary = true;
                            if (!string.IsNullOrWhiteSpace(promotedPrimary.NormalizedLogin))
                            {
                                canonicalProfile.LastKnownLogin = promotedPrimary.NormalizedLogin;
                            }

                            if (!string.IsNullOrWhiteSpace(promotedPrimary.DisplayName))
                            {
                                canonicalProfile.LastKnownDisplayName = promotedPrimary.DisplayName;
                            }
                        }

                        canonicalProfile.LastIdentityUnlinkedAtUtc = unlinkedAtUtc;
                        canonicalProfile.UpdatedAtUtc = unlinkedAtUtc;

                        WorkspaceViewerProfile freshProfile = new()
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = workspaceId,
                            LastKnownLogin = identity.NormalizedLogin,
                            LastKnownDisplayName = identity.DisplayName,
                            Points = 0L,
                            WatchTimeSeconds = 0L,
                            ChatXp = 0L,
                            HasEverFollowed = false,
                            FirstFollowedAtUtc = null,
                            LastActivityAtUtc = null,
                            LastIdentityUnlinkedAtUtc = null,
                            UpdatedAtUtc = unlinkedAtUtc,
                        };

                        _ = db.WorkspaceViewerProfiles.Add(freshProfile);
                        _ = canonicalProfile.Identities.Remove(identity);

                        identity.ViewerProfileId = freshProfile.Id;
                        identity.ViewerProfile = freshProfile;
                        identity.IsPrimary = true;
                        identity.LastUnlinkedAtUtc = unlinkedAtUtc;

                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                        return new ViewerIdentityUnlinkResult(
                            true,
                            null,
                            canonicalProfile.Id,
                            freshProfile.Id,
                            CloneIdentity(identity),
                            promotedPrimary is null ? null : CloneIdentity(promotedPrimary));
                    }
                }
            }
            finally
            {
                _ = profileGate.Release();
            }
        }
        finally
        {
            _ = viewerGate.Release();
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
                        WorkspaceViewerIdentity? sourceIdentity = await db.WorkspaceViewerIdentities
                            .AsTracking()
                            .Include(static x => x.ViewerProfile)
                            .ThenInclude(static p => p!.Identities)
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normSourcePlatformId)
                                    && (x.PlatformUserId == normSourceUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        WorkspaceViewerIdentity? targetIdentity = await db.WorkspaceViewerIdentities
                            .AsTracking()
                            .Include(static x => x.ViewerProfile)
                            .ThenInclude(static p => p!.Identities)
                            .FirstOrDefaultAsync(
                                x => (x.WorkspaceId == workspaceId)
                                    && (x.PlatformId == normTargetPlatformId)
                                    && (x.PlatformUserId == normTargetUserId),
                                cancellationToken)
                            .ConfigureAwait(false);

                        WorkspaceViewerProfile? source = sourceIdentity?.ViewerProfile;
                        WorkspaceViewerProfile? target = targetIdentity?.ViewerProfile;

                        if (source is not null && target is not null && source.Id == target.Id)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            throw new InvalidOperationException("Source and target viewer identities already belong to the same canonical profile.");
                        }

                        List<Guid> customGroupIds = await db.PermissionGroups
                            .Where(g => (g.WorkspaceId == workspaceId) && (g.MappedPlatformDesignation == null))
                            .Select(static g => g.Id)
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        int transferredGroupCount = 0;
                        if (customGroupIds.Count > 0)
                        {
                            List<(string PlatformId, string PlatformUserId)> sourceIdentityKeys = source is null
                                ? [(normSourcePlatformId, normSourceUserId)]
                                : [.. source.Identities.Select(static i => (i.PlatformId, i.PlatformUserId))];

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

                            foreach ((string srcPlat, string srcUid) in sourceIdentityKeys)
                            {
                                List<PermissionGroupMember> sourceMemberships = await db.PermissionGroupMembers
                                    .AsTracking()
                                    .Where(m => customGroupIds.Contains(m.GroupId)
                                        && (m.PlatformId == srcPlat)
                                        && (m.PlatformUserId == srcUid))
                                    .ToListAsync(cancellationToken)
                                    .ConfigureAwait(false);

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
                        }

                        if (source is null)
                        {
                            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                            return new ViewerProfileMergeResult(
                                false,
                                target is null || targetIdentity is null ? null : ToProfile(target, targetIdentity),
                                transferredGroupCount);
                        }

                        if (target is null)
                        {
                            target = new WorkspaceViewerProfile
                            {
                                Id = Guid.CreateVersion7(),
                                WorkspaceId = workspaceId,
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

                            targetIdentity = new WorkspaceViewerIdentity
                            {
                                Id = Guid.CreateVersion7(),
                                WorkspaceId = workspaceId,
                                ViewerProfileId = target.Id,
                                PlatformId = normTargetPlatformId,
                                PlatformUserId = normTargetUserId,
                                NormalizedLogin = source.LastKnownLogin,
                                DisplayName = source.LastKnownDisplayName,
                                IsPrimary = true,
                                LinkedAtUtc = now,
                                ViewerProfile = target,
                            };

                            _ = db.WorkspaceViewerProfiles.Add(target);
                            _ = db.WorkspaceViewerIdentities.Add(targetIdentity);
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

                        List<WorkspaceViewerIdentity> sourceIdentitiesToReparent = [.. source.Identities];
                        foreach (WorkspaceViewerIdentity identity in sourceIdentitiesToReparent)
                        {
                            _ = source.Identities.Remove(identity);
                            identity.ViewerProfileId = target.Id;
                            identity.ViewerProfile = target;
                            identity.IsPrimary = false;
                        }

                        _ = db.WorkspaceViewerProfiles.Remove(source);
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                        return new ViewerProfileMergeResult(
                            true,
                            ToProfile(target, targetIdentity),
                            transferredGroupCount);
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
                    int profilesDeleted = 0;
                    WorkspaceViewerIdentity? identity = await db.WorkspaceViewerIdentities
                        .AsTracking()
                        .Include(static x => x.ViewerProfile)
                        .ThenInclude(static p => p!.Identities)
                        .FirstOrDefaultAsync(
                            x => (x.WorkspaceId == workspaceId)
                                && (x.PlatformId == normalizedPlatformId)
                                && (x.PlatformUserId == normalizedUserId),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (identity is not null)
                    {
                        WorkspaceViewerProfile? parentProfile = identity.ViewerProfile;
                        if (parentProfile is null || parentProfile.Identities.Count <= 1)
                        {
                            if (parentProfile is not null)
                            {
                                _ = db.WorkspaceViewerProfiles.Remove(parentProfile);
                            }
                            else
                            {
                                _ = db.WorkspaceViewerIdentities.Remove(identity);
                            }

                            profilesDeleted = 1;
                        }
                        else
                        {
                            if (identity.IsPrimary)
                            {
                                WorkspaceViewerIdentity replacement = parentProfile.Identities
                                    .Where(i => i.Id != identity.Id)
                                    .OrderBy(static i => i.LinkedAtUtc)
                                    .ThenBy(static i => i.PlatformId, StringComparer.Ordinal)
                                    .ThenBy(static i => i.PlatformUserId, StringComparer.Ordinal)
                                    .First();
                                replacement.IsPrimary = true;
                            }

                            _ = parentProfile.Identities.Remove(identity);
                            _ = db.WorkspaceViewerIdentities.Remove(identity);
                        }

                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }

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
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static (string PlatformId, string PlatformUserId) NormalizeIdentity(string platformId, string platformUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        return (platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// Maps a persisted canonical <see cref="WorkspaceViewerProfile"/> and representative <see cref="WorkspaceViewerIdentity"/>
    /// to an immutable <see cref="ViewerLoyaltyProfile"/> snapshot.
    /// </summary>
    private static ViewerLoyaltyProfile ToProfile(WorkspaceViewerProfile profile, WorkspaceViewerIdentity? identity)
    {
        string platformId = identity?.PlatformId ?? string.Empty;
        string platformUserId = identity?.PlatformUserId ?? string.Empty;
        string login = identity is not null && !string.IsNullOrWhiteSpace(identity.NormalizedLogin)
            ? identity.NormalizedLogin
            : profile.LastKnownLogin;
        string displayName = identity is not null && !string.IsNullOrWhiteSpace(identity.DisplayName)
            ? identity.DisplayName
            : profile.LastKnownDisplayName;

        return new ViewerLoyaltyProfile(
            profile.Id,
            profile.WorkspaceId,
            platformId,
            platformUserId,
            login,
            displayName,
            profile.Points,
            profile.WatchTimeSeconds,
            profile.ChatXp,
            profile.UpdatedAtUtc,
            profile.HasEverFollowed,
            profile.FirstFollowedAtUtc,
            profile.LastActivityAtUtc);
    }

    /// <summary>
    /// Selects the deterministic primary identity from a canonical profile's linked identities.
    /// </summary>
    private static WorkspaceViewerIdentity? SelectPrimaryIdentity(ICollection<WorkspaceViewerIdentity> identities) =>
        identities.FirstOrDefault(static i => i.IsPrimary)
        ?? identities
            .OrderBy(static i => i.LinkedAtUtc)
            .ThenBy(static i => i.PlatformId, StringComparer.Ordinal)
            .ThenBy(static i => i.PlatformUserId, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>
    /// Creates a detached copy of a <see cref="WorkspaceViewerIdentity"/> without circular navigation references.
    /// </summary>
    private static WorkspaceViewerIdentity CloneIdentity(WorkspaceViewerIdentity source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        ViewerProfileId = source.ViewerProfileId,
        PlatformId = source.PlatformId,
        PlatformUserId = source.PlatformUserId,
        NormalizedLogin = source.NormalizedLogin,
        DisplayName = source.DisplayName,
        IsPrimary = source.IsPrimary,
        LinkedAtUtc = source.LinkedAtUtc,
        LastUnlinkedAtUtc = source.LastUnlinkedAtUtc,
    };

    /// <summary>
    /// Creates a detached copy of a canonical <see cref="WorkspaceViewerProfile"/> including cloned <see cref="WorkspaceViewerIdentity"/> rows.
    /// </summary>
    private static WorkspaceViewerProfile CloneCanonicalProfile(WorkspaceViewerProfile source)
    {
        WorkspaceViewerProfile copy = new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            LastKnownLogin = source.LastKnownLogin,
            LastKnownDisplayName = source.LastKnownDisplayName,
            Points = source.Points,
            WatchTimeSeconds = source.WatchTimeSeconds,
            ChatXp = source.ChatXp,
            HasEverFollowed = source.HasEverFollowed,
            FirstFollowedAtUtc = source.FirstFollowedAtUtc,
            LastActivityAtUtc = source.LastActivityAtUtc,
            LastIdentityUnlinkedAtUtc = source.LastIdentityUnlinkedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

        foreach (WorkspaceViewerIdentity identity in source.Identities)
        {
            copy.Identities.Add(CloneIdentity(identity));
        }

        return copy;
    }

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
    /// Acquires one or two canonical profile locks in deterministic <see cref="Guid"/> order to prevent deadlocks.
    /// </summary>
    private (SemaphoreSlim First, SemaphoreSlim? Second) GetOrderedProfileLocks(Guid firstProfileId, Guid? secondProfileId)
    {
        if (!secondProfileId.HasValue || secondProfileId.Value == firstProfileId)
        {
            return (this.GetProfileLock(firstProfileId), null);
        }

        return firstProfileId.CompareTo(secondProfileId.Value) <= 0
            ? (this.GetProfileLock(firstProfileId), this.GetProfileLock(secondProfileId.Value))
            : (this.GetProfileLock(secondProfileId.Value), this.GetProfileLock(firstProfileId));
    }

    /// <summary>
    /// Gets or creates the per-viewer semaphore serializing concurrent mutations for a specific viewer identity key.
    /// </summary>
    private SemaphoreSlim GetViewerLock(Guid workspaceId, string platformId, string platformUserId) =>
        this._viewerLocks.GetOrAdd($"{workspaceId:N}:{platformId}:{platformUserId}", static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Gets or creates the per-profile semaphore serializing concurrent mutations for a canonical profile.
    /// </summary>
    private SemaphoreSlim GetProfileLock(Guid profileId) =>
        this._profileLocks.GetOrAdd(profileId, static _ => new SemaphoreSlim(1, 1));
}
