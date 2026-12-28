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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Events;
using StreamActions.Core.Events;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Globalization;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Services;

/// <summary>
/// Unit and event-bus integration tests for <see cref="WorkspaceTipProvider"/>,
/// <see cref="WorkspaceIntegrationLedgerService"/>, and <see cref="IntegrationLedgerEventSubscriber"/>.
/// </summary>
public sealed class WorkspaceTipAndLedgerTests
{
    #region GetLastTipSummaryAsync

    /// <summary>
    /// Verifies that <see cref="WorkspaceTipProvider.GetLastTipSummaryAsync"/> returns <see langword="null"/>
    /// when the workspace identifier is empty or no tip has been recorded.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "GetLastTipSummaryAsync")]
    public async Task GetLastTipSummaryAsync_WhenEmptyWorkspaceOrNoTip_ReturnsNull()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceIntegrationLedgerService ledger = new(kvStore);
        WorkspaceTipProvider tipProvider = new(ledger);

        string? emptyWorkspaceResult = await tipProvider.GetLastTipSummaryAsync(Guid.Empty, ct);
        string? missingTipResult = await tipProvider.GetLastTipSummaryAsync(Guid.NewGuid(), ct);

        _ = emptyWorkspaceResult.Should().BeNull();
        _ = missingTipResult.Should().BeNull();
    }

    /// <summary>
    /// Verifies that <see cref="WorkspaceTipProvider.GetLastTipSummaryAsync"/> formats monetary amounts using the workspace
    /// <c>BotCulture</c> and sanitizes supporter messages for single-line chat display.
    /// </summary>
    /// <param name="cultureName">The workspace BCP-47 culture name.</param>
    /// <param name="currencyCode">The ISO-4217 currency code.</param>
    /// <param name="amount">The monetary tip amount.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("en-US", "USD", 25.5)]
    [InlineData("de-DE", "EUR", 1234.5)]
    [Trait("Member", "GetLastTipSummaryAsync")]
    public async Task GetLastTipSummaryAsync_WhenTipRecorded_FormatsWithWorkspaceBotCultureAndSanitizesMessage(
        string cultureName,
        string currencyCode,
        double amount)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        decimal decimalAmount = Convert.ToDecimal(amount, CultureInfo.InvariantCulture);
        CultureInfo culture = CultureInfo.GetCultureInfo(cultureName);

        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceIntegrationLedgerService ledger = new(kvStore);
        await ledger.SetFormattingOptionsAsync(workspaceId, cultureName, "UTC", ct);
        await ledger.SetLastTipAsync(
            workspaceId,
            new TipLedgerEntry
            {
                DonorName = "Alice",
                Amount = decimalAmount,
                Currency = currencyCode,
                Message = "/ban\nGreat   stream!",
                Provider = IntegrationProviderIds.KoFi,
            },
            ct);

        WorkspaceTipProvider tipProvider = new(ledger);
        string? summary = await tipProvider.GetLastTipSummaryAsync(workspaceId, ct);

        string expectedAmount = CurrencyAmountHelper.FormatAmount(decimalAmount, currencyCode, culture);
        _ = summary.Should().Be($"Alice tipped {expectedAmount} — ban Great stream!");
    }

    #endregion GetLastTipSummaryAsync

    #region IntegrationLedgerEventSubscriber

    /// <summary>
    /// Verifies that <see cref="IntegrationLedgerEventSubscriber"/> consumes events from <see cref="InMemoryEventBus"/>
    /// and persists tip, charity donation, campaign totals, merch order, wishlist gift (normal and surprise masked),
    /// and social post/mention/repost records by activity and platform.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleEventAsync")]
    public async Task IntegrationLedgerEventSubscriber_WhenLiveEventsPublished_PersistsAllIntegrationLedgers()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        DateTimeOffset fixedUtc = new(2026, 7, 10, 15, 30, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(fixedUtc);
        InMemoryWorkspaceKeyValueStore kvStore = new();
        TaskCompletionSource allWritesCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int writeCount = 0;
        const int expectedWrites = 15;
        kvStore.OnSet = (wsId, table, section, variable, storedValue) =>
        {
            _ = storedValue;
            if (wsId == workspaceId
                && string.Equals(table, WorkspaceIntegrationLedgerService.TableName, StringComparison.Ordinal)
                && !string.Equals(section, "preferences", StringComparison.Ordinal)
                && Interlocked.Increment(ref writeCount) >= expectedWrites)
            {
                _ = allWritesCompleted.TrySetResult();
            }
        };

        WorkspaceIntegrationLedgerService ledger = new(kvStore);
        await ledger.SetFormattingOptionsAsync(workspaceId, "en-US", "UTC", ct);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using IntegrationLedgerEventSubscriber subscriber = new(eventBus, ledger, timeProvider);
        await subscriber.StartAsync(ct);

        try
        {
            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Streamlabs,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "tip-1",
                    "tip",
                    ActorDisplayName: "SupporterOne",
                    ViewerMessageText: "Keep it up!",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Streamlabs,
                        [IntegrationMetadataKeys.AmountMinorUnits] = "1575",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Tiltify,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "charity-1",
                    "charity.donation",
                    ActorDisplayName: "DonorTwo",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Tiltify,
                        [IntegrationMetadataKeys.Amount] = "50.00",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                        ["charity_name"] = "Extra Life",
                        ["current_amount"] = "425.00",
                        ["goal_amount"] = "1000.00",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Fourthwall,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "merch-1",
                    "merch.order",
                    ActorDisplayName: "BuyerThree",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Fourthwall,
                        [IntegrationMetadataKeys.ItemName] = "Hoodie",
                        [IntegrationMetadataKeys.Amount] = "45.00",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Throne,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "wish-normal",
                    "wishlist.gift",
                    ActorDisplayName: "GifterFour",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Throne,
                        [IntegrationMetadataKeys.ItemName] = "Mechanical Keyboard",
                        [IntegrationMetadataKeys.Amount] = "120.00",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Mastodon,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "soc-masto-post",
                    "social.post",
                    ActorLogin: "@streamer",
                    ActorDisplayName: "Streamer",
                    ViewerMessageText: "Going live on Mastodon",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Mastodon,
                        [IntegrationMetadataKeys.ExternalEventId] = "masto-100",
                        [IntegrationMetadataKeys.SocialItemUrl] = "https://mastodon.social/@streamer/100",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Bluesky,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "soc-bsky-post",
                    "social.post",
                    ActorLogin: "streamer.bsky.social",
                    ViewerMessageText: "Bluesky update",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Bluesky,
                        [IntegrationMetadataKeys.ExternalEventId] = "bsky-200",
                        [IntegrationMetadataKeys.SocialItemUrl] = "https://bsky.app/profile/streamer/post/200",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Threads,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "soc-threads-post",
                    "social.post",
                    ActorLogin: "streamer",
                    ViewerMessageText: "Threads update",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Threads,
                        [IntegrationMetadataKeys.ExternalEventId] = "threads-300",
                        [IntegrationMetadataKeys.SocialItemUrl] = "https://www.threads.net/@streamer/post/300",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Bluesky,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "soc-bsky-mention",
                    "social.mention",
                    ActorLogin: "fan.bsky.social",
                    ViewerMessageText: "Great show!",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Bluesky,
                        [IntegrationMetadataKeys.ExternalEventId] = "bsky-mention-1",
                        [IntegrationMetadataKeys.SocialItemUrl] = "https://bsky.app/profile/fan/post/1",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Threads,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "soc-threads-repost",
                    "social.repost",
                    ActorLogin: "supporter",
                    ViewerMessageText: "Boosted post",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Threads,
                        [IntegrationMetadataKeys.ExternalEventId] = "threads-repost-1",
                        [IntegrationMetadataKeys.SocialItemUrl] = "https://www.threads.net/@supporter/post/1",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Throne,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "wish-surprise",
                    "wishlist.gift",
                    ActorDisplayName: "SecretFriend",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Throne,
                        [IntegrationMetadataKeys.ItemName] = "Classified Headset",
                        ["isSurpriseGift"] = "true",
                        [IntegrationMetadataKeys.Amount] = "200.00",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                    }),
                ct);

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Throne,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "wish-normal-2",
                    "wishlist.gift",
                    ActorDisplayName: "FinalGifter",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Throne,
                        [IntegrationMetadataKeys.ItemName] = "Desk Lamp",
                        [IntegrationMetadataKeys.Amount] = "39.99",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                    }),
                ct);

            await allWritesCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            TipLedgerEntry? tip = await ledger.GetLastTipAsync(workspaceId, ct);
            _ = tip.Should().NotBeNull();
            _ = tip.DonorName.Should().Be("SupporterOne");
            _ = tip.Amount.Should().Be(15.75m);
            _ = tip.Currency.Should().Be("USD");
            _ = tip.Message.Should().Be("Keep it up!");

            CharityDonationLedgerEntry? donation = await ledger.GetLastCharityDonationAsync(workspaceId, ct);
            _ = donation.Should().NotBeNull();
            _ = donation.DonorName.Should().Be("DonorTwo");
            _ = donation.Amount.Should().Be(50.00m);
            _ = donation.CharityName.Should().Be("Extra Life");

            CharityCampaignTotalsLedgerEntry? totals = await ledger.GetCharityTotalsAsync(workspaceId, ct);
            _ = totals.Should().NotBeNull();
            _ = totals.CurrentAmount.Should().Be(425.00m);
            _ = totals.GoalAmount.Should().Be(1000.00m);

            MerchOrderLedgerEntry? merch = await ledger.GetLastMerchOrderAsync(workspaceId, ct);
            _ = merch.Should().NotBeNull();
            _ = merch.BuyerName.Should().Be("BuyerThree");
            _ = merch.ItemName.Should().Be("Hoodie");
            _ = merch.Amount.Should().Be(45.00m);

            WishlistGiftLedgerEntry? gift = await ledger.GetLastWishlistGiftAsync(workspaceId, ct);
            _ = gift.Should().NotBeNull();
            _ = gift.SenderName.Should().Be("FinalGifter");
            _ = gift.ItemName.Should().Be("Desk Lamp");
            _ = gift.IsSurpriseGift.Should().BeFalse();

            SocialLedgerEntry? mention = await ledger.GetLatestSocialByActivityAsync(workspaceId, "mention", ct);
            _ = mention.Should().NotBeNull();
            _ = mention.Id.Should().Be("bsky-mention-1");

            SocialLedgerEntry? repost = await ledger.GetLatestSocialByActivityAsync(workspaceId, "repost", ct);
            _ = repost.Should().NotBeNull();
            _ = repost.Id.Should().Be("threads-repost-1");

            SocialLedgerEntry? latestPost = await ledger.GetLatestSocialByActivityAsync(workspaceId, "post", ct);
            _ = latestPost.Should().NotBeNull();
            _ = latestPost.Id.Should().BeOneOf("masto-100", "bsky-200", "threads-300");

            _ = (await ledger.GetLatestSocialByPlatformAsync(workspaceId, IntegrationProviderIds.Mastodon, ct))?.Id.Should().Be("masto-100");
            _ = (await ledger.GetLatestSocialByPlatformAsync(workspaceId, IntegrationProviderIds.Bluesky, ct))?.Id.Should().Be("bsky-200");
            _ = (await ledger.GetLatestSocialByPlatformAsync(workspaceId, IntegrationProviderIds.Threads, ct))?.Id.Should().Be("threads-300");
        }
        finally
        {
            await subscriber.StopAsync(ct);
        }
    }

    /// <summary>
    /// Verifies that wishlist surprise gifts are masked both during event ingestion and when stored directly via <see cref="WorkspaceIntegrationLedgerService"/>.
    /// </summary>
    /// <param name="metadataKey">The surprise metadata flag key.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("is_surprise")]
    [InlineData("isSurpriseGift")]
    [Trait("Member", "HandleEventAsync")]
    public async Task IntegrationLedgerEventSubscriber_WhenSurpriseWishlistGiftReceived_MasksItemName(string metadataKey)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceIntegrationLedgerService ledger = new(kvStore);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using IntegrationLedgerEventSubscriber subscriber = new(eventBus, ledger);

        await subscriber.HandleEventAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                IntegrationProviderIds.Throne,
                PlatformEventOrigin.Primary,
                "chan",
                "chan",
                "wish-secret",
                "wishlist.gift",
                ActorDisplayName: "MysterySender",
                Metadata: new Dictionary<string, string>
                {
                    [IntegrationMetadataKeys.ProviderId] = IntegrationProviderIds.Throne,
                    [IntegrationMetadataKeys.ItemName] = "Top Secret Console",
                    [metadataKey] = "true",
                }),
            ct);

        WishlistGiftLedgerEntry? gift = await ledger.GetLastWishlistGiftAsync(workspaceId, ct);
        _ = gift.Should().NotBeNull();
        _ = gift.IsSurpriseGift.Should().BeTrue();
        _ = gift.ItemName.Should().Be(WorkspaceIntegrationLedgerService.SurpriseGiftMask);
    }

    /// <summary>
    /// Verifies that <see cref="IntegrationLedgerEventSubscriber"/> ignores synthetic events tagged with <c>isTest == "true"</c>
    /// and never mutates persisted workspace ledgers.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleEventAsync")]
    public async Task IntegrationLedgerEventSubscriber_WhenIsTestTrue_IgnoresEventWithoutMutatingLedger()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        DateTimeOffset fixedUtc = new(2026, 7, 10, 16, 0, 0, TimeSpan.Zero);
        InMemoryWorkspaceKeyValueStore kvStore = new();
        TaskCompletionSource sentinelWritten = new(TaskCreationOptions.RunContinuationsAsynchronously);
        kvStore.OnSet = (wsId, table, section, variable, value) =>
        {
            if (wsId == workspaceId
                && string.Equals(table, WorkspaceIntegrationLedgerService.TableName, StringComparison.Ordinal)
                && string.Equals(section, "tips", StringComparison.Ordinal)
                && value.Contains("RealTipper", StringComparison.Ordinal))
            {
                _ = sentinelWritten.TrySetResult();
            }
        };

        WorkspaceIntegrationLedgerService ledger = new(kvStore);
        await ledger.SetLastTipAsync(
            workspaceId,
            new TipLedgerEntry
            {
                DonorName = "BaselineTipper",
                Amount = 5m,
                Currency = "USD",
                Provider = IntegrationProviderIds.KoFi,
            },
            ct);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using IntegrationLedgerEventSubscriber subscriber = new(eventBus, ledger, new FakeTimeProvider(fixedUtc));
        await subscriber.StartAsync(ct);

        try
        {
            string[] testEventTypes = ["tip", "charity.donation", "charity.progress", "merch.order", "wishlist.gift", "social.post"];
            foreach (string eventType in testEventTypes)
            {
                await eventBus.PublishAsync(
                    new NormalizedPlatformEvent(
                        workspaceId,
                        IntegrationProviderIds.Streamlabs,
                        PlatformEventOrigin.Primary,
                        "chan",
                        "chan",
                        $"test-{eventType}",
                        eventType,
                        ActorDisplayName: "FakeTestActor",
                        ViewerMessageText: "Synthetic",
                        OccurredAtUtc: fixedUtc,
                        Metadata: new Dictionary<string, string>
                        {
                            ["isTest"] = "true",
                            [IntegrationMetadataKeys.Amount] = "999.00",
                            [IntegrationMetadataKeys.CurrencyCode] = "USD",
                            ["current_amount"] = "9999.00",
                            ["goal_amount"] = "10000.00",
                        }),
                    ct);
            }

            await eventBus.PublishAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    IntegrationProviderIds.Streamlabs,
                    PlatformEventOrigin.Primary,
                    "chan",
                    "chan",
                    "real-sentinel",
                    "tip",
                    ActorDisplayName: "RealTipper",
                    OccurredAtUtc: fixedUtc,
                    Metadata: new Dictionary<string, string>
                    {
                        [IntegrationMetadataKeys.Amount] = "10.00",
                        [IntegrationMetadataKeys.CurrencyCode] = "USD",
                    }),
                ct);

            await sentinelWritten.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            _ = (await ledger.GetLastTipAsync(workspaceId, ct))?.DonorName.Should().Be("RealTipper");
            _ = (await ledger.GetLastCharityDonationAsync(workspaceId, ct)).Should().BeNull();
            _ = (await ledger.GetCharityTotalsAsync(workspaceId, ct)).Should().BeNull();
            _ = (await ledger.GetLastMerchOrderAsync(workspaceId, ct)).Should().BeNull();
            _ = (await ledger.GetLastWishlistGiftAsync(workspaceId, ct)).Should().BeNull();
            _ = (await ledger.GetLatestSocialByActivityAsync(workspaceId, "post", ct)).Should().BeNull();
        }
        finally
        {
            await subscriber.StopAsync(ct);
        }
    }

    #endregion IntegrationLedgerEventSubscriber
}
