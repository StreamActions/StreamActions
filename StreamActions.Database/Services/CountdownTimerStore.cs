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
using StreamActions.Core.Timers;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="ICountdownTimerStore"/>.
/// </summary>
public sealed class CountdownTimerStore : ICountdownTimerStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="CountdownTimerStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public CountdownTimerStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListTimersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceCountdownTimer> rows = await db.WorkspaceCountdownTimers
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. rows.OrderBy(static x => x.CreatedAtUtc).ThenBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListDueCandidateTimersAsync(
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceCountdownTimer> rows = await db.WorkspaceCountdownTimers
                .Where(static x => x.RunStatus == CountdownTimerRunStatus.Running
                    || x.SessionState == CountdownTimerSessionState.PreStreamBuffering
                    || x.SessionState == CountdownTimerSessionState.OfflineGraceWindow)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return rows;
        }
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceCountdownTimer?> GetTimerByIdAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceCountdownTimers
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == timerId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Timer slugs are normalized to lowercase invariant.")]
    public async ValueTask<WorkspaceCountdownTimer?> GetTimerBySlugOrNameAsync(
        Guid workspaceId,
        string nameOrSlug,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nameOrSlug))
        {
            return null;
        }

        string trimmed = nameOrSlug.Trim();
        string normalizedLower = trimmed.ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCountdownTimer? bySlug = await db.WorkspaceCountdownTimers
                .FirstOrDefaultAsync(
                    x => x.WorkspaceId == workspaceId && x.TimerSlug == normalizedLower,
                    cancellationToken)
                .ConfigureAwait(false);
            if (bySlug is not null)
            {
                return bySlug;
            }

            List<WorkspaceCountdownTimer> all = await db.WorkspaceCountdownTimers
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return all.FirstOrDefault(x => string.Equals(x.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Timer slugs are normalized to lowercase invariant.")]
    public async ValueTask<WorkspaceCountdownTimer> UpsertTimerAsync(
        WorkspaceCountdownTimer timer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timer);

        string normalizedSlug = timer.TimerSlug.Trim().ToLowerInvariant();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCountdownTimer? existing = await db.WorkspaceCountdownTimers
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == timer.WorkspaceId && x.Id == timer.Id, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                WorkspaceCountdownTimer created = new()
                {
                    Id = timer.Id == Guid.Empty ? Guid.CreateVersion7() : timer.Id,
                    WorkspaceId = timer.WorkspaceId,
                    Name = timer.Name.Trim(),
                    TimerSlug = normalizedSlug,
                    InitialDurationSeconds = timer.InitialDurationSeconds,
                    MaxTotalDurationSeconds = timer.MaxTotalDurationSeconds,
                    DisplayTemplate = timer.DisplayTemplate,
                    ZeroMode = timer.ZeroMode,
                    ZeroCustomText = timer.ZeroCustomText,
                    AllowIncreaseWhilePaused = timer.AllowIncreaseWhilePaused,
                    DefaultExternalAppIncreaseSeconds = timer.DefaultExternalAppIncreaseSeconds,
                    RunStatus = timer.RunStatus,
                    SessionState = timer.SessionState,
                    RemainingSecondsAtAnchor = timer.RemainingSecondsAtAnchor,
                    CumulativeNetIncreaseSeconds = timer.CumulativeNetIncreaseSeconds,
                    StateAnchoredAtUtc = timer.StateAnchoredAtUtc,
                    StreamSessionStartedAtUtc = timer.StreamSessionStartedAtUtc,
                    OfflineGraceStartedAtUtc = timer.OfflineGraceStartedAtUtc,
                    CreatedAtUtc = timer.CreatedAtUtc,
                    UpdatedAtUtc = timer.UpdatedAtUtc,
                };
                _ = db.WorkspaceCountdownTimers.Add(created);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return created;
            }

            existing.Name = timer.Name.Trim();
            existing.TimerSlug = normalizedSlug;
            existing.InitialDurationSeconds = timer.InitialDurationSeconds;
            existing.MaxTotalDurationSeconds = timer.MaxTotalDurationSeconds;
            existing.DisplayTemplate = timer.DisplayTemplate;
            existing.ZeroMode = timer.ZeroMode;
            existing.ZeroCustomText = timer.ZeroCustomText;
            existing.AllowIncreaseWhilePaused = timer.AllowIncreaseWhilePaused;
            existing.DefaultExternalAppIncreaseSeconds = timer.DefaultExternalAppIncreaseSeconds;
            existing.RunStatus = timer.RunStatus;
            existing.SessionState = timer.SessionState;
            existing.RemainingSecondsAtAnchor = timer.RemainingSecondsAtAnchor;
            existing.CumulativeNetIncreaseSeconds = timer.CumulativeNetIncreaseSeconds;
            existing.StateAnchoredAtUtc = timer.StateAnchoredAtUtc;
            existing.StreamSessionStartedAtUtc = timer.StreamSessionStartedAtUtc;
            existing.OfflineGraceStartedAtUtc = timer.OfflineGraceStartedAtUtc;
            existing.UpdatedAtUtc = timer.UpdatedAtUtc;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteTimerAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCountdownTimer? existing = await db.WorkspaceCountdownTimers
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == timerId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            _ = db.WorkspaceCountdownTimers.Remove(existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>> GetPlatformTriggersAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceCountdownTimerPlatformTriggers
                .Where(x => x.WorkspaceId == workspaceId && x.TimerId == timerId)
                .OrderBy(static x => x.PlatformId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask<WorkspaceCountdownTimerPlatformTrigger> UpsertPlatformTriggerAsync(
        WorkspaceCountdownTimerPlatformTrigger trigger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        string normalizedPlatform = trigger.PlatformId.Trim().ToLowerInvariant();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCountdownTimerPlatformTrigger? existing = await db.WorkspaceCountdownTimerPlatformTriggers
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.TimerId == trigger.TimerId && x.PlatformId == normalizedPlatform,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                WorkspaceCountdownTimerPlatformTrigger created = new()
                {
                    Id = trigger.Id == Guid.Empty ? Guid.CreateVersion7() : trigger.Id,
                    WorkspaceId = trigger.WorkspaceId,
                    TimerId = trigger.TimerId,
                    PlatformId = normalizedPlatform,
                    IsEnabled = trigger.IsEnabled,
                    ConfigJson = trigger.ConfigJson,
                    UpdatedAtUtc = trigger.UpdatedAtUtc,
                };
                _ = db.WorkspaceCountdownTimerPlatformTriggers.Add(created);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return created;
            }

            existing.IsEnabled = trigger.IsEnabled;
            existing.ConfigJson = trigger.ConfigJson;
            existing.UpdatedAtUtc = trigger.UpdatedAtUtc;
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask<bool> DeletePlatformTriggerAsync(
        Guid workspaceId,
        Guid timerId,
        string platformId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCountdownTimerPlatformTrigger? existing = await db.WorkspaceCountdownTimerPlatformTriggers
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.WorkspaceId == workspaceId && x.TimerId == timerId && x.PlatformId == normalizedPlatform,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            _ = db.WorkspaceCountdownTimerPlatformTriggers.Remove(existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceCountdownTimerHistoryEntry> rows = await db.WorkspaceCountdownTimerHistoryEntries
                .Where(x => x.WorkspaceId == workspaceId && x.TimerId == timerId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. rows.OrderByDescending(static x => x.TimestampUtc).ThenByDescending(static x => x.Id).Take(limit)];
        }
    }

    /// <inheritdoc />
    public async ValueTask AddHistoryEntryAsync(
        WorkspaceCountdownTimerHistoryEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCountdownTimerHistoryEntry created = new()
            {
                Id = entry.Id == Guid.Empty ? Guid.CreateVersion7() : entry.Id,
                WorkspaceId = entry.WorkspaceId,
                TimerId = entry.TimerId,
                TimestampUtc = entry.TimestampUtc,
                Origin = entry.Origin,
                ExternalAppName = entry.ExternalAppName,
                ViewerName = entry.ViewerName,
                EventType = entry.EventType,
                EventDescription = entry.EventDescription,
                RawAmount = entry.RawAmount,
                RawCurrency = entry.RawCurrency,
                AppliedDeltaSeconds = entry.AppliedDeltaSeconds,
                WasBuffered = entry.WasBuffered,
                WasClamped = entry.WasClamped,
            };
            _ = db.WorkspaceCountdownTimerHistoryEntries.Add(created);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<int> DeleteHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceCountdownTimerHistoryEntries
                .Where(x => x.WorkspaceId == workspaceId && x.TimerId == timerId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
