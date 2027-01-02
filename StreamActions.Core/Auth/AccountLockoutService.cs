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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Workspaces;

namespace StreamActions.Core.Auth;

/// <summary>
/// Default implementation of <see cref="IAccountLockoutService"/> applying capped exponential backoff
/// from <see cref="InstanceSettings"/> while preserving active panel sessions.
/// </summary>
public sealed partial class AccountLockoutService : IAccountLockoutService
{
    /// <summary>
    /// The panel user store providing atomic lockout persistence.
    /// </summary>
    private readonly IPanelUserStore _panelUserStore;

    /// <summary>
    /// The instance settings service supplying configurable lockout thresholds and backoff windows.
    /// </summary>
    private readonly IInstanceSettingsService _instanceSettingsService;

    /// <summary>
    /// The time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// The logger receiving structured account lockout security events.
    /// </summary>
    private readonly ILogger<AccountLockoutService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountLockoutService"/> class.
    /// </summary>
    /// <param name="panelUserStore">The panel user store.</param>
    /// <param name="instanceSettingsService">The instance settings service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    public AccountLockoutService(
        IPanelUserStore panelUserStore,
        IInstanceSettingsService instanceSettingsService,
        TimeProvider? timeProvider = null,
        ILogger<AccountLockoutService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(panelUserStore);
        ArgumentNullException.ThrowIfNull(instanceSettingsService);

        this._panelUserStore = panelUserStore;
        this._instanceSettingsService = instanceSettingsService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<AccountLockoutService>.Instance;
    }

    /// <inheritdoc/>
    public async ValueTask<AccountLockoutState> CheckLockoutAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return new AccountLockoutState(false, 0, null, 0);
        }

        PanelUser? user = await this._panelUserStore
            .GetByIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return new AccountLockoutState(false, 0, null, 0);
        }

        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        if (user.LockedOutUntilUtc.HasValue && user.LockedOutUntilUtc.Value > nowUtc)
        {
            int retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((user.LockedOutUntilUtc.Value - nowUtc).TotalSeconds));
            return new AccountLockoutState(
                IsLockedOut: true,
                FailedAttemptCount: user.FailedAuthAttemptCount,
                LockedOutUntilUtc: user.LockedOutUntilUtc,
                RetryAfterSeconds: retryAfterSeconds);
        }

        return new AccountLockoutState(
            IsLockedOut: false,
            FailedAttemptCount: user.FailedAuthAttemptCount,
            LockedOutUntilUtc: null,
            RetryAfterSeconds: 0);
    }

    /// <inheritdoc/>
    public async ValueTask<AccountLockoutState> RecordFailureAsync(
        Guid userId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return new AccountLockoutState(false, 0, null, 0);
        }

        string safeReason = string.IsNullOrWhiteSpace(reason) ? "unspecified" : reason.Trim();
        InstanceSettings settings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);

        AccountLockoutPolicy policy = new(
            Threshold: settings.AccountLockoutThreshold,
            BaseSeconds: settings.AccountLockoutBaseSeconds,
            MaxSeconds: settings.AccountLockoutMaxSeconds,
            FailureWindowMinutes: settings.AccountLockoutFailureWindowMinutes);

        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        AccountLockoutState state = await this._panelUserStore
            .RecordFailedAuthAttemptAsync(userId, nowUtc, policy, cancellationToken)
            .ConfigureAwait(false);

        if (state.IsLockedOut)
        {
            LogAccountLockedOut(
                this._logger,
                userId,
                safeReason,
                state.FailedAttemptCount,
                state.RetryAfterSeconds,
                state.LockedOutUntilUtc);
        }
        else
        {
            LogFailedAuthAttempt(
                this._logger,
                userId,
                safeReason,
                state.FailedAttemptCount);
        }

        return state;
    }

    /// <inheritdoc/>
    public async ValueTask ResetOnSuccessAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return;
        }

        _ = await this._panelUserStore
            .ClearLockoutAsync(userId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<bool> LiftLockoutAsync(
        Guid targetUserId,
        Guid? actorUserId,
        string source,
        CancellationToken cancellationToken = default)
    {
        if (targetUserId == Guid.Empty)
        {
            return false;
        }

        string safeSource = string.IsNullOrWhiteSpace(source) ? "unknown" : source.Trim();
        bool cleared = await this._panelUserStore
            .ClearLockoutAsync(targetUserId, cancellationToken)
            .ConfigureAwait(false);

        if (cleared)
        {
            LogAccountLockoutLifted(this._logger, targetUserId, actorUserId, safeSource);
        }

        return cleared;
    }

    /// <summary>
    /// Logs a warning when repeated failed verification attempts lock a panel account.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="userId">The locked panel user identifier.</param>
    /// <param name="reason">The failed verification factor reason.</param>
    /// <param name="failedAttemptCount">The total failed attempt count within the active window.</param>
    /// <param name="retryAfterSeconds">The remaining lockout delay in seconds.</param>
    /// <param name="lockedOutUntilUtc">The UTC timestamp when the lockout expires.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Panel account {UserId} is locked out after {FailedAttemptCount} failed attempt(s) ({Reason}); retry after {RetryAfterSeconds}s (until {LockedOutUntilUtc}).")]
    private static partial void LogAccountLockedOut(
        ILogger logger,
        Guid userId,
        string reason,
        int failedAttemptCount,
        int retryAfterSeconds,
        DateTimeOffset? lockedOutUntilUtc);

    /// <summary>
    /// Logs an informational event when a failed verification attempt is recorded without locking the account.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="userId">The panel user identifier.</param>
    /// <param name="reason">The failed verification factor reason.</param>
    /// <param name="failedAttemptCount">The total failed attempt count within the active window.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Recorded failed verification attempt {FailedAttemptCount} for panel account {UserId} ({Reason}).")]
    private static partial void LogFailedAuthAttempt(
        ILogger logger,
        Guid userId,
        string reason,
        int failedAttemptCount);

    /// <summary>
    /// Logs an informational security event when an account lockout is administratively lifted.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="targetUserId">The unlocked target panel user identifier.</param>
    /// <param name="actorUserId">The optional actor user identifier performing the lift.</param>
    /// <param name="source">The surface that initiated the lift.</param>
    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "Account lockout lifted for panel user {TargetUserId} by actor {ActorUserId} via {Source}.")]
    private static partial void LogAccountLockoutLifted(
        ILogger logger,
        Guid targetUserId,
        Guid? actorUserId,
        string source);
}
