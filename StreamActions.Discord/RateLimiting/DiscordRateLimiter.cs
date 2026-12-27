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

using StreamActions.Common.Attributes;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;

namespace StreamActions.Discord.RateLimiting;

/// <summary>
/// Enforces Discord per-route rate-limit buckets, per-bot global 50 req/s caps, <c>429 Retry-After</c> backoffs, and isolated per-workspace REST quotas.
/// </summary>
[DocParser("Discord Rate Limits", 282, "https://docs.discord.com/developers/topics/rate-limits", "discord/DiscordParser")]
public sealed class DiscordRateLimiter
{
    #region Private Classes

    /// <summary>
    /// Tracks remaining quota and reset timing for a Discord server-assigned rate-limit bucket.
    /// </summary>
    private sealed class RouteBucketState
    {
        /// <summary>
        /// Gets or sets the maximum number of requests allowed in the bucket window.
        /// </summary>
        public int Limit { get; set; }

        /// <summary>
        /// Gets or sets the estimated remaining requests in the current window.
        /// </summary>
        public int Remaining { get; set; }

        /// <summary>
        /// Gets or sets the UTC timestamp when the bucket resets.
        /// </summary>
        public DateTimeOffset ResetAtUtc { get; set; }
    }

    /// <summary>
    /// Tracks sliding-window timestamps and global pause deadlines for a single bot token scope.
    /// </summary>
    private sealed class TokenScopeState
    {
        /// <summary>
        /// Gets or sets the UTC timestamp until which all requests for this token scope are globally paused.
        /// </summary>
        public DateTimeOffset GlobalBlockedUntilUtc { get; set; } = DateTimeOffset.MinValue;

        /// <summary>
        /// Gets the queue of request timestamps within the current global sliding window.
        /// </summary>
        public Queue<DateTimeOffset> RequestTimestamps { get; } = new();
    }

    /// <summary>
    /// Tracks sliding-window timestamps and configured policy for a single isolated workspace.
    /// </summary>
    private sealed class WorkspaceBucketState
    {
        /// <summary>
        /// Gets the synchronization lock dedicated to this workspace's quota state.
        /// </summary>
        public Lock SyncLock { get; } = new();

        /// <summary>
        /// Gets or sets the explicit quota policy override for this workspace, if configured.
        /// </summary>
        public DiscordWorkspaceRateLimitPolicy? Policy { get; set; }

        /// <summary>
        /// Gets the queue of request timestamps within this workspace's sliding window.
        /// </summary>
        public Queue<DateTimeOffset> RequestTimestamps { get; } = new();
    }

    #endregion Private Classes

    #region Private Fields

    /// <summary>
    /// The synchronization lock protecting route, bucket, and token scope state.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Maps normalized route keys to Discord-provided <c>X-RateLimit-Bucket</c> identifiers.
    /// </summary>
    private readonly Dictionary<string, string> _routeToBucket = new(StringComparer.Ordinal);

    /// <summary>
    /// Maps <c>X-RateLimit-Bucket</c> identifiers to their tracked bucket state.
    /// </summary>
    private readonly Dictionary<string, RouteBucketState> _buckets = new(StringComparer.Ordinal);

    /// <summary>
    /// Maps bot token scope keys to their global sliding-window and pause state.
    /// </summary>
    private readonly Dictionary<string, TokenScopeState> _tokenScopes = new(StringComparer.Ordinal);

    /// <summary>
    /// Maps workspace keys to isolated per-workspace quota buckets.
    /// </summary>
    private readonly ConcurrentDictionary<string, WorkspaceBucketState> _workspaces = new(StringComparer.Ordinal);

    /// <summary>
    /// The time provider used for window tracking and asynchronous delays.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// The default per-workspace policy applied when a workspace has no explicit override.
    /// </summary>
    private readonly DiscordWorkspaceRateLimitPolicy? _defaultWorkspacePolicy;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRateLimiter"/> class.
    /// </summary>
    /// <param name="options">Optional configuration for global caps, workspace defaults, retry counts, and <see cref="TimeProvider"/>.</param>
    public DiscordRateLimiter(DiscordRateLimitOptions? options = null)
    {
        DiscordRateLimitOptions resolved = options ?? new DiscordRateLimitOptions();
        this._timeProvider = resolved.TimeProvider ?? TimeProvider.System;
        this.GlobalRequestsPerWindow = resolved.GlobalRequestsPerWindow ?? 50;
        this.GlobalWindow = resolved.GlobalWindow ?? TimeSpan.FromSeconds(1);
        this.MaxRateLimitRetries = resolved.MaxRateLimitRetries ?? 3;
        this._defaultWorkspacePolicy = resolved.DefaultWorkspacePolicy;

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.GlobalRequestsPerWindow);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.GlobalWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(this.MaxRateLimitRetries);
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the maximum number of global requests allowed per bot token scope within <see cref="GlobalWindow"/>.
    /// </summary>
    public int GlobalRequestsPerWindow { get; }

    /// <summary>
    /// Gets the sliding window duration for the global bot token cap.
    /// </summary>
    public TimeSpan GlobalWindow { get; }

    /// <summary>
    /// Gets the maximum number of automatic retries performed on HTTP <c>429</c> responses.
    /// </summary>
    public int MaxRateLimitRetries { get; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Configures or updates an isolated rate-limit policy for a specific workspace key.
    /// </summary>
    /// <param name="workspaceKey">The workspace identifier.</param>
    /// <param name="maxRequestsPerWindow">The maximum number of requests allowed per <paramref name="window"/>.</param>
    /// <param name="window">The sliding window duration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="workspaceKey"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRequestsPerWindow"/> or <paramref name="window"/> is less than or equal to zero.</exception>
    public void ConfigureWorkspaceLimit(string workspaceKey, int maxRequestsPerWindow, TimeSpan window)
    {
        if (string.IsNullOrWhiteSpace(workspaceKey))
        {
            throw new ArgumentNullException(nameof(workspaceKey));
        }

        DiscordWorkspaceRateLimitPolicy policy = new(maxRequestsPerWindow, window);
        WorkspaceBucketState state = this._workspaces.GetOrAdd(workspaceKey, _ => new WorkspaceBucketState());
        lock (state.SyncLock)
        {
            state.Policy = policy;
        }
    }

    /// <summary>
    /// Removes an explicit per-workspace quota override.
    /// </summary>
    /// <param name="workspaceKey">The workspace identifier.</param>
    /// <returns><see langword="true"/> if a workspace entry was removed; otherwise, <see langword="false"/>.</returns>
    public bool RemoveWorkspaceLimit(string workspaceKey)
    {
        if (string.IsNullOrWhiteSpace(workspaceKey))
        {
            return false;
        }

        return this._workspaces.TryRemove(workspaceKey, out _);
    }

    /// <summary>
    /// Waits for isolated workspace, global bot token, and per-route rate-limit availability before dispatching a REST request.
    /// </summary>
    /// <param name="routeKey">The normalized Discord route key (for example, <c>POST:/channels/123/messages</c>).</param>
    /// <param name="tokenScopeKey">The bot token scope identifier, or <see langword="null"/> for unauthenticated webhook/interaction token requests.</param>
    /// <param name="workspaceKey">Optional workspace identifier for isolated per-workspace throttling.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the wait.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous wait.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="routeKey"/> is <see langword="null"/> or whitespace.</exception>
    public async ValueTask WaitAsync(
        string routeKey,
        string? tokenScopeKey = null,
        string? workspaceKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(routeKey))
        {
            throw new ArgumentNullException(nameof(routeKey));
        }

        // Acquire the isolated workspace quota BEFORE touching the shared bot global or route buckets
        // so one noisy workspace never consumes or starves shared root bot quota.
        if (!string.IsNullOrWhiteSpace(workspaceKey))
        {
            await this.WaitForWorkspaceAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan delay = TimeSpan.Zero;

            lock (this._lock)
            {
                DateTimeOffset now = this._timeProvider.GetUtcNow();

                if (!string.IsNullOrWhiteSpace(tokenScopeKey))
                {
                    TokenScopeState scopeState = this.GetOrCreateTokenScopeUnsafe(tokenScopeKey);
                    if (scopeState.GlobalBlockedUntilUtc > now)
                    {
                        delay = scopeState.GlobalBlockedUntilUtc - now;
                    }
                    else
                    {
                        PruneExpired(scopeState.RequestTimestamps, now, this.GlobalWindow);
                        if (scopeState.RequestTimestamps.Count >= this.GlobalRequestsPerWindow)
                        {
                            DateTimeOffset nextGlobalSlot = scopeState.RequestTimestamps.Peek() + this.GlobalWindow;
                            if (nextGlobalSlot > now)
                            {
                                delay = nextGlobalSlot - now;
                            }
                        }
                    }
                }

                if (delay <= TimeSpan.Zero &&
                    this._routeToBucket.TryGetValue(routeKey, out string? bucketId) &&
                    this._buckets.TryGetValue(bucketId, out RouteBucketState? bucket))
                {
                    if (now >= bucket.ResetAtUtc)
                    {
                        bucket.Remaining = Math.Max(1, bucket.Limit);
                    }

                    if (bucket.Remaining <= 0 && bucket.ResetAtUtc > now)
                    {
                        delay = bucket.ResetAtUtc - now;
                    }
                }

                if (delay <= TimeSpan.Zero)
                {
                    if (!string.IsNullOrWhiteSpace(tokenScopeKey))
                    {
                        TokenScopeState scopeState = this.GetOrCreateTokenScopeUnsafe(tokenScopeKey);
                        PruneExpired(scopeState.RequestTimestamps, now, this.GlobalWindow);
                        scopeState.RequestTimestamps.Enqueue(now);
                    }

                    if (this._routeToBucket.TryGetValue(routeKey, out string? activeBucketId) &&
                        this._buckets.TryGetValue(activeBucketId, out RouteBucketState? activeBucket) &&
                        activeBucket.Remaining > 0)
                    {
                        activeBucket.Remaining--;
                    }

                    return;
                }
            }

            await Task.Delay(delay, this._timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Updates route bucket and global rate-limit state from Discord HTTP response headers and optional JSON <c>429</c> metadata.
    /// </summary>
    /// <param name="routeKey">The normalized Discord route key.</param>
    /// <param name="tokenScopeKey">The bot token scope identifier, or <see langword="null"/>.</param>
    /// <param name="response">The received <see cref="HttpResponseMessage"/>.</param>
    /// <param name="bodyRetryAfterSeconds">Optional <c>retry_after</c> seconds parsed from a JSON <c>429</c> response body.</param>
    /// <param name="bodyIsGlobal">Optional <c>global</c> flag parsed from a JSON <c>429</c> response body.</param>
    /// <exception cref="ArgumentNullException"><paramref name="routeKey"/> or <paramref name="response"/> is <see langword="null"/>.</exception>
    public void UpdateFromResponse(
        string routeKey,
        string? tokenScopeKey,
        HttpResponseMessage response,
        double? bodyRetryAfterSeconds = null,
        bool? bodyIsGlobal = null)
    {
        if (string.IsNullOrWhiteSpace(routeKey))
        {
            throw new ArgumentNullException(nameof(routeKey));
        }

        ArgumentNullException.ThrowIfNull(response);

        HttpResponseHeaders headers = response.Headers;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        string? bucketId = TryGetHeaderValue(headers, "X-RateLimit-Bucket");
        int? limit = TryGetIntHeader(headers, "X-RateLimit-Limit");
        int? remaining = TryGetIntHeader(headers, "X-RateLimit-Remaining");
        double? resetAfterSeconds = TryGetDoubleHeader(headers, "X-RateLimit-Reset-After");
        bool headerGlobal = string.Equals(TryGetHeaderValue(headers, "X-RateLimit-Global"), "true", StringComparison.OrdinalIgnoreCase);
        string? rateLimitScope = TryGetHeaderValue(headers, "X-RateLimit-Scope");
        double? retryAfterSeconds = TryGetRetryAfterSeconds(headers) ?? bodyRetryAfterSeconds;

        bool isGlobal = (headerGlobal || bodyIsGlobal == true || string.Equals(rateLimitScope, "global", StringComparison.OrdinalIgnoreCase))
            && !string.Equals(rateLimitScope, "shared", StringComparison.OrdinalIgnoreCase);

        lock (this._lock)
        {
            if (isGlobal && !string.IsNullOrWhiteSpace(tokenScopeKey))
            {
                double globalDelaySeconds = retryAfterSeconds ?? resetAfterSeconds ?? 1.0;
                if (globalDelaySeconds > 0)
                {
                    TokenScopeState scopeState = this.GetOrCreateTokenScopeUnsafe(tokenScopeKey);
                    DateTimeOffset blockedUntil = now + TimeSpan.FromSeconds(globalDelaySeconds);
                    if (blockedUntil > scopeState.GlobalBlockedUntilUtc)
                    {
                        scopeState.GlobalBlockedUntilUtc = blockedUntil;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(bucketId))
            {
                this._routeToBucket[routeKey] = bucketId;
                if (!this._buckets.TryGetValue(bucketId, out RouteBucketState? bucket))
                {
                    bucket = new RouteBucketState();
                    this._buckets[bucketId] = bucket;
                }

                if (limit.HasValue)
                {
                    bucket.Limit = limit.Value;
                }

                if (remaining.HasValue)
                {
                    bucket.Remaining = remaining.Value;
                }

                double? bucketDelaySeconds = resetAfterSeconds ?? ((int)response.StatusCode == 429 && !isGlobal ? retryAfterSeconds : null);
                if (bucketDelaySeconds.HasValue && bucketDelaySeconds.Value > 0)
                {
                    bucket.ResetAtUtc = now + TimeSpan.FromSeconds(bucketDelaySeconds.Value);
                }
            }
            else if ((int)response.StatusCode == 429 && !isGlobal && retryAfterSeconds.HasValue && retryAfterSeconds.Value > 0)
            {
                string syntheticBucket = $"route:{routeKey}";
                this._routeToBucket[routeKey] = syntheticBucket;
                this._buckets[syntheticBucket] = new RouteBucketState
                {
                    Limit = 1,
                    Remaining = 0,
                    ResetAtUtc = now + TimeSpan.FromSeconds(retryAfterSeconds.Value)
                };
            }
        }
    }

    /// <summary>
    /// Computes the retry delay for an HTTP <c>429</c> response.
    /// </summary>
    /// <param name="response">The HTTP <c>429</c> response message.</param>
    /// <param name="bodyRetryAfterSeconds">Optional <c>retry_after</c> seconds parsed from the JSON body.</param>
    /// <returns>The retry delay duration, defaulting to <c>1</c> second if no header or body delay is present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
    public static TimeSpan GetRetryDelay(HttpResponseMessage response, double? bodyRetryAfterSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(response);

        double? seconds = TryGetRetryAfterSeconds(response.Headers)
            ?? TryGetDoubleHeader(response.Headers, "X-RateLimit-Reset-After")
            ?? bodyRetryAfterSeconds;

        if (!seconds.HasValue || seconds.Value <= 0)
        {
            return TimeSpan.FromSeconds(1);
        }

        return TimeSpan.FromSeconds(seconds.Value);
    }

    /// <summary>
    /// Gets the number of tracked Discord rate-limit buckets currently cached.
    /// </summary>
    /// <returns>The active bucket count.</returns>
    internal int GetTrackedBucketCount()
    {
        lock (this._lock)
        {
            return this._buckets.Count;
        }
    }

    /// <summary>
    /// Gets the tracked <c>X-RateLimit-Bucket</c> identifier for <paramref name="routeKey"/>, if known.
    /// </summary>
    /// <param name="routeKey">The normalized Discord route key.</param>
    /// <returns>The bucket identifier, or <see langword="null"/> if not yet observed.</returns>
    internal string? GetBucketIdForRoute(string routeKey)
    {
        lock (this._lock)
        {
            return this._routeToBucket.GetValueOrDefault(routeKey);
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Waits for an isolated workspace quota slot when a workspace policy applies.
    /// </summary>
    /// <param name="workspaceKey">The workspace identifier.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the wait.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous wait.</returns>
    private async ValueTask WaitForWorkspaceAsync(string workspaceKey, CancellationToken cancellationToken)
    {
        WorkspaceBucketState? state = null;
        if (!this._workspaces.TryGetValue(workspaceKey, out state))
        {
            if (this._defaultWorkspacePolicy is null)
            {
                return;
            }

            state = this._workspaces.GetOrAdd(workspaceKey, _ => new WorkspaceBucketState());
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan delay = TimeSpan.Zero;

            lock (state.SyncLock)
            {
                DiscordWorkspaceRateLimitPolicy? effectivePolicy = state.Policy ?? this._defaultWorkspacePolicy;
                if (effectivePolicy?.MaxRequestsPerWindow is not int maxRequests ||
                    effectivePolicy.Window is not TimeSpan window ||
                    maxRequests <= 0 ||
                    window <= TimeSpan.Zero)
                {
                    return;
                }

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                PruneExpired(state.RequestTimestamps, now, window);

                if (state.RequestTimestamps.Count < maxRequests)
                {
                    state.RequestTimestamps.Enqueue(now);
                    return;
                }

                DateTimeOffset nextAvailable = state.RequestTimestamps.Peek() + window;
                delay = nextAvailable > now ? nextAvailable - now : TimeSpan.FromMilliseconds(1);
            }

            await Task.Delay(delay, this._timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets or creates a <see cref="TokenScopeState"/> while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="tokenScopeKey">The bot token scope key.</param>
    /// <returns>The <see cref="TokenScopeState"/> instance.</returns>
    private TokenScopeState GetOrCreateTokenScopeUnsafe(string tokenScopeKey)
    {
        if (!this._tokenScopes.TryGetValue(tokenScopeKey, out TokenScopeState? state))
        {
            state = new TokenScopeState();
            this._tokenScopes[tokenScopeKey] = state;
        }

        return state;
    }

    /// <summary>
    /// Removes timestamps from <paramref name="timestamps"/> that have fallen outside <paramref name="window"/>.
    /// </summary>
    /// <param name="timestamps">The sliding-window timestamp queue.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="window">The sliding window duration.</param>
    private static void PruneExpired(Queue<DateTimeOffset> timestamps, DateTimeOffset now, TimeSpan window)
    {
        DateTimeOffset cutoff = now - window;
        while (timestamps.Count > 0 && timestamps.Peek() <= cutoff)
        {
            _ = timestamps.Dequeue();
        }
    }

    /// <summary>
    /// Reads the first string value of a response header, if present.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <param name="name">The header name.</param>
    /// <returns>The header value, or <see langword="null"/>.</returns>
    private static string? TryGetHeaderValue(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out IEnumerable<string>? values) ? values.FirstOrDefault() : null;

    /// <summary>
    /// Parses an integer response header using invariant culture.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <param name="name">The header name.</param>
    /// <returns>The parsed integer, or <see langword="null"/>.</returns>
    private static int? TryGetIntHeader(HttpResponseHeaders headers, string name)
    {
        string? raw = TryGetHeaderValue(headers, name);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
    }

    /// <summary>
    /// Parses a floating-point response header using invariant culture.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <param name="name">The header name.</param>
    /// <returns>The parsed double, or <see langword="null"/>.</returns>
    private static double? TryGetDoubleHeader(HttpResponseHeaders headers, string name)
    {
        string? raw = TryGetHeaderValue(headers, name);
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : null;
    }

    /// <summary>
    /// Extracts the <c>Retry-After</c> duration in seconds from standard HTTP headers.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <returns>The retry delay in seconds, or <see langword="null"/>.</returns>
    private static double? TryGetRetryAfterSeconds(HttpResponseHeaders headers)
    {
        if (headers.RetryAfter?.Delta is TimeSpan delta)
        {
            return delta.TotalSeconds;
        }

        return TryGetDoubleHeader(headers, "Retry-After");
    }

    #endregion Private Methods
}
