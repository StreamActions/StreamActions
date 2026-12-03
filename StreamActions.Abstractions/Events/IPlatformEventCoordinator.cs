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

using StreamActions.Abstractions.Overlays;

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Represents the outcome of processing a <see cref="NormalizedPlatformEvent"/> through <see cref="IPlatformEventCoordinator"/>.
/// </summary>
/// <param name="Accepted">Whether the event passed deduplication, moderation screening, and permission checks.</param>
/// <param name="IsDuplicateReplay">Whether the event was dropped immediately as a replay duplicate.</param>
/// <param name="WasBlockedByPermission">Whether routine and presentation execution were blocked because the actor has an explicit deny for <c>action.run_command</c>.</param>
/// <param name="WasHeldForModeration">Whether the announcement payload failed moderation screening and was routed to fail-closed moderation hold.</param>
/// <param name="WasDropped">Whether the event or announcement was immediately dropped (for example, replay duplicate or follow alert during active burst shield).</param>
/// <param name="WasDebounced">Whether announcement presentation was buffered in a sliding debounce window (for example, gift subscription aggregation).</param>
/// <param name="AnnouncementItemId">Optional announcement queue item identifier created during processing.</param>
/// <param name="AnnouncementStatus">Optional resulting announcement queue item status.</param>
/// <param name="Reason">Optional diagnostic reason explaining why the event was dropped, held, or blocked.</param>
public sealed record PlatformEventProcessingResult(
    bool Accepted,
    bool IsDuplicateReplay = false,
    bool WasBlockedByPermission = false,
    bool WasHeldForModeration = false,
    bool WasDropped = false,
    bool WasDebounced = false,
    Guid? AnnouncementItemId = null,
    AnnouncementItemStatus? AnnouncementStatus = null,
    string? Reason = null);

/// <summary>
/// Coordinates inbound platform events through replay deduplication, ledger-immediate hooks, mandatory alert moderation screening, actor permission checks, gift-sub debouncing, and announcement queuing.
/// </summary>
public interface IPlatformEventCoordinator
{
    /// <summary>
    /// Processes a normalized inbound platform event through the unified event pipeline.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PlatformEventProcessingResult"/> summarizing the processing outcome.</returns>
    ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default);
}
