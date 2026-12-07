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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Queues;

/// <summary>
/// <see cref="IEngagementAutoCloseParticipant"/> sending one-time <see cref="WorkspaceViewerQueue.WarningBeforeCloseSeconds"/>
/// warnings and closing expired <see cref="EngagementInstanceStatus.Open"/> viewer queues via <see cref="IEngagementAnnouncementDispatcher"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ViewerQueueAutoCloseParticipant"/> class.
/// </para>
/// </remarks>
/// <param name="queueStore">Optional viewer queue store.</param>
/// <param name="queueService">Optional viewer queue service used to close expired queues.</param>
/// <param name="announcementDispatcher">Optional engagement announcement dispatcher.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class ViewerQueueAutoCloseParticipant(
    IViewerQueueStore? queueStore = null,
    IViewerQueueService? queueService = null,
    IEngagementAnnouncementDispatcher? announcementDispatcher = null) : IEngagementAutoCloseParticipant
{
    /// <summary>
    /// Optional viewer queue persistence store.
    /// </summary>
    private readonly IViewerQueueStore? _queueStore = queueStore;

    /// <summary>
    /// Optional viewer queue service used to close expired queues.
    /// </summary>
    private readonly IViewerQueueService? _queueService = queueService;

    /// <summary>
    /// Optional announcement dispatcher scoped to <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>.
    /// </summary>
    private readonly IEngagementAnnouncementDispatcher? _announcementDispatcher = announcementDispatcher;

    /// <inheritdoc/>
    public async ValueTask<int> ProcessTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (this._queueStore is null)
        {
            return 0;
        }

        IReadOnlyList<WorkspaceViewerQueue> candidates = await this._queueStore
            .GetOpenQueuesWithDueTimersAsync(utcNow, cancellationToken)
            .ConfigureAwait(false);

        int processed = 0;

        foreach (WorkspaceViewerQueue queue in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (queue.Status != EngagementInstanceStatus.Open || !queue.ClosesAtUtc.HasValue)
            {
                continue;
            }

            EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(queue.EligibilityRulesJson);
            DateTimeOffset closesAtUtc = queue.ClosesAtUtc.Value;

            if (closesAtUtc <= utcNow)
            {
                if (this._queueService is not null)
                {
                    _ = await this._queueService
                        .CloseAsync(queue.WorkspaceId, queue.Id, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    queue.Status = EngagementInstanceStatus.Closed;
                    queue.IsPrimary = false;
                    queue.ClosesAtUtc = null;
                    queue.PausedRemainingSeconds = null;
                    queue.ClosedAtUtc = utcNow;
                    queue.UpdatedAtUtc = utcNow;
                    _ = await this._queueStore.UpsertQueueAsync(queue, cancellationToken).ConfigureAwait(false);
                }

                if (queue.AnnounceOnAutoClose && this._announcementDispatcher is not null)
                {
                    _ = await this._announcementDispatcher
                        .DispatchClosedAsync(
                            queue.WorkspaceId,
                            EngagementFeatureType.Queue,
                            queue.Title,
                            rules.AllowedPlatformIds,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                processed++;
                continue;
            }

            if (queue.WarningBeforeCloseSeconds is > 0 && !queue.CloseWarningSentAtUtc.HasValue)
            {
                TimeSpan remaining = closesAtUtc - utcNow;
                if (remaining > TimeSpan.Zero && remaining <= TimeSpan.FromSeconds(queue.WarningBeforeCloseSeconds.Value))
                {
                    queue.CloseWarningSentAtUtc = utcNow;
                    queue.UpdatedAtUtc = utcNow;
                    _ = await this._queueStore.UpsertQueueAsync(queue, cancellationToken).ConfigureAwait(false);

                    if (this._announcementDispatcher is not null)
                    {
                        _ = await this._announcementDispatcher
                            .DispatchAutoCloseWarningAsync(
                                queue.WorkspaceId,
                                EngagementFeatureType.Queue,
                                queue.Title,
                                remaining,
                                rules.AllowedPlatformIds,
                                cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }

                    processed++;
                }
            }
        }

        return processed;
    }
}
