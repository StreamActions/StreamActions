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
/// Unit tests for <see cref="GiftSubDebounceAggregator"/> covering all four <see cref="GiftSubAnnouncementMode"/> modes.
/// </summary>
public sealed class GiftSubDebounceAggregatorTests
{
    #region SubmitAsync

    [Fact]
    [Trait("Member", "SubmitAsync")]
    public async Task SubmitAsyncWhenIndividualModeAnnouncesEveryGiftImmediately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using GiftSubDebounceAggregator aggregator = new(fakeTime);
        List<string> ledgerIds = [];
        List<GiftSubAnnouncementPayload> announcements = [];
        Guid workspaceId = Guid.NewGuid();

        GiftSubSubmissionResult first = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "msg-1", "gifter-1", "Alice", "user-1", "Bob"),
            GiftSubAnnouncementMode.Individual,
            ledgerCallback: (evt, _) =>
            {
                ledgerIds.Add(evt.MessageId);
                return ValueTask.CompletedTask;
            },
            announcementCallback: (payload, _) =>
            {
                announcements.Add(payload);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        GiftSubSubmissionResult second = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "msg-2", "gifter-1", "Alice", "user-2", "Carol"),
            GiftSubAnnouncementMode.Individual,
            ledgerCallback: (evt, _) =>
            {
                ledgerIds.Add(evt.MessageId);
                return ValueTask.CompletedTask;
            },
            announcementCallback: (payload, _) =>
            {
                announcements.Add(payload);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        _ = first.AnnouncedImmediately.Should().BeTrue();
        _ = second.AnnouncedImmediately.Should().BeTrue();
        _ = ledgerIds.Should().Equal("msg-1", "msg-2");
        _ = announcements.Should().HaveCount(2);
    }

    [Fact]
    [Trait("Member", "SubmitAsync")]
    public async Task SubmitAsyncWhenSingleOnlyModeAnnouncesSingleGiftsAndSuppressesMassGifts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        List<GiftSubAnnouncementPayload> announcements = [];
        using GiftSubDebounceAggregator aggregator = new(
            fakeTime,
            defaultAnnouncementCallback: (payload, _) =>
            {
                announcements.Add(payload);
                return ValueTask.CompletedTask;
            });
        Guid workspaceId = Guid.NewGuid();

        _ = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "msg-single", "gifter-1", "Alice", "user-1", "Bob"),
            GiftSubAnnouncementMode.SingleOnly,
            TimeSpan.FromSeconds(2),
            cancellationToken: ct);

        // Mass gift from gifter-2 (multiple events within sliding window).
        _ = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "msg-mass-1", "gifter-2", "Dana", "user-2", "Eve"),
            GiftSubAnnouncementMode.SingleOnly,
            TimeSpan.FromSeconds(2),
            cancellationToken: ct);
        _ = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "msg-mass-2", "gifter-2", "Dana", "user-3", "Frank"),
            GiftSubAnnouncementMode.SingleOnly,
            TimeSpan.FromSeconds(2),
            cancellationToken: ct);

        fakeTime.Advance(TimeSpan.FromSeconds(2));
        _ = await aggregator.FlushDueWindowsAsync(cancellationToken: ct);

        _ = announcements.Should().ContainSingle();
        _ = announcements[0].GifterDisplayName.Should().Be("Alice");
        _ = announcements[0].TotalCount.Should().Be(1);
        _ = announcements[0].Recipients.Should().Equal("Bob");
    }

    [Fact]
    [Trait("Member", "SubmitAsync")]
    public async Task SubmitAsyncWhenCombinedModeSlidesTwoSecondWindowAndEmitsSingleAggregatedSummary()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        List<string> ledgerIds = [];
        List<GiftSubAnnouncementPayload> announcements = [];
        using GiftSubDebounceAggregator aggregator = new(
            fakeTime,
            defaultAnnouncementCallback: (payload, _) =>
            {
                announcements.Add(payload);
                return ValueTask.CompletedTask;
            });
        Guid workspaceId = Guid.NewGuid();

        _ = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "m1", "g1", "Alice", "r1", "Bob", tier: "2"),
            GiftSubAnnouncementMode.Combined,
            TimeSpan.FromSeconds(2),
            ledgerCallback: (evt, _) =>
            {
                ledgerIds.Add(evt.MessageId);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        fakeTime.Advance(TimeSpan.FromSeconds(1));
        _ = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "m2", "g1", "Alice", "r2", "Carol", tier: "2"),
            GiftSubAnnouncementMode.Combined,
            TimeSpan.FromSeconds(2),
            ledgerCallback: (evt, _) =>
            {
                ledgerIds.Add(evt.MessageId);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        fakeTime.Advance(TimeSpan.FromSeconds(1));
        _ = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "m3", "g1", "Alice", "r3", "Dave", tier: "2"),
            GiftSubAnnouncementMode.Combined,
            TimeSpan.FromSeconds(2),
            ledgerCallback: (evt, _) =>
            {
                ledgerIds.Add(evt.MessageId);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        // 1.5s after third event -> sliding window has NOT expired yet.
        fakeTime.Advance(TimeSpan.FromMilliseconds(1500));
        _ = await aggregator.FlushDueWindowsAsync(cancellationToken: ct);
        _ = announcements.Should().BeEmpty();
        _ = ledgerIds.Should().Equal("m1", "m2", "m3");

        // Remaining 0.5s reaches 2s after third event -> single combined summary emitted.
        fakeTime.Advance(TimeSpan.FromMilliseconds(500));
        _ = await aggregator.FlushDueWindowsAsync(cancellationToken: ct);

        _ = announcements.Should().ContainSingle();
        _ = announcements[0].TotalCount.Should().Be(3);
        _ = announcements[0].Tier.Should().Be("2");
        _ = announcements[0].Recipients.Should().Equal("Bob", "Carol", "Dave");
        _ = announcements[0].AnnouncementMessage.Should().Be("Alice gifted 3 Tier 2 subs to Bob, Carol, Dave!");
    }

    [Fact]
    [Trait("Member", "SubmitAsync")]
    public async Task SubmitAsyncWhenDisabledModeSuppressesAnnouncementWhileInvokingLedgerCallback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        List<string> ledgerIds = [];
        List<GiftSubAnnouncementPayload> announcements = [];
        using GiftSubDebounceAggregator aggregator = new(fakeTime);
        Guid workspaceId = Guid.NewGuid();

        GiftSubSubmissionResult result = await aggregator.SubmitAsync(
            CreateGiftEvent(workspaceId, "m-disabled", "g1", "Alice", "r1", "Bob"),
            GiftSubAnnouncementMode.Disabled,
            ledgerCallback: (evt, _) =>
            {
                ledgerIds.Add(evt.MessageId);
                return ValueTask.CompletedTask;
            },
            announcementCallback: (payload, _) =>
            {
                announcements.Add(payload);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        fakeTime.Advance(TimeSpan.FromSeconds(5));
        _ = await aggregator.FlushDueWindowsAsync(cancellationToken: ct);

        _ = result.LedgerInvoked.Should().BeTrue();
        _ = result.BufferedForDebounce.Should().BeFalse();
        _ = result.AnnouncedImmediately.Should().BeFalse();
        _ = ledgerIds.Should().Equal("m-disabled");
        _ = announcements.Should().BeEmpty();
    }

    #endregion

    private static NormalizedPlatformEvent CreateGiftEvent(
        Guid workspaceId,
        string messageId,
        string gifterId,
        string gifterName,
        string recipientId,
        string recipientName,
        string tier = "1") =>
        new(
            workspaceId,
            "twitch",
            PlatformEventOrigin.Primary,
            "ch-1",
            "streamer",
            messageId,
            "gift_sub",
            ActorUserId: gifterId,
            ActorLogin: gifterId,
            ActorDisplayName: gifterName,
            TargetUserId: recipientId,
            TargetLogin: recipientId,
            TargetDisplayName: recipientName,
            Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["tier"] = tier,
            });
}
