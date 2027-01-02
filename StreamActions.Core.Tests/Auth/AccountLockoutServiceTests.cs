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

using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Workspaces;
using Xunit;

namespace StreamActions.Core.Tests.Auth;

/// <summary>
/// Unit tests for <see cref="AccountLockoutService"/> and <see cref="ServerBootstrapOptions"/> defaults.
/// </summary>
public sealed class AccountLockoutServiceTests
{
    #region CheckLockoutAsync

    /// <summary>
    /// Verifies that <see cref="AccountLockoutService.CheckLockoutAsync"/> evaluates active, expired, and missing users without mutating store state.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "CheckLockoutAsync")]
    public async Task CheckLockoutAsyncWhenActiveExpiredOrMissingReturnsExpectedStateWithoutMutation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        PanelUser user = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Operator",
            FailedAuthAttemptCount = 5,
            LockedOutUntilUtc = now.AddSeconds(75),
        };
        RecordingPanelUserStore store = new(user);
        AccountLockoutService service = new(store, new FixedInstanceSettingsService(new InstanceSettings()), timeProvider);

        AccountLockoutState active = await service.CheckLockoutAsync(user.Id, ct);
        _ = active.IsLockedOut.Should().BeTrue();
        _ = active.FailedAttemptCount.Should().Be(5);
        _ = active.RetryAfterSeconds.Should().Be(75);
        _ = active.LockedOutUntilUtc.Should().Be(now.AddSeconds(75));

        timeProvider.Advance(TimeSpan.FromSeconds(75));
        AccountLockoutState expired = await service.CheckLockoutAsync(user.Id, ct);
        _ = expired.IsLockedOut.Should().BeFalse();
        _ = expired.RetryAfterSeconds.Should().Be(0);
        _ = expired.LockedOutUntilUtc.Should().BeNull();

        AccountLockoutState missing = await service.CheckLockoutAsync(Guid.NewGuid(), ct);
        _ = missing.IsLockedOut.Should().BeFalse();
        _ = missing.FailedAttemptCount.Should().Be(0);

        AccountLockoutState empty = await service.CheckLockoutAsync(Guid.Empty, ct);
        _ = empty.IsLockedOut.Should().BeFalse();

        _ = store.RecordCallCount.Should().Be(0);
        _ = store.ClearCallCount.Should().Be(0);
    }

    #endregion

    #region RecordFailureAsync

    /// <summary>
    /// Verifies that <see cref="AccountLockoutService.RecordFailureAsync"/> passes instance policy settings atomically
    /// and logs informational vs warning security events.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "RecordFailureAsync")]
    public async Task RecordFailureAsyncAppliesInstanceSettingsPolicyAndEmitsStructuredLogs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        InstanceSettings settings = new()
        {
            AccountLockoutThreshold = 3,
            AccountLockoutBaseSeconds = 60,
            AccountLockoutMaxSeconds = 3600,
            AccountLockoutFailureWindowMinutes = 1440,
        };
        PanelUser user = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Operator",
        };
        RecordingPanelUserStore store = new(user);
        RecordingLogger<AccountLockoutService> logger = new();
        AccountLockoutService service = new(store, new FixedInstanceSettingsService(settings), timeProvider, logger);

        AccountLockoutState first = await service.RecordFailureAsync(user.Id, "mfa_totp_failed", ct);
        _ = first.IsLockedOut.Should().BeFalse();
        _ = first.FailedAttemptCount.Should().Be(1);
        _ = store.LastPolicy.Should().Be(new AccountLockoutPolicy(3, 60, 3600, 1440));
        _ = logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Information && e.Message.Contains("mfa_totp_failed", StringComparison.Ordinal));

        _ = await service.RecordFailureAsync(user.Id, "mfa_totp_failed", ct);
        AccountLockoutState third = await service.RecordFailureAsync(user.Id, "mfa_totp_failed", ct);
        _ = third.IsLockedOut.Should().BeTrue();
        _ = third.RetryAfterSeconds.Should().Be(60);
        _ = logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("locked out", StringComparison.Ordinal));
    }

    #endregion

    #region ResetOnSuccessAsync and LiftLockoutAsync

    /// <summary>
    /// Verifies that <see cref="AccountLockoutService.ResetOnSuccessAsync"/> and <see cref="AccountLockoutService.LiftLockoutAsync"/>
    /// clear lockout state and that lifting emits an audit-friendly structured log event.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "LiftLockoutAsync")]
    public async Task ResetAndLiftLockoutAsyncClearStateAndLogLiftActorAndSource()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        Guid actorId = Guid.NewGuid();
        PanelUser user = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "Operator",
            FailedAuthAttemptCount = 5,
            LockedOutUntilUtc = now.AddMinutes(5),
        };
        RecordingPanelUserStore store = new(user);
        RecordingLogger<AccountLockoutService> logger = new();
        AccountLockoutService service = new(store, new FixedInstanceSettingsService(new InstanceSettings()), timeProvider, logger);

        bool lifted = await service.LiftLockoutAsync(user.Id, actorId, "AdminAuth", ct);
        _ = lifted.Should().BeTrue();
        _ = user.FailedAuthAttemptCount.Should().Be(0);
        _ = user.LockedOutUntilUtc.Should().BeNull();
        _ = logger.Entries.Should().ContainSingle(e =>
            e.Level == LogLevel.Information
            && e.Message.Contains("AdminAuth", StringComparison.Ordinal)
            && e.Message.Contains(actorId.ToString("D"), StringComparison.Ordinal));

        user.FailedAuthAttemptCount = 2;
        await service.ResetOnSuccessAsync(user.Id, ct);
        _ = user.FailedAuthAttemptCount.Should().Be(0);
        _ = store.ClearCallCount.Should().Be(2);
    }

    #endregion

    #region ServerBootstrapOptions

    /// <summary>
    /// Verifies that <see cref="BootstrapOptions.Server"/> initializes expected Kestrel hardening defaults.
    /// </summary>
    [Fact]
    [Trait("Member", "ServerBootstrapOptions")]
    public void ServerBootstrapOptionsDefaultsMatchHardenedKestrelLimits()
    {
        BootstrapOptions options = new();
        _ = options.Server.MaxRequestBodySizeBytes.Should().Be(32L * 1024L * 1024L);
        _ = options.Server.MaxConcurrentConnections.Should().Be(2000);
        _ = options.Server.MaxConcurrentUpgradedConnections.Should().Be(1000);
        _ = options.Server.RequestHeadersTimeoutSeconds.Should().Be(15);
        _ = options.Server.MaxRequestHeaderCount.Should().Be(64);
    }

    #endregion

    #region Test Doubles

    /// <summary>
    /// In-memory <see cref="IInstanceSettingsService"/> returning a fixed settings object.
    /// </summary>
    /// <param name="settings">The settings snapshot to return.</param>
    private sealed class FixedInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPanelUserStore"/> recording lockout operations for unit testing.
    /// </summary>
    /// <param name="user">The single tracked user.</param>
    private sealed class RecordingPanelUserStore(PanelUser user) : IPanelUserStore
    {
        /// <summary>
        /// Gets the number of calls to <see cref="RecordFailedAuthAttemptAsync"/>.
        /// </summary>
        public int RecordCallCount { get; private set; }

        /// <summary>
        /// Gets the number of calls to <see cref="ClearLockoutAsync"/>.
        /// </summary>
        public int ClearCallCount { get; private set; }

        /// <summary>
        /// Gets the most recent policy passed to <see cref="RecordFailedAuthAttemptAsync"/>.
        /// </summary>
        public AccountLockoutPolicy? LastPolicy { get; private set; }

        /// <inheritdoc/>
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(user.IsRoot);

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(userId == user.Id ? user : null);

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>([user]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        /// <inheritdoc/>
        public ValueTask<PanelUser> CreateUserAsync(PanelUser newUser, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser updated, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(
            Guid userId,
            DateTimeOffset nowUtc,
            AccountLockoutPolicy policy,
            CancellationToken cancellationToken = default)
        {
            this.RecordCallCount++;
            this.LastPolicy = policy;
            user.FailedAuthAttemptCount++;
            user.LastFailedAuthAtUtc = nowUtc;
            if (user.FailedAuthAttemptCount >= policy.Threshold)
            {
                user.LockedOutUntilUtc = nowUtc.AddSeconds(policy.BaseSeconds);
                return ValueTask.FromResult(new AccountLockoutState(true, user.FailedAuthAttemptCount, user.LockedOutUntilUtc, policy.BaseSeconds));
            }

            return ValueTask.FromResult(new AccountLockoutState(false, user.FailedAuthAttemptCount, null, 0));
        }

        /// <inheritdoc/>
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            this.ClearCallCount++;
            bool hadState = user.FailedAuthAttemptCount != 0 || user.LockedOutUntilUtc.HasValue || user.LastFailedAuthAtUtc.HasValue;
            user.FailedAuthAttemptCount = 0;
            user.LastFailedAuthAtUtc = null;
            user.LockedOutUntilUtc = null;
            return ValueTask.FromResult(hadState);
        }
    }

    /// <summary>
    /// Captures structured log entries for assertions.
    /// </summary>
    /// <typeparam name="T">The logger category type.</typeparam>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        /// <summary>
        /// Gets the captured log entries.
        /// </summary>
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            this.Entries.Add((logLevel, formatter(state, exception)));
    }

    #endregion
}
