/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
/// Evaluates, records, resets, and administratively lifts passwordless account lockouts for panel users.
/// </summary>
public interface IAccountLockoutService
{
    /// <summary>
    /// Performs a non-mutating check of the current lockout state for <paramref name="userId"/>.
    /// </summary>
    /// <param name="userId">The panel user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The current <see cref="AccountLockoutState"/>.</returns>
    ValueTask<AccountLockoutState> CheckLockoutAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically records a failed verification attempt for <paramref name="userId"/> using the configured instance lockout policy
    /// without revoking existing active panel sessions.
    /// </summary>
    /// <param name="userId">The panel user identifier.</param>
    /// <param name="reason">A short diagnostic reason identifying the failed verification factor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="AccountLockoutState"/>.</returns>
    ValueTask<AccountLockoutState> RecordFailureAsync(
        Guid userId,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears persisted failed attempt counters and any expired or active lockout after successful authentication verification.
    /// </summary>
    /// <param name="userId">The panel user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reset operation.</returns>
    ValueTask ResetOnSuccessAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Administratively lifts an account lockout and resets failure counters for <paramref name="targetUserId"/> without wiping MFA credentials.
    /// </summary>
    /// <param name="targetUserId">The target panel user identifier.</param>
    /// <param name="actorUserId">The optional actor user identifier initiating the lift.</param>
    /// <param name="source">The source surface initiating the lift (for example, <c>AdminAuth</c>, <c>ConsoleBootstrapRecovery</c>, or <c>DaemonCli</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an existing user's lockout state was cleared; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> LiftLockoutAsync(
        Guid targetUserId,
        Guid? actorUserId,
        string source,
        CancellationToken cancellationToken = default);
}
