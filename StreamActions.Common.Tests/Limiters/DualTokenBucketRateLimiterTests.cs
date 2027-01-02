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

using StreamActions.Common.Limiters;

namespace StreamActions.Common.Tests.Limiters;

public sealed class DualTokenBucketRateLimiterTests
{
    #region Constructor

    [Fact]
    [Trait("Member", "Constructor")]
    public void Constructor_ThrowsArgumentNullException_WhenLocalBucketIsNull()
    {
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(1));

        Action act = () => _ = new DualTokenBucketRateLimiter(null!, globalBucket);

        _ = act.Should().Throw<ArgumentNullException>().WithParameterName("localBucket");
    }

    [Fact]
    [Trait("Member", "Constructor")]
    public void Constructor_ThrowsArgumentNullException_WhenGlobalBucketIsNull()
    {
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(1));

        Action act = () => _ = new DualTokenBucketRateLimiter(localBucket, null!);

        _ = act.Should().Throw<ArgumentNullException>().WithParameterName("globalBucket");
    }

    [Fact]
    [Trait("Member", "Constructor")]
    public void Constructor_InitializesProperties()
    {
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(1));
        using TokenBucketRateLimiter globalBucket = new(2, TimeSpan.FromSeconds(2));

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        _ = limiter.LocalBucket.Should().BeSameAs(localBucket);
        _ = limiter.GlobalBucket.Should().BeSameAs(globalBucket);
    }

    #endregion Constructor

    #region IsBothFull

    [Fact]
    [Trait("Member", "IsBothFull")]
    public void IsBothFull_ReturnsTrue_WhenBothAreFull()
    {
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10));
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10));

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        _ = limiter.IsBothFull.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "IsBothFull")]
    public void IsBothFull_ReturnsFalse_WhenLocalIsNotFull()
    {
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10));
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10));

        localBucket.UpdateRemaining(0);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        _ = limiter.IsBothFull.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "IsBothFull")]
    public void IsBothFull_ReturnsFalse_WhenGlobalIsNotFull()
    {
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10));
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10));

        globalBucket.UpdateRemaining(0);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        _ = limiter.IsBothFull.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "IsBothFull")]
    public void IsBothFull_ReturnsFalse_WhenNeitherAreFull()
    {
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10));
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10));

        localBucket.UpdateRemaining(0);
        globalBucket.UpdateRemaining(0);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        _ = limiter.IsBothFull.Should().BeFalse();
    }

    #endregion IsBothFull

    #region WaitForRateLimit

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ReturnsTrue_WhenBothTokensAcquired()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        bool result = await limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken).ConfigureAwait(true);

        _ = result.Should().BeTrue();
        _ = localBucket.Remaining.Should().Be(0);
        _ = globalBucket.Remaining.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ReturnsFalseAndReturnsToken_WhenLocalTimesOut()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);

        localBucket.UpdateRemaining(0);
        localBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Task<bool> waitTask = limiter.WaitForRateLimit(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        bool result = await waitTask.ConfigureAwait(true);

        _ = result.Should().BeFalse();
        _ = globalBucket.Remaining.Should().Be(1); // Token should be returned
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ReturnsFalseAndReturnsToken_WhenGlobalTimesOut()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);

        globalBucket.UpdateRemaining(0);
        globalBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Task<bool> waitTask = limiter.WaitForRateLimit(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        bool result = await waitTask.ConfigureAwait(true);

        _ = result.Should().BeFalse();
        _ = localBucket.Remaining.Should().Be(1); // Token should be returned
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ThrowsOperationCanceledExceptionAndReturnsToken_WhenLocalCanceled()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);

        // global will be acquired immediately
        // local will wait, but we will cancel it
        localBucket.UpdateRemaining(0);
        localBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Func<Task> act = async () => await limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), cts.Token).ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(true);
        _ = globalBucket.Remaining.Should().Be(1); // Token should be returned
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ReturnsFalse_WhenBothTimeOut()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);

        localBucket.UpdateRemaining(0);
        localBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        globalBucket.UpdateRemaining(0);
        globalBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Task<bool> waitTask = limiter.WaitForRateLimit(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        bool result = await waitTask.ConfigureAwait(true);

        _ = result.Should().BeFalse();
        _ = localBucket.Remaining.Should().Be(0);
        _ = globalBucket.Remaining.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ThrowsOperationCanceledExceptionAndReturnsToken_WhenGlobalCanceled()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(10), timeProvider);

        // local will be acquired immediately
        // global will wait, but we will cancel it
        globalBucket.UpdateRemaining(0);
        globalBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Func<Task> act = async () => await limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), cts.Token).ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(true);
        _ = localBucket.Remaining.Should().Be(1); // Token should be returned
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ReturnsFalseAndReturnsToken_WhenTimeoutExceedsFiveSecondsAndLocalTimesOut()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(20), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(20), timeProvider);

        localBucket.UpdateRemaining(0);
        localBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(20).Ticks);

        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Task<bool> waitTask = limiter.WaitForRateLimit(TimeSpan.FromSeconds(6), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(6));
        bool result = await waitTask.ConfigureAwait(true);

        _ = result.Should().BeFalse();
        _ = globalBucket.Remaining.Should().Be(1);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ThrowsOperationCanceledExceptionAndReturnsToken_WhenInfiniteTimeoutCanceledMidWait()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter localBucket = new(1, TimeSpan.FromSeconds(20), timeProvider);
        using TokenBucketRateLimiter globalBucket = new(1, TimeSpan.FromSeconds(20), timeProvider);

        localBucket.UpdateRemaining(0);
        localBucket.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(20).Ticks);

        using CancellationTokenSource cts = new();
        DualTokenBucketRateLimiter limiter = new(localBucket, globalBucket);

        Task<bool> waitTask = limiter.WaitForRateLimit(Timeout.InfiniteTimeSpan, cts.Token);
        _ = waitTask.IsCompleted.Should().BeFalse();

        await cts.CancelAsync().ConfigureAwait(true);

        Func<Task> act = async () => _ = await waitTask.ConfigureAwait(true);
        _ = await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(true);
        _ = globalBucket.Remaining.Should().Be(1);
    }

    #endregion WaitForRateLimit
}
