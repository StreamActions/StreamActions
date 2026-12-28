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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Represents the most recent tip or donation recorded in a workspace's integration ledger.
/// </summary>
public sealed record TipLedgerEntry
{
    /// <summary>
    /// Gets the donor or supporter display name.
    /// </summary>
    public string? DonorName { get; init; }

    /// <summary>
    /// Gets the numeric monetary amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the pre-formatted display amount string using workspace culture.
    /// </summary>
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the optional supporter message attached to the tip.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the originating integration provider identifier.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the tip occurred.
    /// </summary>
    public DateTimeOffset? OccurredAtUtc { get; init; }
}

/// <summary>
/// Represents the most recent charity donation recorded in a workspace's integration ledger.
/// </summary>
public sealed record CharityDonationLedgerEntry
{
    /// <summary>
    /// Gets the donor display name.
    /// </summary>
    public string? DonorName { get; init; }

    /// <summary>
    /// Gets the numeric monetary amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the pre-formatted display amount string using workspace culture.
    /// </summary>
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the charity or campaign name associated with the donation.
    /// </summary>
    public string? CharityName { get; init; }

    /// <summary>
    /// Gets the originating integration provider identifier.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the charity donation occurred.
    /// </summary>
    public DateTimeOffset? OccurredAtUtc { get; init; }
}

/// <summary>
/// Represents the latest charity campaign fundraising totals recorded in a workspace's integration ledger.
/// </summary>
public sealed record CharityCampaignTotalsLedgerEntry
{
    /// <summary>
    /// Gets the total amount raised so far.
    /// </summary>
    public decimal? CurrentAmount { get; init; }

    /// <summary>
    /// Gets the fundraising target goal amount, if configured.
    /// </summary>
    public decimal? GoalAmount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the charity or campaign name.
    /// </summary>
    public string? CharityName { get; init; }

    /// <summary>
    /// Gets the originating integration provider identifier.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the totals were last updated.
    /// </summary>
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

/// <summary>
/// Represents the most recent merchandise order recorded in a workspace's integration ledger.
/// </summary>
public sealed record MerchOrderLedgerEntry
{
    /// <summary>
    /// Gets the buyer display name.
    /// </summary>
    public string? BuyerName { get; init; }

    /// <summary>
    /// Gets the purchased item or order summary name.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets the numeric monetary amount.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the pre-formatted display amount string using workspace culture.
    /// </summary>
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the originating integration provider identifier.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the merchandise order occurred.
    /// </summary>
    public DateTimeOffset? OccurredAtUtc { get; init; }
}

/// <summary>
/// Represents the most recent wishlist gift recorded in a workspace's integration ledger.
/// </summary>
public sealed record WishlistGiftLedgerEntry
{
    /// <summary>
    /// Gets the sender display name.
    /// </summary>
    public string? SenderName { get; init; }

    /// <summary>
    /// Gets the gift item name, masked with <see cref="WorkspaceIntegrationLedgerService.SurpriseGiftMask"/> when <see cref="IsSurpriseGift"/> is <see langword="true"/>.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets a value indicating whether the gift was marked as a surprise gift and must conceal the item name.
    /// </summary>
    public bool? IsSurpriseGift { get; init; }

    /// <summary>
    /// Gets the numeric monetary amount, when provided.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the pre-formatted display amount string using workspace culture.
    /// </summary>
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the originating integration provider identifier.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the wishlist gift occurred.
    /// </summary>
    public DateTimeOffset? OccurredAtUtc { get; init; }
}

/// <summary>
/// Represents the latest social media item recorded for an activity type or platform in a workspace's integration ledger.
/// </summary>
public sealed record SocialLedgerEntry
{
    /// <summary>
    /// Gets the platform-specific unique identifier of the social item.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the author handle or username.
    /// </summary>
    public string? AuthorName { get; init; }

    /// <summary>
    /// Gets the author display name.
    /// </summary>
    public string? AuthorDisplayName { get; init; }

    /// <summary>
    /// Gets the plain-text body content of the social item.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Gets the canonical web URI for viewing the social item.
    /// </summary>
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the canonical lowercase social platform identifier (<c>mastodon</c>, <c>bluesky</c>, or <c>threads</c>).
    /// </summary>
    public string? PlatformId { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the social item was created.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Persists and retrieves per-workspace latest integration records and formatting preferences in Tier-B key-value storage.
/// </summary>
public interface IWorkspaceIntegrationLedgerService
{
    /// <summary>
    /// Retrieves the latest tip recorded for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="TipLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<TipLedgerEntry?> GetLastTipAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest tip for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="entry">The tip ledger entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetLastTipAsync(Guid workspaceId, TipLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest charity donation recorded for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="CharityDonationLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<CharityDonationLedgerEntry?> GetLastCharityDonationAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest charity donation for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="entry">The charity donation ledger entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetLastCharityDonationAsync(Guid workspaceId, CharityDonationLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest charity campaign totals recorded for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="CharityCampaignTotalsLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<CharityCampaignTotalsLedgerEntry?> GetCharityTotalsAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest charity campaign totals for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="entry">The charity campaign totals entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetCharityTotalsAsync(Guid workspaceId, CharityCampaignTotalsLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest merchandise order recorded for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="MerchOrderLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<MerchOrderLedgerEntry?> GetLastMerchOrderAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest merchandise order for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="entry">The merchandise order ledger entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetLastMerchOrderAsync(Guid workspaceId, MerchOrderLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest wishlist gift recorded for <paramref name="workspaceId"/>, masking surprise gift item names.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="WishlistGiftLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<WishlistGiftLedgerEntry?> GetLastWishlistGiftAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest wishlist gift for <paramref name="workspaceId"/>, masking surprise gift item names before storage.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="entry">The wishlist gift ledger entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetLastWishlistGiftAsync(Guid workspaceId, WishlistGiftLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest social item recorded for an activity type (<c>post</c>, <c>mention</c>, or <c>repost</c>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="activityType">The normalized activity type (<c>post</c>, <c>mention</c>, or <c>repost</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="SocialLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<SocialLedgerEntry?> GetLatestSocialByActivityAsync(Guid workspaceId, string activityType, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest social item for an activity type (<c>post</c>, <c>mention</c>, or <c>repost</c>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="activityType">The normalized activity type (<c>post</c>, <c>mention</c>, or <c>repost</c>).</param>
    /// <param name="entry">The social ledger entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetLatestSocialByActivityAsync(Guid workspaceId, string activityType, SocialLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the latest social item recorded for a specific social platform (<c>mastodon</c>, <c>bluesky</c>, or <c>threads</c>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The latest <see cref="SocialLedgerEntry"/>, or <see langword="null"/> if none is recorded.</returns>
    ValueTask<SocialLedgerEntry?> GetLatestSocialByPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the latest social item for a specific social platform (<c>mastodon</c>, <c>bluesky</c>, or <c>threads</c>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="entry">The social ledger entry to store.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetLatestSocialByPlatformAsync(Guid workspaceId, string platformId, SocialLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the workspace formatting preferences (<c>BotCulture</c> and <c>TimeZone</c>), falling back safely to <c>en-US</c> and UTC.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple containing the resolved <see cref="CultureInfo"/> and <see cref="TimeZoneInfo"/>.</returns>
    ValueTask<(CultureInfo Culture, TimeZoneInfo TimeZone)> GetFormattingOptionsAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists optional workspace formatting preferences (<c>BotCulture</c> and <c>TimeZoneId</c>) into the ledger key-value table.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="botCultureName">The BCP-47 culture name (for example, <c>en-US</c> or <c>de-DE</c>), or <see langword="null"/> to remove the override.</param>
    /// <param name="timeZoneId">The IANA or system timezone identifier (for example, <c>UTC</c> or <c>America/New_York</c>), or <see langword="null"/> to remove the override.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetFormattingOptionsAsync(Guid workspaceId, string? botCultureName, string? timeZoneId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Tier-B <see cref="IWorkspaceKeyValueStore"/> implementation of <see cref="IWorkspaceIntegrationLedgerService"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="WorkspaceIntegrationLedgerService"/> class.
/// </remarks>
/// <param name="keyValueStore">Optional Tier-B workspace key-value store.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class WorkspaceIntegrationLedgerService(
    IWorkspaceKeyValueStore? keyValueStore = null,
    ILogger<WorkspaceIntegrationLedgerService>? logger = null) : IWorkspaceIntegrationLedgerService
{
    #region Public Constants

    /// <summary>
    /// Logical key-value table name storing per-workspace integration ledger snapshots and preferences.
    /// </summary>
    public const string TableName = "integrations_ledger";

    /// <summary>
    /// Replacement text displayed whenever a wishlist gift is marked as a surprise gift.
    /// </summary>
    public const string SurpriseGiftMask = "a surprise gift";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// KV section storing the latest tip snapshot.
    /// </summary>
    private const string _tipsSection = "tips";

    /// <summary>
    /// KV section storing charity donations and campaign totals.
    /// </summary>
    private const string _charitySection = "charity";

    /// <summary>
    /// KV section storing merchandise order snapshots.
    /// </summary>
    private const string _merchSection = "merch";

    /// <summary>
    /// KV section storing wishlist gift snapshots.
    /// </summary>
    private const string _wishlistSection = "wishlist";

    /// <summary>
    /// KV section storing latest social entries keyed by activity type.
    /// </summary>
    private const string _socialActivitySection = "social_activity";

    /// <summary>
    /// KV section storing latest social entries keyed by platform identifier.
    /// </summary>
    private const string _socialPlatformSection = "social_platform";

    /// <summary>
    /// KV section storing optional formatting preferences.
    /// </summary>
    private const string _preferencesSection = "preferences";

    /// <summary>
    /// Variable key for the latest single snapshot inside a section.
    /// </summary>
    private const string _latestKey = "latest";

    /// <summary>
    /// Variable key for the latest charity donation snapshot.
    /// </summary>
    private const string _latestCharityDonationKey = "latest_donation";

    /// <summary>
    /// Variable key for charity campaign totals.
    /// </summary>
    private const string _charityTotalsKey = "totals";

    /// <summary>
    /// Variable key for the workspace culture override.
    /// </summary>
    private const string _botCultureKey = "bot_culture";

    /// <summary>
    /// Variable key for the workspace timezone override.
    /// </summary>
    private const string _timeZoneIdKey = "time_zone_id";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Fallback culture applied when no preference is stored or the stored value is invalid.
    /// </summary>
    private static readonly CultureInfo _defaultCulture = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// Shared JSON serializer options for ledger records.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Optional workspace-scoped Tier-B key-value store.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore = keyValueStore;

    /// <summary>
    /// Logger instance for deserialization and persistence diagnostics.
    /// </summary>
    private readonly ILogger<WorkspaceIntegrationLedgerService> _logger = logger ?? NullLogger<WorkspaceIntegrationLedgerService>.Instance;

    #endregion Private Fields

    #region Public Methods

    /// <inheritdoc/>
    public ValueTask<TipLedgerEntry?> GetLastTipAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        this.ReadJsonAsync<TipLedgerEntry>(workspaceId, _tipsSection, _latestKey, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask SetLastTipAsync(Guid workspaceId, TipLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return;
        }

        string normalizedCurrency = CurrencyAmountHelper.NormalizeCurrencyCode(entry.Currency);
        string? formatted = entry.FormattedAmount;
        if (string.IsNullOrWhiteSpace(formatted) && entry.Amount.HasValue)
        {
            (CultureInfo culture, TimeZoneInfo _) = await this.GetFormattingOptionsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            formatted = CurrencyAmountHelper.FormatAmount(entry.Amount.Value, normalizedCurrency, culture);
        }

        TipLedgerEntry normalized = entry with
        {
            DonorName = string.IsNullOrWhiteSpace(entry.DonorName) ? "Anonymous" : entry.DonorName.Trim(),
            Currency = normalizedCurrency,
            FormattedAmount = formatted,
        };

        await this.WriteJsonAsync(workspaceId, _tipsSection, _latestKey, normalized, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<CharityDonationLedgerEntry?> GetLastCharityDonationAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        this.ReadJsonAsync<CharityDonationLedgerEntry>(workspaceId, _charitySection, _latestCharityDonationKey, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask SetLastCharityDonationAsync(Guid workspaceId, CharityDonationLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return;
        }

        string normalizedCurrency = CurrencyAmountHelper.NormalizeCurrencyCode(entry.Currency);
        string? formatted = entry.FormattedAmount;
        if (string.IsNullOrWhiteSpace(formatted) && entry.Amount.HasValue)
        {
            (CultureInfo culture, TimeZoneInfo _) = await this.GetFormattingOptionsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            formatted = CurrencyAmountHelper.FormatAmount(entry.Amount.Value, normalizedCurrency, culture);
        }

        CharityDonationLedgerEntry normalized = entry with
        {
            DonorName = string.IsNullOrWhiteSpace(entry.DonorName) ? "Anonymous" : entry.DonorName.Trim(),
            Currency = normalizedCurrency,
            FormattedAmount = formatted,
        };

        await this.WriteJsonAsync(workspaceId, _charitySection, _latestCharityDonationKey, normalized, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<CharityCampaignTotalsLedgerEntry?> GetCharityTotalsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        this.ReadJsonAsync<CharityCampaignTotalsLedgerEntry>(workspaceId, _charitySection, _charityTotalsKey, cancellationToken);

    /// <inheritdoc/>
    public ValueTask SetCharityTotalsAsync(Guid workspaceId, CharityCampaignTotalsLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        CharityCampaignTotalsLedgerEntry normalized = entry with
        {
            Currency = CurrencyAmountHelper.NormalizeCurrencyCode(entry.Currency),
        };

        return this.WriteJsonAsync(workspaceId, _charitySection, _charityTotalsKey, normalized, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<MerchOrderLedgerEntry?> GetLastMerchOrderAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
        this.ReadJsonAsync<MerchOrderLedgerEntry>(workspaceId, _merchSection, _latestKey, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask SetLastMerchOrderAsync(Guid workspaceId, MerchOrderLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return;
        }

        string normalizedCurrency = CurrencyAmountHelper.NormalizeCurrencyCode(entry.Currency);
        string? formatted = entry.FormattedAmount;
        if (string.IsNullOrWhiteSpace(formatted) && entry.Amount.HasValue)
        {
            (CultureInfo culture, TimeZoneInfo _) = await this.GetFormattingOptionsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            formatted = CurrencyAmountHelper.FormatAmount(entry.Amount.Value, normalizedCurrency, culture);
        }

        MerchOrderLedgerEntry normalized = entry with
        {
            BuyerName = string.IsNullOrWhiteSpace(entry.BuyerName) ? "Anonymous" : entry.BuyerName.Trim(),
            Currency = normalizedCurrency,
            FormattedAmount = formatted,
        };

        await this.WriteJsonAsync(workspaceId, _merchSection, _latestKey, normalized, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<WishlistGiftLedgerEntry?> GetLastWishlistGiftAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        WishlistGiftLedgerEntry? entry = await this.ReadJsonAsync<WishlistGiftLedgerEntry>(workspaceId, _wishlistSection, _latestKey, cancellationToken).ConfigureAwait(false);
        return entry is null ? null : MaskSurpriseGift(entry);
    }

    /// <inheritdoc/>
    public async ValueTask SetLastWishlistGiftAsync(Guid workspaceId, WishlistGiftLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return;
        }

        string normalizedCurrency = CurrencyAmountHelper.NormalizeCurrencyCode(entry.Currency);
        string? formatted = entry.FormattedAmount;
        if (string.IsNullOrWhiteSpace(formatted) && entry.Amount.HasValue)
        {
            (CultureInfo culture, TimeZoneInfo _) = await this.GetFormattingOptionsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            formatted = CurrencyAmountHelper.FormatAmount(entry.Amount.Value, normalizedCurrency, culture);
        }

        WishlistGiftLedgerEntry normalized = MaskSurpriseGift(entry with
        {
            SenderName = string.IsNullOrWhiteSpace(entry.SenderName) ? "Anonymous" : entry.SenderName.Trim(),
            Currency = normalizedCurrency,
            FormattedAmount = formatted,
        });

        await this.WriteJsonAsync(workspaceId, _wishlistSection, _latestKey, normalized, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<SocialLedgerEntry?> GetLatestSocialByActivityAsync(Guid workspaceId, string activityType, CancellationToken cancellationToken = default) => string.IsNullOrWhiteSpace(activityType)
            ? ValueTask.FromResult<SocialLedgerEntry?>(null)
            : this.ReadJsonAsync<SocialLedgerEntry>(workspaceId, _socialActivitySection, NormalizeLedgerKey(activityType), cancellationToken);

    /// <inheritdoc/>
    public ValueTask SetLatestSocialByActivityAsync(Guid workspaceId, string activityType, SocialLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activityType);
        ArgumentNullException.ThrowIfNull(entry);

        return this.WriteJsonAsync(workspaceId, _socialActivitySection, NormalizeLedgerKey(activityType), entry, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<SocialLedgerEntry?> GetLatestSocialByPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => string.IsNullOrWhiteSpace(platformId)
            ? ValueTask.FromResult<SocialLedgerEntry?>(null)
            : this.ReadJsonAsync<SocialLedgerEntry>(workspaceId, _socialPlatformSection, NormalizeLedgerKey(platformId), cancellationToken);

    /// <inheritdoc/>
    public ValueTask SetLatestSocialByPlatformAsync(Guid workspaceId, string platformId, SocialLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentNullException.ThrowIfNull(entry);

        SocialLedgerEntry normalized = entry with
        {
            PlatformId = NormalizeLedgerKey(platformId),
        };

        return this.WriteJsonAsync(workspaceId, _socialPlatformSection, normalized.PlatformId, normalized, cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask<(CultureInfo Culture, TimeZoneInfo TimeZone)> GetFormattingOptionsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return (_defaultCulture, TimeZoneInfo.Utc);
        }

        string? cultureName = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, _preferencesSection, _botCultureKey, null, cancellationToken)
            .ConfigureAwait(false);
        string? timeZoneId = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, _preferencesSection, _timeZoneIdKey, null, cancellationToken)
            .ConfigureAwait(false);

        return (ResolveCulture(cultureName), ResolveTimeZone(timeZoneId));
    }

    /// <inheritdoc/>
    public async ValueTask SetFormattingOptionsAsync(Guid workspaceId, string? botCultureName, string? timeZoneId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(botCultureName))
        {
            _ = await this._keyValueStore.DeleteAsync(workspaceId, TableName, _preferencesSection, _botCultureKey, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this._keyValueStore.SetAsync(workspaceId, TableName, _preferencesSection, _botCultureKey, botCultureName.Trim(), cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            _ = await this._keyValueStore.DeleteAsync(workspaceId, TableName, _preferencesSection, _timeZoneIdKey, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this._keyValueStore.SetAsync(workspaceId, TableName, _preferencesSection, _timeZoneIdKey, timeZoneId.Trim(), cancellationToken).ConfigureAwait(false);
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Normalizes a ledger activity or platform key to canonical lowercase invariant form.
    /// </summary>
    /// <param name="key">The raw activity or platform key.</param>
    /// <returns>The trimmed lowercase key.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Social activity and platform ledger keys are canonicalized to lowercase invariant.")]
    private static string NormalizeLedgerKey(string key) => key.Trim().ToLowerInvariant();

    /// <summary>
    /// Replaces <see cref="WishlistGiftLedgerEntry.ItemName"/> with <see cref="SurpriseGiftMask"/> when <see cref="WishlistGiftLedgerEntry.IsSurpriseGift"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="entry">The wishlist gift entry to sanitize.</param>
    /// <returns>The sanitized entry.</returns>
    private static WishlistGiftLedgerEntry MaskSurpriseGift(WishlistGiftLedgerEntry entry) =>
        entry.IsSurpriseGift == true
            ? entry with { ItemName = SurpriseGiftMask }
            : entry;

    /// <summary>
    /// Resolves a <see cref="CultureInfo"/> from <paramref name="cultureName"/>, falling back to <c>en-US</c> when missing or invalid.
    /// </summary>
    /// <param name="cultureName">The candidate BCP-47 culture identifier.</param>
    /// <returns>The resolved <see cref="CultureInfo"/>.</returns>
    private static CultureInfo ResolveCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return _defaultCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(cultureName.Trim());
        }
        catch (CultureNotFoundException)
        {
            return _defaultCulture;
        }
    }

    /// <summary>
    /// Resolves a <see cref="TimeZoneInfo"/> from <paramref name="timeZoneId"/>, falling back to <see cref="TimeZoneInfo.Utc"/> when missing or invalid.
    /// </summary>
    /// <param name="timeZoneId">The candidate IANA or system timezone identifier.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return TimeZoneInfo.Utc;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>
    /// Reads and deserializes a JSON ledger entry from Tier-B key-value storage.
    /// </summary>
    /// <typeparam name="T">The expected record type.</typeparam>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="section">The KV section name.</param>
    /// <param name="variable">The KV variable key name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The deserialized record, or <see langword="null"/> if missing or malformed.</returns>
    private async ValueTask<T?> ReadJsonAsync<T>(
        Guid workspaceId,
        string section,
        string variable,
        CancellationToken cancellationToken)
        where T : class
    {
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return null;
        }

        string? json = await this._keyValueStore
            .GetStringAsync(workspaceId, TableName, section, variable, null, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, _jsonOptions);
        }
        catch (JsonException ex)
        {
            LogLedgerDeserializationFailed(this._logger, workspaceId, section, variable, ex);
            return null;
        }
    }

    /// <summary>
    /// Serializes and writes a JSON ledger entry into Tier-B key-value storage.
    /// </summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="section">The KV section name.</param>
    /// <param name="variable">The KV variable key name.</param>
    /// <param name="entry">The entry to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    private ValueTask WriteJsonAsync<T>(
        Guid workspaceId,
        string section,
        string variable,
        T entry,
        CancellationToken cancellationToken)
        where T : class
    {
        if (workspaceId == Guid.Empty || this._keyValueStore is null)
        {
            return ValueTask.CompletedTask;
        }

        string json = JsonSerializer.Serialize(entry, _jsonOptions);
        return this._keyValueStore.SetAsync(workspaceId, TableName, section, variable, json, cancellationToken);
    }

    /// <summary>
    /// Logs a warning when a stored ledger JSON entry cannot be deserialized.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="section">The KV section name.</param>
    /// <param name="variable">The KV variable key name.</param>
    /// <param name="exception">The JSON deserialization exception.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Failed to deserialize integration ledger entry for workspace {WorkspaceId} ({Section}/{Variable}).")]
    private static partial void LogLedgerDeserializationFailed(
        ILogger logger,
        Guid workspaceId,
        string section,
        string variable,
        Exception exception);

    #endregion Private Methods
}
