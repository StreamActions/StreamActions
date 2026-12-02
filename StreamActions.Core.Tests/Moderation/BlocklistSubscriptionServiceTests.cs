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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="BlocklistSubscriptionService"/>.
/// </summary>
public sealed class BlocklistSubscriptionServiceTests
{
    #region SyncSubscriptionAsync

    /// <summary>
    /// Verifies that 200 OK responses parse, trim, ignore comments, normalize homoglyphs, deduplicate, persist ETag/counts, and match via <see cref="System.Buffers.SearchValues{T}"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "SyncSubscriptionAsync")]
    public async Task SyncSubscriptionAsync200OkParsesNormalizesDeduplicatesAndMatches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        Guid workspaceId = Guid.NewGuid();

        BlocklistSubscription sub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "Community Spam List",
            SourceUrl = "https://example.org/blocklist.txt",
            IsEnabled = true,
            RefreshIntervalMinutes = 30,
        }, ct);

        StubSafeExternalHttpClient httpClient = new(_ => new SafeExternalHttpResponse(
            200,
            "# Comment line\r\n\r\n  buy followers  \n\u0432uy f\u043Ell\u043Ew\u0435rs\nbad\u200Bdomain.biz\n# trailing comment\n",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["ETag"] = ["\"v1-etag\""],
            },
            new Uri("https://example.org/blocklist.txt")));

        using BlocklistSubscriptionService service = new(store, httpClient, timeProvider);
        BlocklistSyncResult result = await service.SyncSubscriptionAsync(sub.Id, ct);

        _ = result.Succeeded.Should().BeTrue();
        _ = result.StatusCode.Should().Be(200);
        _ = result.NotModified.Should().BeFalse();
        _ = result.EntryCount.Should().Be(2);
        _ = result.Subscription.Should().NotBeNull();
        _ = result.Subscription.ETag.Should().Be("\"v1-etag\"");
        _ = result.Subscription.LastError.Should().BeNull();
        _ = result.Subscription.LastFetchedAtUtc.Should().Be(timeProvider.GetUtcNow());

        BlocklistMatch? match = await service.FindMatchAsync(workspaceId, "hello baddomain.biz world", ct);
        _ = match.Should().NotBeNull();
        _ = match.SubscriptionId.Should().Be(sub.Id);
        _ = match.MatchedEntry.Should().Be("baddomain.biz");
    }

    /// <summary>
    /// Verifies that <c>If-None-Match</c> is sent when an ETag is stored and <c>304 Not Modified</c> preserves cached entries and clears <c>LastError</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "SyncSubscriptionAsync")]
    public async Task SyncSubscriptionAsync304NotModifiedSendsIfNoneMatchAndPreservesSnapshot()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        Guid workspaceId = Guid.NewGuid();

        BlocklistSubscription sub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "Cached List",
            SourceUrl = "https://example.org/list.txt",
            ETag = "\"etag-42\"",
            LastError = "Previous transient error",
            EntryCount = 1,
            CachedEntriesJson = """["forbidden-phrase"]""",
        }, ct);

        StubSafeExternalHttpClient httpClient = new(req =>
        {
            _ = req.Headers.Should().ContainKey("If-None-Match");
            _ = req.Headers!["If-None-Match"].Should().Be("\"etag-42\"");

            return new SafeExternalHttpResponse(
                304,
                string.Empty,
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                new Uri("https://example.org/list.txt"));
        });

        using BlocklistSubscriptionService service = new(store, httpClient, timeProvider);
        timeProvider.Advance(TimeSpan.FromMinutes(15));

        BlocklistSyncResult result = await service.SyncSubscriptionAsync(sub.Id, ct);

        _ = result.Succeeded.Should().BeTrue();
        _ = result.StatusCode.Should().Be(304);
        _ = result.NotModified.Should().BeTrue();
        _ = result.EntryCount.Should().Be(1);
        _ = result.Subscription!.LastStatusCode.Should().Be(304);
        _ = result.Subscription.LastError.Should().BeNull();
        _ = result.Subscription.CachedEntriesJson.Should().Be("""["forbidden-phrase"]""");

        BlocklistMatch? match = await service.FindMatchAsync(workspaceId, "contains forbidden-phrase here", ct);
        _ = match.Should().NotBeNull();
    }

    /// <summary>
    /// Verifies that non-success HTTP status codes and <see cref="SafeExternalHttpException"/> failures persist <c>LastError</c> without wiping the previous good snapshot.
    /// </summary>
    /// <param name="throwSafeException"><see langword="true"/> to simulate <see cref="SafeExternalHttpException"/>; <see langword="false"/> for HTTP 503.</param>
    [Theory]
    [Trait("Member", "SyncSubscriptionAsync")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SyncSubscriptionAsyncErrorOrOversizeExceptionRecordsErrorAndKeepsPreviousSnapshot(bool throwSafeException)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        Guid workspaceId = Guid.NewGuid();

        BlocklistSubscription sub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "Resilient List",
            SourceUrl = "https://example.org/resilient.txt",
        }, ct);

        int callCount = 0;
        StubSafeExternalHttpClient httpClient = new(_ =>
        {
            callCount++;
            return callCount == 1
                ? new SafeExternalHttpResponse(
                    200,
                    "known-bad-term",
                    new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                    new Uri("https://example.org/resilient.txt"))
                : throwSafeException
                ? throw new SafeExternalHttpException(SafeExternalHttpFailureReason.ResponseTooLarge, "Response exceeded limit.")
                : new SafeExternalHttpResponse(
                503,
                "Service Unavailable",
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                new Uri("https://example.org/resilient.txt"));
        });

        using BlocklistSubscriptionService service = new(store, httpClient, timeProvider);
        BlocklistSyncResult initial = await service.SyncSubscriptionAsync(sub.Id, ct);
        _ = initial.Succeeded.Should().BeTrue();

        timeProvider.Advance(TimeSpan.FromHours(1));
        BlocklistSyncResult failed = await service.SyncSubscriptionAsync(sub.Id, ct);

        _ = failed.Succeeded.Should().BeFalse();
        _ = failed.EntryCount.Should().Be(1);
        _ = failed.Subscription!.LastError.Should().NotBeNullOrWhiteSpace();
        if (!throwSafeException)
        {
            _ = failed.StatusCode.Should().Be(503);
            _ = failed.Subscription.LastStatusCode.Should().Be(503);
        }
        else
        {
            _ = failed.Subscription.LastError.Should().Contain("ResponseTooLarge");
        }

        BlocklistMatch? stillMatches = await service.FindMatchAsync(workspaceId, "this has known-bad-term inside", ct);
        _ = stillMatches.Should().NotBeNull();
        _ = stillMatches!.MatchedEntry.Should().Be("known-bad-term");
    }

    #endregion

    #region FindMatchAsync

    /// <summary>
    /// Verifies that <see cref="BlocklistSubscriptionService.FindMatchAsync"/> enforces workspace isolation while applying instance-wide subscriptions across workspaces.
    /// </summary>
    [Fact]
    [Trait("Member", "FindMatchAsync")]
    public async Task FindMatchAsyncWorkspaceVsInstanceWideRespectsScope()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        Guid workspaceA = Guid.NewGuid();
        Guid workspaceB = Guid.NewGuid();

        _ = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            WorkspaceId = null,
            Name = "Global Instance List",
            SourceUrl = "https://example.org/global.txt",
            IsEnabled = true,
            EntryCount = 1,
            CachedEntriesJson = """["global-bad-word"]""",
        }, ct);

        _ = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceA,
            Name = "Workspace A List",
            SourceUrl = "https://example.org/wsa.txt",
            IsEnabled = true,
            EntryCount = 1,
            CachedEntriesJson = """["workspace-a-only"]""",
        }, ct);

        using BlocklistSubscriptionService service = new(store, new StubSafeExternalHttpClient(_ => throw new InvalidOperationException()), timeProvider);

        BlocklistMatch? globalInB = await service.FindMatchAsync(workspaceB, "contains global-bad-word", ct);
        BlocklistMatch? aInB = await service.FindMatchAsync(workspaceB, "contains workspace-a-only", ct);
        BlocklistMatch? aInA = await service.FindMatchAsync(workspaceA, "contains workspace-a-only", ct);

        _ = globalInB.Should().NotBeNull();
        _ = globalInB.WorkspaceId.Should().BeNull();
        _ = aInB.Should().BeNull();
        _ = aInA.Should().NotBeNull();
        _ = aInA.WorkspaceId.Should().Be(workspaceA);
    }

    #endregion

    #region SyncDueSubscriptionsAsync

    /// <summary>
    /// Verifies that <see cref="BlocklistSubscriptionService.SyncDueSubscriptionsAsync"/> refreshes only enabled subscriptions whose refresh interval has elapsed.
    /// </summary>
    [Fact]
    [Trait("Member", "SyncDueSubscriptionsAsync")]
    public async Task SyncDueSubscriptionsAsyncRespectsRefreshIntervalAndEnabledFlag()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);

        BlocklistSubscription dueSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            Name = "Due",
            SourceUrl = "https://example.org/due.txt",
            IsEnabled = true,
            RefreshIntervalMinutes = 10,
            LastFetchedAtUtc = timeProvider.GetUtcNow().AddMinutes(-11),
        }, ct);

        BlocklistSubscription freshSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            Name = "Fresh",
            SourceUrl = "https://example.org/fresh.txt",
            IsEnabled = true,
            RefreshIntervalMinutes = 60,
            LastFetchedAtUtc = timeProvider.GetUtcNow().AddMinutes(-5),
        }, ct);

        _ = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            Id = Guid.NewGuid(),
            Name = "Disabled",
            SourceUrl = "https://example.org/disabled.txt",
            IsEnabled = false,
            RefreshIntervalMinutes = 1,
        }, ct);

        ConcurrentBag<string> requestedUrls = [];
        StubSafeExternalHttpClient httpClient = new(req =>
        {
            requestedUrls.Add(req.Url);
            return new SafeExternalHttpResponse(
                200,
                "blocked-item",
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                new Uri(req.Url));
        });

        using BlocklistSubscriptionService service = new(store, httpClient, timeProvider);
        int processed = await service.SyncDueSubscriptionsAsync(ct);

        _ = processed.Should().Be(1);
        _ = requestedUrls.Should().ContainSingle().Which.Should().Be(dueSub.SourceUrl);
        _ = (await store.GetBlocklistSubscriptionByIdAsync(freshSub.Id, ct))!.EntryCount.Should().Be(0);
    }

    #endregion

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> delegating outbound requests to a synchronous test callback.
    /// </summary>
    /// <param name="handler">Callback producing responses or throwing <see cref="SafeExternalHttpException"/>.</param>
    private sealed class StubSafeExternalHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpResponse> handler) : ISafeExternalHttpClient
    {
        /// <summary>
        /// Request handler callback.
        /// </summary>
        private readonly Func<SafeExternalHttpRequest, SafeExternalHttpResponse> _handler = handler;

        /// <inheritdoc />
        public ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(this._handler(request));
        }
    }
}
