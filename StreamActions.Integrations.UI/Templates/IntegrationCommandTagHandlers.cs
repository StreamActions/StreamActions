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

using StreamActions.Abstractions.Templates;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Services;
using System.Globalization;

namespace StreamActions.Integrations.UI.Templates;

/// <summary>
/// Factory exposing all 11 external integration <see cref="ICommandTagHandler"/> instances for charity, merch,
/// wishlist gifts, and social media activity.
/// </summary>
public static class IntegrationCommandTagHandlers
{
    /// <summary>
    /// Creates all 11 integration <see cref="ICommandTagHandler"/> instances.
    /// </summary>
    /// <returns>The list of integration template tag handlers.</returns>
    public static IReadOnlyList<ICommandTagHandler> CreateDefaultHandlers() =>
    [
        new LastCharityDonationTagHandler(),
        new CharityTotalTagHandler(),
        new CharityGoalTagHandler(),
        new LastMerchTagHandler(),
        new LastWishlistGiftTagHandler(),
        new SocialLastPostTagHandler(),
        new SocialLastMentionTagHandler(),
        new SocialLastRepostTagHandler(),
        new MastodonLastPostTagHandler(),
        new BlueskyLastPostTagHandler(),
        new ThreadsLastPostTagHandler(),
    ];

    /// <summary>
    /// Evaluates a social ledger template tag with optional <c>URL</c>, <c>TEXT</c>, or <c>ID</c> formatting mode.
    /// </summary>
    /// <param name="context">The runtime tag evaluation context.</param>
    /// <param name="unevaluatedArgs">Unevaluated AST arguments passed to the tag.</param>
    /// <param name="memoKey">Per-evaluation memoization key.</param>
    /// <param name="loader">Asynchronous loader retrieving the target <see cref="SocialLedgerEntry"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The formatted <see cref="TagResult"/>.</returns>
    internal static async ValueTask<TagResult> EvaluateSocialEntryAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        string memoKey,
        Func<IWorkspaceIntegrationLedgerService, CancellationToken, ValueTask<SocialLedgerEntry?>> loader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IWorkspaceIntegrationLedgerService? ledgerService = context.GetService<IWorkspaceIntegrationLedgerService>();
        if (ledgerService is null)
        {
            return TagResult.Incomplete;
        }

        string? formatMode = null;
        if (unevaluatedArgs.Count > 0)
        {
            TagResult argResult = await unevaluatedArgs[0].EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            if (!argResult.IsComplete)
            {
                return argResult;
            }

            formatMode = argResult.Value?.Trim();
        }

        SocialLedgerEntry? entry = await context.GetOrComputeMemoizedAsync<SocialLedgerEntry?>(
            memoKey,
            ct => loader(ledgerService, ct),
            cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            return TagResult.Incomplete;
        }

        string url = entry.Url?.ToString() ?? string.Empty;
        string text = SocialTextSanitizer.SanitizeForChat(entry.Text);
        string id = entry.Id ?? string.Empty;

        string formatted = formatMode?.ToUpperInvariant() switch
        {
            "URL" => url,
            "TEXT" => text,
            "ID" => id,
            _ => FormatDefaultSocialSummary(text, url, id),
        };

        return TagResult.FromNonEmpty(formatted);
    }

    /// <summary>
    /// Formats a UTC timestamp using the workspace culture and timezone.
    /// </summary>
    /// <param name="timestampUtc">The UTC timestamp to format.</param>
    /// <param name="culture">The workspace <see cref="CultureInfo"/>.</param>
    /// <param name="timeZone">The workspace <see cref="TimeZoneInfo"/>.</param>
    /// <returns>The localized date/time string, or empty when <paramref name="timestampUtc"/> is unset.</returns>
    internal static string FormatTimestamp(DateTimeOffset? timestampUtc, CultureInfo culture, TimeZoneInfo timeZone)
    {
        if (!timestampUtc.HasValue || timestampUtc.Value == default)
        {
            return string.Empty;
        }

        DateTimeOffset converted = TimeZoneInfo.ConvertTime(timestampUtc.Value.ToUniversalTime(), timeZone);
        return converted.ToString("g", culture);
    }

    /// <summary>
    /// Formats a monetary amount using the workspace <see cref="CultureInfo"/>.
    /// </summary>
    /// <param name="amount">The monetary amount.</param>
    /// <param name="currencyCode">The ISO-4217 currency code.</param>
    /// <param name="culture">The workspace display culture.</param>
    /// <returns>The formatted currency string.</returns>
    internal static string FormatAmount(decimal amount, string? currencyCode, CultureInfo culture) =>
        CurrencyAmountHelper.FormatAmount(amount, currencyCode, culture);

    /// <summary>
    /// Builds the default display summary for a social item when no explicit format argument is supplied.
    /// </summary>
    /// <param name="text">The sanitized item text.</param>
    /// <param name="url">The canonical item URL string.</param>
    /// <param name="id">The item identifier string.</param>
    /// <returns>The formatted summary string.</returns>
    private static string FormatDefaultSocialSummary(string text, string url, string id)
    {
        bool hasText = !string.IsNullOrWhiteSpace(text);
        bool hasUrl = !string.IsNullOrWhiteSpace(url);

        return hasText && hasUrl ? $"{text} — {url}" : hasText ? text : hasUrl ? url : id;
    }
}

/// <summary>
/// Handles the <c>{last_charity_donation}</c> template tag.
/// </summary>
/// <example>
/// <code>{last_charity_donation}</code>
/// </example>
public sealed class LastCharityDonationTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "last_charity_donation";

    /// <inheritdoc/>
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IWorkspaceIntegrationLedgerService? ledgerService = context.GetService<IWorkspaceIntegrationLedgerService>();
        if (ledgerService is null)
        {
            return TagResult.Incomplete;
        }

        CharityDonationLedgerEntry? donation = await ledgerService.GetLastCharityDonationAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (donation is null)
        {
            return TagResult.Incomplete;
        }

        (CultureInfo culture, TimeZoneInfo timeZone) = await ledgerService.GetFormattingOptionsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string donor = string.IsNullOrWhiteSpace(donation.DonorName) ? "Anonymous" : donation.DonorName.Trim();
        string amount = IntegrationCommandTagHandlers.FormatAmount(donation.Amount ?? 0m, donation.Currency, culture);
        string charityPart = string.IsNullOrWhiteSpace(donation.CharityName) ? string.Empty : $" to {donation.CharityName.Trim()}";
        string timestamp = IntegrationCommandTagHandlers.FormatTimestamp(donation.OccurredAtUtc, culture, timeZone);

        return string.IsNullOrWhiteSpace(timestamp)
            ? TagResult.FromNonEmpty($"{donor} donated {amount}{charityPart}")
            : TagResult.FromNonEmpty($"{donor} donated {amount}{charityPart} ({timestamp})");
    }
}

/// <summary>
/// Handles the <c>{charity_total}</c> template tag.
/// </summary>
/// <example>
/// <code>{charity_total}</code>
/// </example>
public sealed class CharityTotalTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "charity_total";

    /// <inheritdoc/>
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IWorkspaceIntegrationLedgerService? ledgerService = context.GetService<IWorkspaceIntegrationLedgerService>();
        if (ledgerService is null)
        {
            return TagResult.Incomplete;
        }

        CharityCampaignTotalsLedgerEntry? totals = await ledgerService.GetCharityTotalsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (totals is null || !totals.CurrentAmount.HasValue)
        {
            return TagResult.Incomplete;
        }

        (CultureInfo culture, TimeZoneInfo _) = await ledgerService.GetFormattingOptionsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        return TagResult.FromNonEmpty(IntegrationCommandTagHandlers.FormatAmount(totals.CurrentAmount.Value, totals.Currency, culture));
    }
}

/// <summary>
/// Handles the <c>{charity_goal}</c> template tag.
/// </summary>
/// <example>
/// <code>{charity_goal}</code>
/// </example>
public sealed class CharityGoalTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "charity_goal";

    /// <inheritdoc/>
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IWorkspaceIntegrationLedgerService? ledgerService = context.GetService<IWorkspaceIntegrationLedgerService>();
        if (ledgerService is null)
        {
            return TagResult.Incomplete;
        }

        CharityCampaignTotalsLedgerEntry? totals = await ledgerService.GetCharityTotalsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (totals is null || !totals.GoalAmount.HasValue)
        {
            return TagResult.Incomplete;
        }

        (CultureInfo culture, TimeZoneInfo _) = await ledgerService.GetFormattingOptionsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        return TagResult.FromNonEmpty(IntegrationCommandTagHandlers.FormatAmount(totals.GoalAmount.Value, totals.Currency, culture));
    }
}

/// <summary>
/// Handles the <c>{last_merch}</c> template tag.
/// </summary>
/// <example>
/// <code>{last_merch}</code>
/// </example>
public sealed class LastMerchTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "last_merch";

    /// <inheritdoc/>
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IWorkspaceIntegrationLedgerService? ledgerService = context.GetService<IWorkspaceIntegrationLedgerService>();
        if (ledgerService is null)
        {
            return TagResult.Incomplete;
        }

        MerchOrderLedgerEntry? order = await ledgerService.GetLastMerchOrderAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return TagResult.Incomplete;
        }

        (CultureInfo culture, TimeZoneInfo timeZone) = await ledgerService.GetFormattingOptionsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string buyer = string.IsNullOrWhiteSpace(order.BuyerName) ? "Anonymous" : order.BuyerName.Trim();
        string item = string.IsNullOrWhiteSpace(order.ItemName) ? "merch" : order.ItemName.Trim();
        string timestamp = IntegrationCommandTagHandlers.FormatTimestamp(order.OccurredAtUtc, culture, timeZone);
        string amount = order.Amount.HasValue
            ? IntegrationCommandTagHandlers.FormatAmount(order.Amount.Value, order.Currency, culture)
            : string.Empty;

        string suffix = (string.IsNullOrWhiteSpace(amount), string.IsNullOrWhiteSpace(timestamp)) switch
        {
            (false, false) => $" ({amount}, {timestamp})",
            (false, true) => $" ({amount})",
            (true, false) => $" ({timestamp})",
            _ => string.Empty,
        };

        return TagResult.FromNonEmpty($"{buyer} bought {item}{suffix}");
    }
}

/// <summary>
/// Handles the <c>{last_wishlist_gift}</c> template tag, concealing item names for surprise gifts.
/// </summary>
/// <example>
/// <code>{last_wishlist_gift}</code>
/// </example>
public sealed class LastWishlistGiftTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "last_wishlist_gift";

    /// <inheritdoc/>
    public async ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        IWorkspaceIntegrationLedgerService? ledgerService = context.GetService<IWorkspaceIntegrationLedgerService>();
        if (ledgerService is null)
        {
            return TagResult.Incomplete;
        }

        WishlistGiftLedgerEntry? gift = await ledgerService.GetLastWishlistGiftAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (gift is null)
        {
            return TagResult.Incomplete;
        }

        (CultureInfo culture, TimeZoneInfo timeZone) = await ledgerService.GetFormattingOptionsAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string sender = string.IsNullOrWhiteSpace(gift.SenderName) ? "Anonymous" : gift.SenderName.Trim();
        string item = gift.IsSurpriseGift == true || string.IsNullOrWhiteSpace(gift.ItemName)
            ? WorkspaceIntegrationLedgerService.SurpriseGiftMask
            : gift.ItemName.Trim();
        string timestamp = IntegrationCommandTagHandlers.FormatTimestamp(gift.OccurredAtUtc, culture, timeZone);
        string amount = gift.Amount.HasValue
            ? IntegrationCommandTagHandlers.FormatAmount(gift.Amount.Value, gift.Currency, culture)
            : string.Empty;

        string suffix = (string.IsNullOrWhiteSpace(amount), string.IsNullOrWhiteSpace(timestamp)) switch
        {
            (false, false) => $" ({amount}, {timestamp})",
            (false, true) => $" ({amount})",
            (true, false) => $" ({timestamp})",
            _ => string.Empty,
        };

        return TagResult.FromNonEmpty($"{sender} gifted {item}{suffix}");
    }
}

/// <summary>
/// Handles the <c>{social_last_post}</c> template tag.
/// </summary>
/// <example>
/// <code>{social_last_post}</code>
/// <code>{social_last_post "URL"}</code>
/// <code>{social_last_post "TEXT"}</code>
/// </example>
public sealed class SocialLastPostTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "social_last_post";

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return IntegrationCommandTagHandlers.EvaluateSocialEntryAsync(
            context,
            unevaluatedArgs,
            $"integrations:tag:social:activity:{context.WorkspaceId}:post",
            (ledger, ct) => ledger.GetLatestSocialByActivityAsync(context.WorkspaceId, "post", ct),
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{social_last_mention}</c> template tag.
/// </summary>
/// <example>
/// <code>{social_last_mention}</code>
/// <code>{social_last_mention "URL"}</code>
/// <code>{social_last_mention "TEXT"}</code>
/// </example>
public sealed class SocialLastMentionTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "social_last_mention";

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return IntegrationCommandTagHandlers.EvaluateSocialEntryAsync(
            context,
            unevaluatedArgs,
            $"integrations:tag:social:activity:{context.WorkspaceId}:mention",
            (ledger, ct) => ledger.GetLatestSocialByActivityAsync(context.WorkspaceId, "mention", ct),
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{social_last_repost}</c> template tag.
/// </summary>
/// <example>
/// <code>{social_last_repost}</code>
/// <code>{social_last_repost "URL"}</code>
/// <code>{social_last_repost "TEXT"}</code>
/// </example>
public sealed class SocialLastRepostTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "social_last_repost";

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return IntegrationCommandTagHandlers.EvaluateSocialEntryAsync(
            context,
            unevaluatedArgs,
            $"integrations:tag:social:activity:{context.WorkspaceId}:repost",
            (ledger, ct) => ledger.GetLatestSocialByActivityAsync(context.WorkspaceId, "repost", ct),
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{mastodon_last_post}</c> template tag.
/// </summary>
/// <example>
/// <code>{mastodon_last_post}</code>
/// <code>{mastodon_last_post "URL"}</code>
/// <code>{mastodon_last_post "TEXT"}</code>
/// </example>
public sealed class MastodonLastPostTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "mastodon_last_post";

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return IntegrationCommandTagHandlers.EvaluateSocialEntryAsync(
            context,
            unevaluatedArgs,
            $"integrations:tag:social:platform:{context.WorkspaceId}:{IntegrationProviderIds.Mastodon}",
            (ledger, ct) => ledger.GetLatestSocialByPlatformAsync(context.WorkspaceId, IntegrationProviderIds.Mastodon, ct),
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{bluesky_last_post}</c> template tag.
/// </summary>
/// <example>
/// <code>{bluesky_last_post}</code>
/// <code>{bluesky_last_post "URL"}</code>
/// <code>{bluesky_last_post "TEXT"}</code>
/// </example>
public sealed class BlueskyLastPostTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "bluesky_last_post";

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return IntegrationCommandTagHandlers.EvaluateSocialEntryAsync(
            context,
            unevaluatedArgs,
            $"integrations:tag:social:platform:{context.WorkspaceId}:{IntegrationProviderIds.Bluesky}",
            (ledger, ct) => ledger.GetLatestSocialByPlatformAsync(context.WorkspaceId, IntegrationProviderIds.Bluesky, ct),
            cancellationToken);
    }
}

/// <summary>
/// Handles the <c>{threads_last_post}</c> template tag.
/// </summary>
/// <example>
/// <code>{threads_last_post}</code>
/// <code>{threads_last_post "URL"}</code>
/// <code>{threads_last_post "TEXT"}</code>
/// </example>
public sealed class ThreadsLastPostTagHandler : ICommandTagHandler
{
    /// <inheritdoc/>
    public string TagName => "threads_last_post";

    /// <inheritdoc/>
    public ValueTask<TagResult> EvaluateAsync(
        ITagEvaluationContext context,
        IReadOnlyList<TemplateNode> unevaluatedArgs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(unevaluatedArgs);

        return IntegrationCommandTagHandlers.EvaluateSocialEntryAsync(
            context,
            unevaluatedArgs,
            $"integrations:tag:social:platform:{context.WorkspaceId}:{IntegrationProviderIds.Threads}",
            (ledger, ct) => ledger.GetLatestSocialByPlatformAsync(context.WorkspaceId, IntegrationProviderIds.Threads, ct),
            cancellationToken);
    }
}
