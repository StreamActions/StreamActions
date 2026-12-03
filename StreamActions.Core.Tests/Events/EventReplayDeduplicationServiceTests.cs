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
using StreamActions.Core.Events;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Unit tests for <see cref="EventReplayDeduplicationService"/>.
/// </summary>
public sealed class EventReplayDeduplicationServiceTests
{
    #region EvaluateAndRecordAsync

    [Fact]
    [Trait("Member", "EvaluateAndRecordAsync")]
    public async Task EvaluateAndRecordAsyncWhenDuplicateMessageIdWithinTtlReturnsIsDuplicateTrue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryStubReplayStore store = new();
        EventReplayDeduplicationService service = new(store, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        ReplayDeduplicationResult first = await service.EvaluateAndRecordAsync(
            workspaceId,
            "twitch",
            "msg-001",
            "follow",
            TimeSpan.FromMinutes(10),
            ct);

        ReplayDeduplicationResult second = await service.EvaluateAndRecordAsync(
            workspaceId,
            "TWITCH",
            "msg-001",
            "follow",
            TimeSpan.FromMinutes(10),
            ct);

        _ = first.IsDuplicate.Should().BeFalse();
        _ = second.IsDuplicate.Should().BeTrue();
        _ = store.RecordedCount.Should().Be(1);
    }

    [Fact]
    [Trait("Member", "EvaluateAndRecordAsync")]
    public async Task EvaluateAndRecordAsyncWhenTtlExpiresAllowsReprocessing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryStubReplayStore store = new();
        EventReplayDeduplicationService service = new(store, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        ReplayDeduplicationResult first = await service.EvaluateAndRecordAsync(
            workspaceId,
            "twitch",
            "msg-002",
            "cheer",
            TimeSpan.FromMinutes(5),
            ct);

        fakeTime.Advance(TimeSpan.FromMinutes(5));

        ReplayDeduplicationResult afterExpiry = await service.EvaluateAndRecordAsync(
            workspaceId,
            "twitch",
            "msg-002",
            "cheer",
            TimeSpan.FromMinutes(5),
            ct);

        _ = first.IsDuplicate.Should().BeFalse();
        _ = afterExpiry.IsDuplicate.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "EvaluateAndRecordAsync")]
    public async Task EvaluateAndRecordAsyncWhenHotCacheEvictsAndPersistentStoreHasKeyReturnsIsDuplicateTrue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryStubReplayStore store = new();
        EventReplayDeduplicationService service = new(store, fakeTime, maxCacheEntries: 2);
        Guid workspaceId = Guid.NewGuid();

        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "msg-a", "follow", TimeSpan.FromMinutes(30), ct)).IsDuplicate.Should().BeFalse();
        fakeTime.Advance(TimeSpan.FromSeconds(1));
        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "msg-b", "follow", TimeSpan.FromMinutes(30), ct)).IsDuplicate.Should().BeFalse();
        fakeTime.Advance(TimeSpan.FromSeconds(1));
        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "msg-c", "follow", TimeSpan.FromMinutes(30), ct)).IsDuplicate.Should().BeFalse();

        // Even after hot-cache eviction of msg-a, Tier 2 store still catches the replay.
        ReplayDeduplicationResult replay = await service.EvaluateAndRecordAsync(
            workspaceId,
            "twitch",
            "msg-a",
            "follow",
            TimeSpan.FromMinutes(30),
            ct);

        _ = replay.IsDuplicate.Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// Minimal Tier 2 store test double verifying persistence fallback.
    /// </summary>
    private sealed class InMemoryStubReplayStore : IEventReplayDeduplicationStore
    {
        private readonly Dictionary<(Guid, string, string), DateTimeOffset> _entries = [];

        public int RecordedCount => this._entries.Count;

        public ValueTask<bool> TryRecordAsync(
            Guid workspaceId,
            string platformId,
            string messageId,
            string eventType,
            DateTimeOffset processedAtUtc,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId, messageId);
            if (this._entries.TryGetValue(key, out DateTimeOffset existingExpiry) && existingExpiry > processedAtUtc)
            {
                return ValueTask.FromResult(false);
            }

            this._entries[key] = expiresAtUtc;
            return ValueTask.FromResult(true);
        }

        public ValueTask<int> PurgeExpiredAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            List<(Guid, string, string)> expired = [.. this._entries.Where(kvp => kvp.Value <= utcNow).Select(kvp => kvp.Key)];
            foreach ((Guid, string, string) key in expired)
            {
                _ = this._entries.Remove(key);
            }

            return ValueTask.FromResult(expired.Count);
        }
    }
}
