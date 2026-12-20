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

using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;

namespace StreamActions.Core.Timers;

/// <summary>
/// Manages multi-instance workspace countdown timers, live zero-crossing evaluation, cumulative caps,
/// smart stream-session buffering, per-platform trigger evaluation, and trigger history logs.
/// </summary>
public interface ICountdownTimerService
{
    /// <summary>
    /// Raised whenever a countdown timer state, configuration, trigger rule, or history log changes.
    /// </summary>
    event EventHandler<CountdownTimerChangedEventArgs>? TimerChanged;

    /// <summary>
    /// Creates a new named countdown timer within a workspace.
    /// </summary>
    /// <param name="request">The timer creation request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="WorkspaceCountdownTimer"/>.</returns>
    ValueTask<WorkspaceCountdownTimer> CreateTimerAsync(
        CreateCountdownTimerRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates configuration settings for an existing countdown timer.
    /// </summary>
    /// <param name="request">The timer update request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceCountdownTimer"/>.</returns>
    ValueTask<WorkspaceCountdownTimer> UpdateTimerAsync(
        UpdateCountdownTimerRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a countdown timer from a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteTimerAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists live snapshots for all countdown timers configured in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="CountdownTimerSnapshot"/> values.</returns>
    ValueTask<IReadOnlyList<CountdownTimerSnapshot>> ListTimersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a live snapshot for a timer identified by name or slug within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="nameOrSlug">The timer name or slug.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="CountdownTimerSnapshot"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<CountdownTimerSnapshot?> GetTimerAsync(
        Guid workspaceId,
        string nameOrSlug,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a live snapshot for a timer identified by <paramref name="timerId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="CountdownTimerSnapshot"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<CountdownTimerSnapshot?> GetTimerByIdAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts or resumes a countdown timer, applying any eligible pre-stream buffered triggers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="CountdownTimerSnapshot"/>.</returns>
    ValueTask<CountdownTimerSnapshot> StartAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pauses a running countdown timer, anchoring its remaining duration.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="CountdownTimerSnapshot"/>.</returns>
    ValueTask<CountdownTimerSnapshot> PauseAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resets a countdown timer back to <see cref="WorkspaceCountdownTimer.InitialDurationSeconds"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="CountdownTimerSnapshot"/>.</returns>
    ValueTask<CountdownTimerSnapshot> ResetAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Manually adds or subtracts seconds on a countdown timer and logs the adjustment.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="deltaSeconds">The signed duration delta in seconds.</param>
    /// <param name="actorName">Optional operator display name.</param>
    /// <param name="description">Optional adjustment description.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CountdownTimerTriggerOutcome"/> describing the applied adjustment.</returns>
    ValueTask<CountdownTimerTriggerOutcome> AdjustManualDurationAsync(
        Guid workspaceId,
        Guid timerId,
        long deltaSeconds,
        string? actorName = null,
        string? description = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all configured per-platform trigger rules for <paramref name="timerId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="CountdownTimerPlatformTriggerSummary"/> items.</returns>
    ValueTask<IReadOnlyList<CountdownTimerPlatformTriggerSummary>> GetPlatformTriggersAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates a per-platform or third-party trigger rule matrix on a countdown timer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="platformId">The platform or integration identifier.</param>
    /// <param name="isEnabled">Whether triggers from this platform are enabled.</param>
    /// <param name="config">The trigger configuration matrix.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="CountdownTimerPlatformTriggerSummary"/>.</returns>
    ValueTask<CountdownTimerPlatformTriggerSummary> UpsertPlatformTriggerAsync(
        Guid workspaceId,
        Guid timerId,
        string platformId,
        bool isEnabled,
        CountdownTimerPlatformTriggerConfig config,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a per-platform trigger rule from a countdown timer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="platformId">The platform identifier to remove.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if removed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeletePlatformTriggerAsync(
        Guid workspaceId,
        Guid timerId,
        string platformId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves recorded trigger history entries for <paramref name="timerId"/> ordered newest first.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="limit">Maximum number of history entries to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceCountdownTimerHistoryEntry"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetTriggerHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        int limit = 200,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Explicitly deletes all persisted trigger history entries for <paramref name="timerId"/> and clears any current session pre-stream buffer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of deleted history entries.</returns>
    ValueTask<int> DeleteTriggerHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies an external HTTP API trigger request targeting a workspace timer by slug.
    /// </summary>
    /// <param name="request">The external trigger request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CountdownTimerTriggerOutcome"/> describing whether the trigger succeeded, buffered, or failed.</returns>
    ValueTask<CountdownTimerTriggerOutcome> TriggerExternalAsync(
        ExternalCountdownTimerTriggerRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to extend a countdown timer in response to a loyalty store redemption.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerSlug">The target timer slug.</param>
    /// <param name="increaseDuration">The positive duration to add.</param>
    /// <param name="platformId">The redeeming viewer's platform identifier.</param>
    /// <param name="platformUserId">The redeeming viewer's user identifier.</param>
    /// <param name="displayName">The redeeming viewer's display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CountdownTimerIncreaseResult"/> indicating acceptance or rejection.</returns>
    ValueTask<CountdownTimerIncreaseResult> TryIncreaseFromLoyaltyStoreAsync(
        Guid workspaceId,
        string timerSlug,
        TimeSpan increaseDuration,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates a channel point custom reward redemption against workspace timers with matching reward rules.
    /// </summary>
    /// <param name="redemption">The channel point redemption request event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ChannelPointRedemptionHandlerResult"/> indicating whether a timer handled and accepted the redemption.</returns>
    ValueTask<ChannelPointRedemptionHandlerResult> HandleChannelPointRedemptionAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates an inbound normalized platform event (follow, sub, resub, gift_sub, cheer, tip, stream.online, stream.offline) across all timers in the workspace.
    /// </summary>
    /// <param name="request">The normalized platform event trigger request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CountdownTimerPlatformEventBatchResult"/> summarizing all evaluated timers.</returns>
    ValueTask<CountdownTimerPlatformEventBatchResult> HandlePlatformEventAsync(
        CountdownTimerPlatformEventRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Advances any due zero-crossing latches, 30-minute pre-stream buffer expirations, and 30-minute offline grace expirations.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of timers that transitioned state.</returns>
    ValueTask<int> ProcessDueTransitionsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes the formatted display string for <paramref name="timer"/> at <paramref name="utcNow"/> (or current <see cref="TimeProvider"/> time).
    /// </summary>
    /// <param name="timer">The timer entity.</param>
    /// <param name="utcNow">Optional evaluation timestamp.</param>
    /// <returns>The formatted display text honoring zero-crossing mode and template placeholders.</returns>
    string FormatDisplay(WorkspaceCountdownTimer timer, DateTimeOffset? utcNow = null);
}
