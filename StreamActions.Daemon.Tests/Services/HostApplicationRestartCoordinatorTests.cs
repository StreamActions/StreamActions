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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Daemon.Services;
using Xunit;

namespace StreamActions.Daemon.Tests.Services;

public sealed class HostApplicationRestartCoordinatorTests
{
    #region RequestGracefulRestartAsync
    [Fact]
    [Trait("Member", "RequestGracefulRestartAsync")]
    public async Task RequestGracefulRestartAsync_MarksRequestedAndInvokesStopApplicationOnceAfterDelay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubHostApplicationLifetime lifetime = new();
        HostApplicationRestartCoordinator coordinator = new(
            lifetime,
            NullLogger<HostApplicationRestartCoordinator>.Instance,
            TimeSpan.FromMilliseconds(15));

        _ = coordinator.IsRestartRequested.Should().BeFalse();

        await coordinator.RequestGracefulRestartAsync("Plugin staged", ct);
        await coordinator.RequestGracefulRestartAsync("Duplicate call", ct);

        _ = coordinator.IsRestartRequested.Should().BeTrue();
        await lifetime.StopSignal.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = lifetime.StopCallCount.Should().Be(1);
    }
    #endregion

    private sealed class StubHostApplicationLifetime : IHostApplicationLifetime
    {
        private readonly TaskCompletionSource _stopTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _stopCount;

        public Task StopSignal => this._stopTcs.Task;

        public int StopCallCount => Volatile.Read(ref this._stopCount);

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
            _ = Interlocked.Increment(ref this._stopCount);
            _ = this._stopTcs.TrySetResult();
        }
    }
}
