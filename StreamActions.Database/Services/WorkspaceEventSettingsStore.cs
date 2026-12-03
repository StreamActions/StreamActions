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
using StreamActions.Core.Events;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IWorkspaceEventSettingsStore"/>.
/// </summary>
public sealed class WorkspaceEventSettingsStore : IWorkspaceEventSettingsStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Time provider used for update timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceEventSettingsStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public WorkspaceEventSettingsStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceEventSettings> GetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceEventSettings? settings = await db.WorkspaceEventSettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return settings ?? new WorkspaceEventSettings
            {
                WorkspaceId = workspaceId,
                UpdatedAtUtc = this._timeProvider.GetUtcNow(),
            };
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceEventSettings> UpsertAsync(
        WorkspaceEventSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceEventSettings? existing = await db.WorkspaceEventSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == settings.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                settings.PreAirReviewCategoriesJson = string.IsNullOrWhiteSpace(settings.PreAirReviewCategoriesJson)
                    ? "[]"
                    : settings.PreAirReviewCategoriesJson;
                settings.UpdatedAtUtc = now;

                _ = db.WorkspaceEventSettings.Add(settings);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return settings;
            }

            existing.GiftSubAnnouncementMode = settings.GiftSubAnnouncementMode;
            existing.GiftSubDebounceSeconds = settings.GiftSubDebounceSeconds;
            existing.DefaultChatSyncMode = settings.DefaultChatSyncMode;
            existing.StreamOfflinePolicy = settings.StreamOfflinePolicy;
            existing.PreAirReviewEnabled = settings.PreAirReviewEnabled;
            existing.PreAirReviewDelaySeconds = settings.PreAirReviewDelaySeconds;
            existing.PreAirReviewCategoriesJson = string.IsNullOrWhiteSpace(settings.PreAirReviewCategoriesJson)
                ? "[]"
                : settings.PreAirReviewCategoriesJson;
            existing.ModerationHoldTtlSeconds = settings.ModerationHoldTtlSeconds;
            existing.EventReplayDeduplicationTtlMinutes = settings.EventReplayDeduplicationTtlMinutes;
            existing.AutoShoutoutOnRaidEnabled = settings.AutoShoutoutOnRaidEnabled;
            existing.AutoShoutoutMinRaidViewers = settings.AutoShoutoutMinRaidViewers;
            existing.AutoShoutoutMessageTemplate = settings.AutoShoutoutMessageTemplate;
            existing.LurkSuppressMentions = settings.LurkSuppressMentions;
            existing.LurkExcludeFromRandomChatter = settings.LurkExcludeFromRandomChatter;
            existing.LurkMessageTemplate = settings.LurkMessageTemplate;
            existing.UnlurkMessageTemplate = settings.UnlurkMessageTemplate;
            existing.TriggerClipOnRaidShoutout = settings.TriggerClipOnRaidShoutout;
            existing.UpdatedAtUtc = now;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }
}
