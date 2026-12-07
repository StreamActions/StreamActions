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

namespace StreamActions.Core.Engagement;

/// <summary>
/// Captures the updated auto-close timer state resulting from a Lock-pause or Unlock-resume transition.
/// </summary>
/// <param name="ClosesAtUtc">The active UTC auto-close timestamp, or <see langword="null"/> when paused or unconfigured.</param>
/// <param name="PausedRemainingSeconds">The remaining countdown seconds preserved while locked, or <see langword="null"/> when active or unconfigured.</param>
public sealed record EngagementTimerPauseState(
    DateTimeOffset? ClosesAtUtc,
    int? PausedRemainingSeconds);

/// <summary>
/// Provides shared lifecycle transition validation (<c>Draft -&gt; Open &lt;-&gt; Locked -&gt; Closed</c>)
/// and Lock-pausable <c>ClosesAtUtc</c> countdown helpers for multi-instance engagement features.
/// </summary>
public static class EngagementLifecycleHelper
{
    /// <summary>
    /// Determines whether transitioning from <paramref name="currentStatus"/> to <paramref name="targetStatus"/> is valid.
    /// </summary>
    /// <param name="currentStatus">The current lifecycle status.</param>
    /// <param name="targetStatus">The desired target lifecycle status.</param>
    /// <returns><see langword="true"/> if the transition is permitted; otherwise, <see langword="false"/>.</returns>
    public static bool CanTransition(EngagementInstanceStatus currentStatus, EngagementInstanceStatus targetStatus) =>
        (currentStatus, targetStatus) switch
        {
            (EngagementInstanceStatus.Draft, EngagementInstanceStatus.Open) => true,
            (EngagementInstanceStatus.Open, EngagementInstanceStatus.Locked) => true,
            (EngagementInstanceStatus.Open, EngagementInstanceStatus.Closed) => true,
            (EngagementInstanceStatus.Locked, EngagementInstanceStatus.Open) => true,
            (EngagementInstanceStatus.Locked, EngagementInstanceStatus.Closed) => true,
            _ => false,
        };

    /// <summary>
    /// Validates that transitioning from <paramref name="currentStatus"/> to <paramref name="targetStatus"/> is permitted,
    /// throwing <see cref="InvalidOperationException"/> otherwise.
    /// </summary>
    /// <param name="currentStatus">The current lifecycle status.</param>
    /// <param name="targetStatus">The desired target lifecycle status.</param>
    /// <exception cref="InvalidOperationException">Thrown when the transition is invalid.</exception>
    public static void EnsureCanTransition(EngagementInstanceStatus currentStatus, EngagementInstanceStatus targetStatus)
    {
        if (!CanTransition(currentStatus, targetStatus))
        {
            throw new InvalidOperationException(
                $"Cannot transition engagement instance from {currentStatus} to {targetStatus}.");
        }
    }

    /// <summary>
    /// Captures the remaining seconds of an active <paramref name="closesAtUtc"/> countdown when locking an instance
    /// and clears <see cref="EngagementTimerPauseState.ClosesAtUtc"/>.
    /// </summary>
    /// <param name="closesAtUtc">The active UTC auto-close deadline prior to locking, if any.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <returns>An <see cref="EngagementTimerPauseState"/> with <c>ClosesAtUtc = null</c> and captured <c>PausedRemainingSeconds</c>.</returns>
    public static EngagementTimerPauseState PauseOnLock(
        DateTimeOffset? closesAtUtc,
        TimeProvider? timeProvider = null) =>
        PauseOnLock(closesAtUtc, (timeProvider ?? TimeProvider.System).GetUtcNow());

    /// <summary>
    /// Captures the remaining seconds of an active <paramref name="closesAtUtc"/> countdown at <paramref name="utcNow"/>
    /// and clears <see cref="EngagementTimerPauseState.ClosesAtUtc"/>.
    /// </summary>
    /// <param name="closesAtUtc">The active UTC auto-close deadline prior to locking, if any.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>An <see cref="EngagementTimerPauseState"/> with <c>ClosesAtUtc = null</c> and captured <c>PausedRemainingSeconds</c>.</returns>
    public static EngagementTimerPauseState PauseOnLock(
        DateTimeOffset? closesAtUtc,
        DateTimeOffset utcNow)
    {
        if (!closesAtUtc.HasValue)
        {
            return new EngagementTimerPauseState(ClosesAtUtc: null, PausedRemainingSeconds: null);
        }

        TimeSpan remaining = closesAtUtc.Value - utcNow;
        if (remaining <= TimeSpan.Zero)
        {
            return new EngagementTimerPauseState(ClosesAtUtc: null, PausedRemainingSeconds: 0);
        }

        double ceilingSeconds = Math.Ceiling(remaining.TotalSeconds);
        int remainingSeconds = ceilingSeconds >= int.MaxValue
            ? int.MaxValue
            : (int)ceilingSeconds;

        return new EngagementTimerPauseState(ClosesAtUtc: null, PausedRemainingSeconds: remainingSeconds);
    }

    /// <summary>
    /// Restores an auto-close deadline from <paramref name="pausedRemainingSeconds"/> when unlocking a locked instance
    /// and clears <see cref="EngagementTimerPauseState.PausedRemainingSeconds"/>.
    /// </summary>
    /// <param name="pausedRemainingSeconds">The remaining countdown seconds captured during locking, if any.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <returns>An <see cref="EngagementTimerPauseState"/> with the resumed <c>ClosesAtUtc</c> and <c>PausedRemainingSeconds = null</c>.</returns>
    public static EngagementTimerPauseState ResumeOnUnlock(
        int? pausedRemainingSeconds,
        TimeProvider? timeProvider = null) =>
        ResumeOnUnlock(pausedRemainingSeconds, (timeProvider ?? TimeProvider.System).GetUtcNow());

    /// <summary>
    /// Restores an auto-close deadline from <paramref name="pausedRemainingSeconds"/> at <paramref name="utcNow"/>
    /// and clears <see cref="EngagementTimerPauseState.PausedRemainingSeconds"/>.
    /// </summary>
    /// <param name="pausedRemainingSeconds">The remaining countdown seconds captured during locking, if any.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>An <see cref="EngagementTimerPauseState"/> with the resumed <c>ClosesAtUtc</c> and <c>PausedRemainingSeconds = null</c>.</returns>
    public static EngagementTimerPauseState ResumeOnUnlock(
        int? pausedRemainingSeconds,
        DateTimeOffset utcNow)
    {
        if (!pausedRemainingSeconds.HasValue)
        {
            return new EngagementTimerPauseState(ClosesAtUtc: null, PausedRemainingSeconds: null);
        }

        int clampedSeconds = Math.Max(0, pausedRemainingSeconds.Value);
        return new EngagementTimerPauseState(
            ClosesAtUtc: utcNow.AddSeconds(clampedSeconds),
            PausedRemainingSeconds: null);
    }
}
