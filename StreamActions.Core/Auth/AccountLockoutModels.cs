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

namespace StreamActions.Core.Auth;

/// <summary>
/// Configures account lockout thresholds, backoff bounds, and failure window decay for panel authentication attempts.
/// </summary>
/// <param name="Threshold">The number of consecutive failed attempts required before locking the account.</param>
/// <param name="BaseSeconds">The initial lockout duration in seconds applied when <paramref name="Threshold"/> is reached.</param>
/// <param name="MaxSeconds">The maximum capped lockout duration in seconds for repeated lockouts.</param>
/// <param name="FailureWindowMinutes">The sliding window in minutes after which prior failed attempts decay and reset.</param>
public sealed record AccountLockoutPolicy(
    int Threshold = 5,
    int BaseSeconds = 60,
    int MaxSeconds = 3600,
    int FailureWindowMinutes = 1440);

/// <summary>
/// Represents the persisted lockout state returned after evaluating or recording a failed authentication attempt.
/// </summary>
/// <param name="IsLockedOut">Whether the account is currently locked out at evaluation time.</param>
/// <param name="FailedAttemptCount">The current count of failed authentication attempts in the active failure window.</param>
/// <param name="LockedOutUntilUtc">The optional UTC timestamp when the active lockout expires.</param>
/// <param name="RetryAfterSeconds">The remaining whole seconds before another authentication attempt may proceed, or <c>0</c> when unlocked.</param>
public sealed record AccountLockoutState(
    bool IsLockedOut,
    int FailedAttemptCount,
    DateTimeOffset? LockedOutUntilUtc,
    int RetryAfterSeconds);
