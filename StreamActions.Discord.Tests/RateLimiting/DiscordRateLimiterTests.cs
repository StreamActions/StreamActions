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

using Microsoft.Extensions.Time.Testing;
using System.Net;

namespace StreamActions.Discord.Tests.RateLimiting;

/// <summary>
/// Unit tests for <see cref="DiscordRateLimiter"/> verifying per-route buckets, global 50 req/s caps, <c>429</c> header parsing, and isolated per-workspace REST quotas.
/// </summary>
public sealed class DiscordRateLimiterTests
{
    #region WaitAsync

    [Fact]
    [Trait("Member", "WaitAsync")]
    public async Task WaitAsync_WhenRouteBucketExhausted_WaitsUntilResetAfterElapsed()
    {
        FakeTimeProvider timeProvider = new();
        DiscordRateLimiter limiter = new(new DiscordRateLimitOptions
        {
            TimeProvider = timeProvider
        });

        using HttpResponseMessage response = new(HttpStatusCode.OK);
        response.Headers.Add("X-RateLimit-Bucket", "bucket-msg-send");
        response.Headers.Add("X-RateLimit-Limit", "5");
        response.Headers.Add("X-RateLimit-Remaining", "0");
        response.Headers.Add("X-RateLimit-Reset-After", "2.5");

        limiter.UpdateFromResponse("POST:/channels/100/messages", "bot-1", response);
        limiter.GetTrackedBucketCount().Should().Be(1);
        limiter.GetBucketIdForRoute("POST:/channels/100/messages").Should().Be("bucket-msg-send");

        Task waitTask = limiter.WaitAsync("POST:/channels/100/messages", "bot-1").AsTask();
        await Task.Yield();
        waitTask.IsCompleted.Should().BeFalse("route bucket remaining is 0 until 2.5 seconds pass");

        timeProvider.Advance(TimeSpan.FromSeconds(2.6));
        await waitTask.WaitAsync(TimeSpan.FromSeconds(2));
        waitTask.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "WaitAsync")]
    public async Task WaitAsync_WhenBotGlobalLimit50PerSecondReached_Blocks51stWithoutBlockingOtherBotScope()
    {
        FakeTimeProvider timeProvider = new();
        DiscordRateLimiter limiter = new(new DiscordRateLimitOptions
        {
            GlobalRequestsPerWindow = 50,
            GlobalWindow = TimeSpan.FromSeconds(1),
            TimeProvider = timeProvider
        });

        for (int index = 0; index < 50; index++)
        {
            await limiter.WaitAsync($"GET:/channels/{index}", "Bot:TokenA");
        }

        Task blocked51st = limiter.WaitAsync("GET:/channels/50", "Bot:TokenA").AsTask();
        await Task.Yield();
        blocked51st.IsCompleted.Should().BeFalse("50 req/s global bot cap is exhausted for TokenA");

        // Another bot token scope remains unaffected.
        await limiter.WaitAsync("GET:/channels/1", "Bot:TokenB").AsTask().WaitAsync(TimeSpan.FromSeconds(2));

        timeProvider.Advance(TimeSpan.FromSeconds(1.01));
        await blocked51st.WaitAsync(TimeSpan.FromSeconds(2));
        blocked51st.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", "WaitAsync")]
    public async Task WaitAsync_WithPerWorkspaceIsolation_NoisyWorkspaceNeverStarvesQuietWorkspaceOrRootBot()
    {
        FakeTimeProvider timeProvider = new();
        DiscordRateLimiter limiter = new(new DiscordRateLimitOptions
        {
            GlobalRequestsPerWindow = 50,
            GlobalWindow = TimeSpan.FromSeconds(1),
            TimeProvider = timeProvider
        });

        limiter.ConfigureWorkspaceLimit("workspace-noisy", maxRequestsPerWindow: 2, window: TimeSpan.FromSeconds(10));
        limiter.ConfigureWorkspaceLimit("workspace-quiet", maxRequestsPerWindow: 5, window: TimeSpan.FromSeconds(10));

        await limiter.WaitAsync("POST:/channels/1/messages", "Bot:Root", "workspace-noisy");
        await limiter.WaitAsync("POST:/channels/1/messages", "Bot:Root", "workspace-noisy");

        Task noisyThird = limiter.WaitAsync("POST:/channels/1/messages", "Bot:Root", "workspace-noisy").AsTask();
        await Task.Yield();
        noisyThird.IsCompleted.Should().BeFalse("workspace-noisy exceeded its 2 requests per 10s quota");

        // Quiet workspace and shared root bot traffic must NOT be starved by workspace-noisy.
        for (int index = 0; index < 5; index++)
        {
            await limiter.WaitAsync($"POST:/channels/{index + 10}/messages", "Bot:Root", "workspace-quiet")
                .AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        }

        await limiter.WaitAsync("GET:/users/@me", "Bot:Root", workspaceKey: null)
            .AsTask().WaitAsync(TimeSpan.FromSeconds(2));

        // Advance time so workspace-noisy window resets.
        timeProvider.Advance(TimeSpan.FromSeconds(10.05));
        await noisyThird.WaitAsync(TimeSpan.FromSeconds(2));
        noisyThird.IsCompletedSuccessfully.Should().BeTrue();

        limiter.RemoveWorkspaceLimit("workspace-noisy").Should().BeTrue();
        limiter.RemoveWorkspaceLimit("missing").Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "WaitAsync")]
    public async Task WaitAsync_WithDefaultWorkspacePolicy_AppliesIsolationToUnconfiguredWorkspaces()
    {
        FakeTimeProvider timeProvider = new();
        DiscordRateLimiter limiter = new(new DiscordRateLimitOptions
        {
            DefaultWorkspacePolicy = new DiscordWorkspaceRateLimitPolicy(1, TimeSpan.FromSeconds(5)),
            TimeProvider = timeProvider
        });

        await limiter.WaitAsync("GET:/guilds/1", "Bot:Root", "ws-1");
        Task blocked = limiter.WaitAsync("GET:/guilds/1", "Bot:Root", "ws-1").AsTask();
        await Task.Yield();
        blocked.IsCompleted.Should().BeFalse();

        // A second workspace gets its own independent default bucket.
        await limiter.WaitAsync("GET:/guilds/1", "Bot:Root", "ws-2").AsTask().WaitAsync(TimeSpan.FromSeconds(2));

        timeProvider.Advance(TimeSpan.FromSeconds(5.1));
        await blocked.WaitAsync(TimeSpan.FromSeconds(2));
    }

    #endregion WaitAsync

    #region UpdateFromResponse

    [Fact]
    [Trait("Member", "UpdateFromResponse")]
    public async Task UpdateFromResponse_WithGlobalAndShared429Headers_DifferentiatesGlobalPause()
    {
        FakeTimeProvider timeProvider = new();
        DiscordRateLimiter limiter = new(new DiscordRateLimitOptions
        {
            TimeProvider = timeProvider
        });

        using HttpResponseMessage shared429 = new(HttpStatusCode.TooManyRequests);
        shared429.Headers.Add("X-RateLimit-Scope", "shared");
        shared429.Headers.Add("Retry-After", "4");

        limiter.UpdateFromResponse("PUT:/channels/1/reactions", "Bot:Main", shared429, bodyRetryAfterSeconds: 4.0, bodyIsGlobal: false);

        // Shared 429 must NOT block another route on the bot token scope.
        await limiter.WaitAsync("GET:/users/@me", "Bot:Main").AsTask().WaitAsync(TimeSpan.FromSeconds(2));

        using HttpResponseMessage global429 = new(HttpStatusCode.TooManyRequests);
        global429.Headers.Add("X-RateLimit-Global", "true");
        global429.Headers.Add("Retry-After", "3");

        limiter.UpdateFromResponse("POST:/channels/2/messages", "Bot:Main", global429, bodyRetryAfterSeconds: 3.0, bodyIsGlobal: true);

        Task blockedByGlobal = limiter.WaitAsync("GET:/users/@me", "Bot:Main").AsTask();
        await Task.Yield();
        blockedByGlobal.IsCompleted.Should().BeFalse("global 429 pauses the entire bot token scope");

        timeProvider.Advance(TimeSpan.FromSeconds(3.1));
        await blockedByGlobal.WaitAsync(TimeSpan.FromSeconds(2));

        DiscordRateLimiter.GetRetryDelay(shared429).Should().Be(TimeSpan.FromSeconds(4));

        using HttpResponseMessage empty429 = new(HttpStatusCode.TooManyRequests);
        DiscordRateLimiter.GetRetryDelay(empty429).Should().Be(TimeSpan.FromSeconds(1));

        // 429 without X-RateLimit-Bucket creates a synthetic per-route bucket.
        limiter.UpdateFromResponse("GET:/guilds/99/roles", "Bot:NoBucket", shared429, bodyRetryAfterSeconds: 2.0, bodyIsGlobal: false);
        limiter.GetBucketIdForRoute("GET:/guilds/99/roles").Should().Be("route:GET:/guilds/99/roles");

        // Update existing workspace policy and test Retry-After delta header.
        limiter.ConfigureWorkspaceLimit("ws-update", 1, TimeSpan.FromSeconds(5));
        limiter.ConfigureWorkspaceLimit("ws-update", 2, TimeSpan.FromSeconds(5));
        await limiter.WaitAsync("GET:/channels/1", workspaceKey: "ws-update");
        await limiter.WaitAsync("GET:/channels/1", workspaceKey: "ws-update");

        using HttpResponseMessage deltaRetry = new(HttpStatusCode.TooManyRequests);
        deltaRetry.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
        DiscordRateLimiter.GetRetryDelay(deltaRetry).Should().Be(TimeSpan.FromSeconds(7));

        using HttpResponseMessage resetAfterOnly = new(HttpStatusCode.TooManyRequests);
        resetAfterOnly.Headers.Add("X-RateLimit-Reset-After", "1.5");
        DiscordRateLimiter.GetRetryDelay(resetAfterOnly).Should().Be(TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    [Trait("Member", "ConfigureWorkspaceLimit")]
    public async Task RateLimiterAndPolicy_InvalidArguments_ThrowExpectedExceptions()
    {
        Action emptyPolicy = () => _ = new DiscordWorkspaceRateLimitPolicy();
        emptyPolicy.Should().NotThrow();

        Action badMax = () => _ = new DiscordWorkspaceRateLimitPolicy(0, TimeSpan.FromSeconds(1));
        badMax.Should().Throw<ArgumentOutOfRangeException>();

        Action badWindow = () => _ = new DiscordWorkspaceRateLimitPolicy(1, TimeSpan.Zero);
        badWindow.Should().Throw<ArgumentOutOfRangeException>();

        Action badGlobal = () => _ = new DiscordRateLimiter(new DiscordRateLimitOptions { GlobalRequestsPerWindow = 0 });
        badGlobal.Should().Throw<ArgumentOutOfRangeException>();

        DiscordRateLimiter limiter = new();
        Action blankWs = () => limiter.ConfigureWorkspaceLimit(" ", 1, TimeSpan.FromSeconds(1));
        blankWs.Should().Throw<ArgumentNullException>();
        limiter.RemoveWorkspaceLimit(" ").Should().BeFalse();

        Func<Task> blankRoute = () => limiter.WaitAsync(" ").AsTask();
        await blankRoute.Should().ThrowAsync<ArgumentNullException>();
    }

    #endregion UpdateFromResponse
}
