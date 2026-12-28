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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Templates;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Templates;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Globalization;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Templates;

/// <summary>
/// Unit tests covering all 11 external integration <see cref="ICommandTagHandler"/> implementations.
/// </summary>
public sealed class IntegrationCommandTagHandlersTests
{
    #region CommerceAndCharityTags

    /// <summary>
    /// Verifies that charity, merch, and wishlist tag handlers format amounts and timestamps using workspace
    /// <c>BotCulture</c> and <c>TimeZoneId</c>, and mask surprise wishlist gifts.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task CommerceAndCharityTags_WhenLedgerPopulated_FormatWithWorkspaceCultureAndTimeZoneAndMaskSurpriseGifts()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        DateTimeOffset occurredUtc = new(2026, 8, 20, 23, 15, 0, TimeSpan.Zero);
        CultureInfo deCulture = CultureInfo.GetCultureInfo("de-DE");
        TimeZoneInfo tokyoZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");

        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceIntegrationLedgerService ledger = new(kvStore);
        await ledger.SetFormattingOptionsAsync(workspaceId, "de-DE", "Asia/Tokyo", ct);
        await ledger.SetLastCharityDonationAsync(
            workspaceId,
            new CharityDonationLedgerEntry
            {
                DonorName = "Lukas",
                Amount = 50.25m,
                Currency = "EUR",
                CharityName = "Save The Reef",
                OccurredAtUtc = occurredUtc,
            },
            ct);
        await ledger.SetCharityTotalsAsync(
            workspaceId,
            new CharityCampaignTotalsLedgerEntry
            {
                CurrentAmount = 1250.5m,
                GoalAmount = 5000m,
                Currency = "EUR",
                CharityName = "Save The Reef",
            },
            ct);
        await ledger.SetLastMerchOrderAsync(
            workspaceId,
            new MerchOrderLedgerEntry
            {
                BuyerName = "Mia",
                ItemName = "Stream Mug",
                Amount = 19.95m,
                Currency = "EUR",
                OccurredAtUtc = occurredUtc,
            },
            ct);

        ServiceCollection services = [];
        _ = services.AddSingleton<IWorkspaceIntegrationLedgerService>(ledger);
        await using ServiceProvider provider = services.BuildServiceProvider();
        StubTagEvaluationContext context = new(workspaceId, provider);
        Dictionary<string, ICommandTagHandler> handlers = IntegrationCommandTagHandlers.CreateDefaultHandlers()
            .ToDictionary(static h => h.TagName, StringComparer.OrdinalIgnoreCase);

        string expectedTimestamp = TimeZoneInfo.ConvertTime(occurredUtc, tokyoZone).ToString("g", deCulture);
        string expectedDonationAmount = CurrencyAmountHelper.FormatAmount(50.25m, "EUR", deCulture);
        string expectedTotalAmount = CurrencyAmountHelper.FormatAmount(1250.5m, "EUR", deCulture);
        string expectedGoalAmount = CurrencyAmountHelper.FormatAmount(5000m, "EUR", deCulture);
        string expectedMerchAmount = CurrencyAmountHelper.FormatAmount(19.95m, "EUR", deCulture);

        TagResult charityDonation = await handlers["last_charity_donation"].EvaluateAsync(context, [], ct);
        TagResult charityTotal = await handlers["charity_total"].EvaluateAsync(context, [], ct);
        TagResult charityGoal = await handlers["charity_goal"].EvaluateAsync(context, [], ct);
        TagResult lastMerch = await handlers["last_merch"].EvaluateAsync(context, [], ct);

        _ = charityDonation.Should().Be(TagResult.Complete($"Lukas donated {expectedDonationAmount} to Save The Reef ({expectedTimestamp})"));
        _ = charityTotal.Should().Be(TagResult.Complete(expectedTotalAmount));
        _ = charityGoal.Should().Be(TagResult.Complete(expectedGoalAmount));
        _ = lastMerch.Should().Be(TagResult.Complete($"Mia bought Stream Mug ({expectedMerchAmount}, {expectedTimestamp})"));

        await ledger.SetLastWishlistGiftAsync(
            workspaceId,
            new WishlistGiftLedgerEntry
            {
                SenderName = "Noah",
                ItemName = "Studio Microphone",
                IsSurpriseGift = false,
                Amount = 149m,
                Currency = "EUR",
                OccurredAtUtc = occurredUtc,
            },
            ct);

        TagResult normalGift = await handlers["last_wishlist_gift"].EvaluateAsync(context, [], ct);
        string expectedNormalGiftAmount = CurrencyAmountHelper.FormatAmount(149m, "EUR", deCulture);
        _ = normalGift.Should().Be(TagResult.Complete($"Noah gifted Studio Microphone ({expectedNormalGiftAmount}, {expectedTimestamp})"));

        await ledger.SetLastWishlistGiftAsync(
            workspaceId,
            new WishlistGiftLedgerEntry
            {
                SenderName = "Elena",
                ItemName = "Hidden Mystery Box",
                IsSurpriseGift = true,
                Amount = 99m,
                Currency = "EUR",
                OccurredAtUtc = occurredUtc,
            },
            ct);

        TagResult surpriseGift = await handlers["last_wishlist_gift"].EvaluateAsync(context, [], ct);
        string expectedSurpriseGiftAmount = CurrencyAmountHelper.FormatAmount(99m, "EUR", deCulture);
        _ = surpriseGift.Should().Be(TagResult.Complete($"Elena gifted {WorkspaceIntegrationLedgerService.SurpriseGiftMask} ({expectedSurpriseGiftAmount}, {expectedTimestamp})"));
        _ = surpriseGift.Value.Should().NotContain("Hidden Mystery Box");
    }

    #endregion CommerceAndCharityTags

    #region SocialTags

    /// <summary>
    /// Verifies all 6 social template tags across default summary output and optional <c>URL</c>, <c>TEXT</c>, and <c>ID</c> format modes.
    /// </summary>
    /// <param name="tagName">The social template tag name.</param>
    /// <param name="storageKind">Either <c>activity</c> or <c>platform</c>.</param>
    /// <param name="storageKey">The activity or platform key stored in the ledger.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("social_last_post", "activity", "post")]
    [InlineData("social_last_mention", "activity", "mention")]
    [InlineData("social_last_repost", "activity", "repost")]
    [InlineData("mastodon_last_post", "platform", IntegrationProviderIds.Mastodon)]
    [InlineData("bluesky_last_post", "platform", IntegrationProviderIds.Bluesky)]
    [InlineData("threads_last_post", "platform", IntegrationProviderIds.Threads)]
    [Trait("Member", "EvaluateAsync")]
    public async Task SocialTags_WhenFormatArgumentProvided_ReturnsExpectedSummaryUrlTextOrId(
        string tagName,
        string storageKind,
        string storageKey)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceIntegrationLedgerService ledger = new(kvStore);

        SocialLedgerEntry entry = new()
        {
            Id = $"{storageKey}-42",
            Text = "/cmd\nHello   world",
            Url = new Uri($"https://example.social/{storageKey}/42"),
            PlatformId = IntegrationProviderIds.Mastodon,
        };

        if (string.Equals(storageKind, "activity", StringComparison.Ordinal))
        {
            await ledger.SetLatestSocialByActivityAsync(workspaceId, storageKey, entry, ct);
        }
        else
        {
            await ledger.SetLatestSocialByPlatformAsync(workspaceId, storageKey, entry, ct);
        }

        ServiceCollection services = [];
        _ = services.AddSingleton<IWorkspaceIntegrationLedgerService>(ledger);
        await using ServiceProvider provider = services.BuildServiceProvider();
        StubTagEvaluationContext context = new(workspaceId, provider);
        ICommandTagHandler handler = IntegrationCommandTagHandlers.CreateDefaultHandlers()
            .Single(h => string.Equals(h.TagName, tagName, StringComparison.OrdinalIgnoreCase));

        TagResult defaultResult = await handler.EvaluateAsync(context, [], ct);
        TagResult urlResult = await handler.EvaluateAsync(context, [new LiteralNode("URL")], ct);
        TagResult textResult = await handler.EvaluateAsync(context, [new LiteralNode("TEXT")], ct);
        TagResult idResult = await handler.EvaluateAsync(context, [new LiteralNode("ID")], ct);
        TagResult lowerUrlResult = await handler.EvaluateAsync(context, [new LiteralNode("url")], ct);

        _ = defaultResult.Should().Be(TagResult.Complete($"cmd Hello world — https://example.social/{storageKey}/42"));
        _ = urlResult.Should().Be(TagResult.Complete($"https://example.social/{storageKey}/42"));
        _ = lowerUrlResult.Should().Be(TagResult.Complete($"https://example.social/{storageKey}/42"));
        _ = textResult.Should().Be(TagResult.Complete("cmd Hello world"));
        _ = idResult.Should().Be(TagResult.Complete($"{storageKey}-42"));
    }

    #endregion SocialTags

    #region MissingLedgerRecords

    /// <summary>
    /// Verifies that every integration tag returns <see cref="TagResult.Incomplete"/> when no ledger record exists or the ledger service is unavailable.
    /// </summary>
    /// <param name="tagName">The template tag name to evaluate.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("last_charity_donation")]
    [InlineData("charity_total")]
    [InlineData("charity_goal")]
    [InlineData("last_merch")]
    [InlineData("last_wishlist_gift")]
    [InlineData("social_last_post")]
    [InlineData("social_last_mention")]
    [InlineData("social_last_repost")]
    [InlineData("mastodon_last_post")]
    [InlineData("bluesky_last_post")]
    [InlineData("threads_last_post")]
    [Trait("Member", "EvaluateAsync")]
    public async Task AllIntegrationTags_WhenNoLedgerRecordOrServiceMissing_ReturnIncomplete(string tagName)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kvStore = new();
        WorkspaceIntegrationLedgerService ledger = new(kvStore);

        ServiceCollection services = [];
        _ = services.AddSingleton<IWorkspaceIntegrationLedgerService>(ledger);
        await using ServiceProvider provider = services.BuildServiceProvider();

        ICommandTagHandler handler = IntegrationCommandTagHandlers.CreateDefaultHandlers()
            .Single(h => string.Equals(h.TagName, tagName, StringComparison.OrdinalIgnoreCase));

        TagResult emptyLedgerResult = await handler.EvaluateAsync(new StubTagEvaluationContext(workspaceId, provider), [], ct);
        TagResult missingServiceResult = await handler.EvaluateAsync(new StubTagEvaluationContext(workspaceId, serviceProvider: null), [], ct);

        _ = emptyLedgerResult.Should().Be(TagResult.Incomplete);
        _ = missingServiceResult.Should().Be(TagResult.Incomplete);
    }

    #endregion MissingLedgerRecords
}
