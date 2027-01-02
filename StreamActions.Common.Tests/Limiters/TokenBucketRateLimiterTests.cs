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
using System.Globalization;
using System.Reflection;

namespace StreamActions.Common.Tests.Limiters;

public sealed class TokenBucketRateLimiterTests
{
    #region ReturnToken

    [Fact]
    [Trait("Member", "ReturnToken")]
    public void ReturnToken_IncrementsRemainingTokenCount()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));
        limiter.UpdateRemaining(3);
        MethodInfo? returnTokenMethod = typeof(TokenBucketRateLimiter).GetMethod("ReturnToken", BindingFlags.Instance | BindingFlags.NonPublic);

        int initial = limiter.Remaining;
        _ = returnTokenMethod!.Invoke(limiter, [TimeSpan.FromSeconds(1)]);

        _ = limiter.Remaining.Should().Be(initial + 1);
    }

    [Fact]
    [Trait("Member", "ReturnToken")]
    public void ReturnToken_ClampsToLimit_WhenAlreadyAtLimit()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));
        MethodInfo? returnTokenMethod = typeof(TokenBucketRateLimiter).GetMethod("ReturnToken", BindingFlags.Instance | BindingFlags.NonPublic);

        _ = returnTokenMethod!.Invoke(limiter, [TimeSpan.FromSeconds(1)]);

        _ = limiter.Remaining.Should().Be(limiter.Limit);
    }

    [Fact]
    [Trait("Member", "ReturnToken")]
    public async Task ReturnToken_ThrowsTimeoutException_WhenLockFails()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));
        MethodInfo? returnTokenMethod = typeof(TokenBucketRateLimiter).GetMethod("ReturnToken", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo? lockField = typeof(TokenBucketRateLimiter).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic);
        Lock lockObj = (Lock)lockField!.GetValue(limiter)!;

        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource tcs2 = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task t = Task.Run(() =>
        {
            lock (lockObj)
            {
                tcs.SetResult();
                tcs2.Task.Wait();
            }
        }, TestContext.Current.CancellationToken);

        await tcs.Task.ConfigureAwait(true);

        try
        {
            Action act = () =>
            {
                try
                {
                    _ = returnTokenMethod!.Invoke(limiter, [TimeSpan.FromMilliseconds(10)]);
                }
                catch (TargetInvocationException ex)
                {
                    throw ex.InnerException!;
                }
            };

            _ = act.Should().Throw<TimeoutException>().WithMessage("Timed out attempting to acquire lock.");
        }
        finally
        {
            tcs2.SetResult();
            await t.ConfigureAwait(true);
        }
    }

    #endregion ReturnToken

    #region UpdateLimit

    [Fact]
    [Trait("Member", "UpdateLimit")]
    public void UpdateLimit_UpdatesLimitAndRemainingWhenLower()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));

        limiter.UpdateLimit(3);

        _ = limiter.Limit.Should().Be(3);
        _ = limiter.Remaining.Should().Be(3);
    }

    [Fact]
    [Trait("Member", "UpdateLimit")]
    public void UpdateLimit_UpdatesLimitOnlyWhenHigher()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));
        limiter.UpdateRemaining(2);

        limiter.UpdateLimit(10);

        _ = limiter.Limit.Should().Be(10);
        _ = limiter.Remaining.Should().Be(2);
    }

    [Fact]
    [Trait("Member", "UpdateLimit")]
    public void UpdateLimit_FailsSilentlyWhenLessThanOne()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));

        limiter.UpdateLimit(0);

        _ = limiter.Limit.Should().Be(5);
        _ = limiter.Remaining.Should().Be(5);

        limiter.UpdateLimit(-1);

        _ = limiter.Limit.Should().Be(5);
        _ = limiter.Remaining.Should().Be(5);
    }

    [Fact]
    [Trait("Member", "UpdateLimit")]
    public void UpdateLimit_DoesNothingWhenSame()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));

        limiter.UpdateLimit(5);

        _ = limiter.Limit.Should().Be(5);
        _ = limiter.Remaining.Should().Be(5);
    }

    #endregion UpdateLimit

    #region WaitForRateLimit

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_AcquiresTokenImmediatelyWhenAvailable()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10), timeProvider);

        await limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Wait should complete successfully, consuming the token
        _ = limiter.Remaining.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ThrowsTimeoutException_WhenNoTokenAndTimeoutExceeded()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        Task waitTask = limiter.WaitForRateLimit(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));

        Func<Task> act = async () => await waitTask.ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<TimeoutException>().WithMessage("Timed out waiting for the rate limit.").ConfigureAwait(true);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_ThrowsOperationCanceledException_WhenCanceled()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        Func<Task> act = async () => await limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), cts.Token).ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(true);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_WaitsForRefillAndAcquiresToken()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromMilliseconds(100), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(50).Ticks);

        Task waitTask = limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        await waitTask.ConfigureAwait(true);

        _ = limiter.Remaining.Should().Be(0);
    }

    #endregion WaitForRateLimit

    #region ParseHeaders

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_UpdatesLimitRemainingAndNextReset_WhenHeadersPresent_Seconds()
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10));
        using HttpResponseMessage response = new();
        response.Headers.Add("Ratelimit-Limit", "100");
        response.Headers.Add("Ratelimit-Remaining", "50");
        long futureEpoch = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        response.Headers.Add("Ratelimit-Reset", futureEpoch.ToString(CultureInfo.InvariantCulture)); // some unix timestamp in seconds

        limiter.ParseHeaders(response.Headers);

        _ = limiter.Limit.Should().Be(100);
        _ = limiter.Remaining.Should().Be(50);
        _ = limiter.NextReset.Should().Be(DateTimeOffset.FromUnixTimeSeconds(futureEpoch).UtcDateTime.Ticks);
    }

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_UpdatesNextReset_WhenHeaderResetTypeIsMilliseconds()
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10));
        using HttpResponseMessage response = new();
        // Add dummy headers to prevent InvalidOperationException on missing headers
        response.Headers.Add("Ratelimit-Limit", "100");
        response.Headers.Add("Ratelimit-Remaining", "50");
        long futureEpoch = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        response.Headers.Add("Ratelimit-Reset", futureEpoch.ToString(CultureInfo.InvariantCulture));

        limiter.ParseHeaders(response.Headers, headerResetType: TokenBucketRateLimiter.HeaderResetType.Milliseconds);

        _ = limiter.NextReset.Should().Be(DateTimeOffset.FromUnixTimeMilliseconds(futureEpoch).UtcDateTime.Ticks);
    }

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_UpdatesNextReset_WhenHeaderResetTypeIsTicks()
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10));
        using HttpResponseMessage response = new();
        // Add dummy headers to prevent InvalidOperationException on missing headers
        response.Headers.Add("Ratelimit-Limit", "100");
        response.Headers.Add("Ratelimit-Remaining", "50");
        long futureTicks = DateTime.UtcNow.Ticks + TimeSpan.FromHours(1).Ticks;
        response.Headers.Add("Ratelimit-Reset", futureTicks.ToString(CultureInfo.InvariantCulture));

        limiter.ParseHeaders(response.Headers, headerResetType: TokenBucketRateLimiter.HeaderResetType.Ticks);

        _ = limiter.NextReset.Should().Be(futureTicks);
    }

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_UpdatesNextReset_WhenHeaderResetTypeIsISO8601()
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10));
        using HttpResponseMessage response = new();
        // Add dummy headers to prevent InvalidOperationException on missing headers
        response.Headers.Add("Ratelimit-Limit", "100");
        response.Headers.Add("Ratelimit-Remaining", "50");
        string isoDate = DateTime.UtcNow.AddHours(1).ToString("O");
        response.Headers.Add("Ratelimit-Reset", isoDate);

        limiter.ParseHeaders(response.Headers, headerResetType: TokenBucketRateLimiter.HeaderResetType.ISO8601);

        _ = limiter.NextReset.Should().Be(DateTime.Parse(isoDate, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal).Ticks);
    }

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_IgnoresInvalidHeaderValues()
    {
        using TokenBucketRateLimiter limiter = new(10, TimeSpan.FromSeconds(10));
        limiter.UpdateRemaining(5);
        long originalReset = limiter.NextReset;

        using HttpResponseMessage response = new();
        response.Headers.Add("Ratelimit-Limit", "invalid");
        response.Headers.Add("Ratelimit-Remaining", "invalid");
        response.Headers.Add("Ratelimit-Reset", "invalid");

        limiter.ParseHeaders(response.Headers);

        _ = limiter.Limit.Should().Be(10);
        _ = limiter.Remaining.Should().Be(5);
        _ = limiter.NextReset.Should().Be(originalReset);
    }

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_IgnoresInvalidISO8601ResetHeader()
    {
        using TokenBucketRateLimiter limiter = new(10, TimeSpan.FromSeconds(10));
        long originalReset = limiter.NextReset;

        using HttpResponseMessage response = new();
        response.Headers.Add("Ratelimit-Reset", "not-a-valid-iso8601-date");

        limiter.ParseHeaders(response.Headers, headerResetType: TokenBucketRateLimiter.HeaderResetType.ISO8601);

        _ = limiter.NextReset.Should().Be(originalReset);
    }

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_ThrowsArgumentOutOfRangeException_ForInvalidHeaderResetType()
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10));
        using HttpResponseMessage response = new();
        // Add dummy headers to prevent InvalidOperationException on missing headers
        response.Headers.Add("Ratelimit-Limit", "100");
        response.Headers.Add("Ratelimit-Remaining", "50");
        response.Headers.Add("Ratelimit-Reset", "1000");

        Action act = () => limiter.ParseHeaders(response.Headers, headerResetType: (TokenBucketRateLimiter.HeaderResetType)999);

        _ = act.Should().Throw<ArgumentOutOfRangeException>();
    }

    #endregion ParseHeaders
    #region UpdatePeriod

    [Fact]
    [Trait("Member", "UpdatePeriod")]
    public async Task UpdatePeriod_UpdatesPeriodTicks_Successfully()
    {
        // 100ms
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromMilliseconds(100), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(50).Ticks);

        // Update period to 50ms
        limiter.UpdatePeriod(TimeSpan.FromMilliseconds(50).Ticks);

        _ = limiter.Period.Should().Be(TimeSpan.FromMilliseconds(50).Ticks);

        // Consume the token, the next one should be available in 50ms instead of 100ms
        Task waitTask = limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        await waitTask.ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);

        long expectedNextReset = timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(50).Ticks;
        _ = limiter.NextResetDateTime.Ticks.Should().Be(expectedNextReset);
    }

    [Fact]
    [Trait("Member", "UpdatePeriod")]
    public async Task UpdatePeriod_UpdatesPeriodTimeSpan_Successfully()
    {
        // 100ms
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromMilliseconds(100), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(50).Ticks);

        // Update period to 50ms
        limiter.UpdatePeriod(TimeSpan.FromMilliseconds(50));

        _ = limiter.PeriodTimeSpan.Should().Be(TimeSpan.FromMilliseconds(50));

        // Consume the token, the next one should be available in 50ms instead of 100ms
        Task waitTask = limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        await waitTask.ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);

        long expectedNextReset = timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(50).Ticks;
        _ = limiter.NextResetDateTime.Ticks.Should().Be(expectedNextReset);
    }

    [Theory]
    [Trait("Member", "UpdatePeriod")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1000)]
    public void UpdatePeriod_FailsSilentlyIfPeriodIsLessThanOne(long invalidPeriodTicks)
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromMilliseconds(100));

        limiter.UpdatePeriod(invalidPeriodTicks);

        _ = limiter.Period.Should().Be(TimeSpan.FromMilliseconds(100).Ticks);
    }

    #endregion UpdatePeriod

    #region WaitForRateLimit

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_WithFakeTimeProvider_RefillsAndCompletesDeterministically()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10), timeProvider);

        await limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken).ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);

        Task secondWait = limiter.WaitForRateLimit(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        _ = secondWait.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(10));
        await secondWait.ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_PartialRefillAcrossMultipleCalls_DoesNotMultiplyTokens()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(10, TimeSpan.FromSeconds(10), timeProvider);
        limiter.UpdateRemaining(0);

        timeProvider.Advance(TimeSpan.FromSeconds(2.5));
        await limiter.WaitForRateLimit(TimeSpan.Zero, TestContext.Current.CancellationToken).ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(1);

        timeProvider.Advance(TimeSpan.FromSeconds(0.4));
        await limiter.WaitForRateLimit(TimeSpan.Zero, TestContext.Current.CancellationToken).ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);

        Task thirdWait = limiter.WaitForRateLimit(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _ = thirdWait.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(0.1));
        await thirdWait.ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_WithInfiniteTimeout_WaitsUntilTokenAvailable()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10), timeProvider);

        await limiter.WaitForRateLimit(Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken).ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);

        Task secondWait = limiter.WaitForRateLimit(Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken);
        _ = secondWait.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(10));
        await secondWait.ConfigureAwait(true);
        _ = limiter.Remaining.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_WithZeroTimeoutAndNoTokens_ThrowsImmediatelyWithoutWaiting()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(10), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(5).Ticks);

        Task waitTask = limiter.WaitForRateLimit(TimeSpan.Zero, TestContext.Current.CancellationToken);
        _ = waitTask.IsFaulted.Should().BeTrue();

        Func<Task> act = async () => await waitTask.ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<TimeoutException>().WithMessage("Timed out waiting for the rate limit.").ConfigureAwait(true);
    }

    [Fact]
    [Trait("Member", "WaitForRateLimit")]
    public async Task WaitForRateLimit_WhenClockAdvancesPastBothResetAndTimeout_AcquiresRefilledToken()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromMilliseconds(100), timeProvider);

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(50).Ticks);

        Task waitTask = limiter.WaitForRateLimit(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        _ = waitTask.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(4));
        await waitTask.ConfigureAwait(true);

        _ = limiter.Remaining.Should().Be(0);
    }

    #endregion WaitForRateLimit

    #region Constructor

    [Fact]
    [Trait("Member", "Constructor")]
    public void Constructor_WithNonPositiveLimitAndPeriod_ClampsBothToOne()
    {
        using TokenBucketRateLimiter limiter = new(0, TimeSpan.Zero);

        _ = limiter.Limit.Should().Be(1);
        _ = limiter.Remaining.Should().Be(1);
        _ = limiter.Period.Should().Be(1);
        _ = limiter.IsFull.Should().BeTrue();
    }

    #endregion Constructor

    #region UpdateRemaining

    [Fact]
    [Trait("Member", "UpdateRemaining")]
    public void UpdateRemaining_CoversNegativeClampAndSameValue()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10), timeProvider);

        limiter.UpdateRemaining(-2);
        _ = limiter.Remaining.Should().Be(5);

        limiter.UpdateRemaining(10);
        _ = limiter.Remaining.Should().Be(5);

        limiter.UpdateRemaining(2);
        _ = limiter.Remaining.Should().Be(2);

        limiter.UpdateRemaining(2);
        _ = limiter.Remaining.Should().Be(2);
    }

    #endregion UpdateRemaining

    #region UpdateNextReset

    [Fact]
    [Trait("Member", "UpdateNextReset")]
    public void UpdateNextReset_IgnoresPastAndUnchangedValues()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10), timeProvider);
        long initialReset = limiter.NextReset;

        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks - 10);
        _ = limiter.NextReset.Should().Be(initialReset);

        limiter.UpdateNextReset(initialReset);
        _ = limiter.NextReset.Should().Be(initialReset);
    }

    #endregion UpdateNextReset

    #region ParseHeaders

    [Fact]
    [Trait("Member", "ParseHeaders")]
    public void ParseHeaders_WhenHeadersNull_IsNoOp()
    {
        using TokenBucketRateLimiter limiter = new(5, TimeSpan.FromSeconds(10));
        long originalReset = limiter.NextReset;

        limiter.ParseHeaders(null!);

        _ = limiter.Limit.Should().Be(5);
        _ = limiter.Remaining.Should().Be(5);
        _ = limiter.NextReset.Should().Be(originalReset);
    }

    #endregion ParseHeaders

    #region RefillBucket

    [Fact]
    [Trait("Member", "RefillBucket")]
    public void RefillBucket_CoversFullExpiredElapsedZeroCapAndLockTimeoutBranches()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(4, TimeSpan.FromSeconds(4), timeProvider);
        MethodInfo refillMethod = typeof(TokenBucketRateLimiter).GetMethod("RefillBucket", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Full bucket before next reset updates _lastRefillTicks only.
        long originalReset = limiter.NextReset;
        _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)]);
        _ = limiter.NextReset.Should().Be(originalReset);

        // Full bucket after next reset advances _nextReset.
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)]);
        _ = limiter.NextReset.Should().Be(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(4).Ticks);

        // Non-full bucket with elapsed == 0 and then tiny elapsed (< 1 token).
        limiter.UpdateRemaining(1);
        _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)]);
        _ = limiter.Remaining.Should().Be(1);

        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)]);
        _ = limiter.Remaining.Should().Be(1);

        // Non-full bucket where elapsed >= period while _nextReset is further out caps addedTokens at limit.
        limiter.UpdateRemaining(2);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(20).Ticks);
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)]);
        _ = limiter.Remaining.Should().Be(4);

        // Non-full bucket where _remaining + addedTokens >= _limit (without exceeding _limit alone).
        limiter.UpdateRemaining(3);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(20).Ticks);
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)]);
        _ = limiter.Remaining.Should().Be(4);
    }

    [Fact]
    [Trait("Member", "RefillBucket")]
    public async Task RefillBucket_AndGetTimeUntilNextToken_ThrowTimeoutException_WhenLockHeld()
    {
        using TokenBucketRateLimiter limiter = new(2, TimeSpan.FromSeconds(10));
        MethodInfo refillMethod = typeof(TokenBucketRateLimiter).GetMethod("RefillBucket", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo nextTokenMethod = typeof(TokenBucketRateLimiter).GetMethod("GetTimeUntilNextToken", BindingFlags.Instance | BindingFlags.NonPublic)!;
        FieldInfo lockField = typeof(TokenBucketRateLimiter).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Lock lockObj = (Lock)lockField.GetValue(limiter)!;

        TaskCompletionSource locked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task holder = Task.Run(() =>
        {
            lock (lockObj)
            {
                locked.SetResult();
                release.Task.Wait();
            }
        }, TestContext.Current.CancellationToken);

        await locked.Task.ConfigureAwait(true);
        try
        {
            Action callRefill = () =>
            {
                try
                {
                    _ = refillMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(10)]);
                }
                catch (TargetInvocationException ex)
                {
                    throw ex.InnerException!;
                }
            };

            Action callNextToken = () =>
            {
                try
                {
                    _ = nextTokenMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(10)]);
                }
                catch (TargetInvocationException ex)
                {
                    throw ex.InnerException!;
                }
            };

            _ = callRefill.Should().Throw<TimeoutException>().WithMessage("Timed out attempting to acquire lock.");
            _ = callNextToken.Should().Throw<TimeoutException>().WithMessage("Timed out attempting to acquire lock.");
        }
        finally
        {
            release.SetResult();
            await holder.ConfigureAwait(true);
        }
    }

    #endregion RefillBucket

    #region GetTimeUntilNextToken

    [Fact]
    [Trait("Member", "GetTimeUntilNextToken")]
    public void GetTimeUntilNextToken_CoversResetPassedAndPastDueTokenBranches()
    {
        TestTimeProvider timeProvider = new();
        using TokenBucketRateLimiter limiter = new(2, TimeSpan.FromSeconds(10), timeProvider);
        MethodInfo nextTokenMethod = typeof(TokenBucketRateLimiter).GetMethod("GetTimeUntilNextToken", BindingFlags.Instance | BindingFlags.NonPublic)!;

        limiter.UpdateRemaining(0);
        limiter.UpdateNextReset(timeProvider.GetUtcNow().UtcTicks + TimeSpan.FromSeconds(30).Ticks);

        // Advance past next token time (5s) without passing _nextReset (30s).
        timeProvider.Advance(TimeSpan.FromSeconds(6));
        TimeSpan overdueDelay = (TimeSpan)nextTokenMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)])!;
        _ = overdueDelay.Should().Be(TimeSpan.FromMilliseconds(1));

        // Advance past _nextReset -> returns TimeSpan.Zero.
        timeProvider.Advance(TimeSpan.FromSeconds(30));
        TimeSpan resetPassedDelay = (TimeSpan)nextTokenMethod.Invoke(limiter, [TimeSpan.FromMilliseconds(50)])!;
        _ = resetPassedDelay.Should().Be(TimeSpan.Zero);
    }

    #endregion GetTimeUntilNextToken

    #region Dispose

    [Fact]
    [Trait("Member", "Dispose")]
    public void Dispose_WhenCalledTwice_DoesNotThrow()
    {
        using TokenBucketRateLimiter limiter = new(1, TimeSpan.FromSeconds(1));

        Action act = () =>
        {
            limiter.Dispose();
            limiter.Dispose();
        };

        _ = act.Should().NotThrow();
    }

    #endregion Dispose
}
