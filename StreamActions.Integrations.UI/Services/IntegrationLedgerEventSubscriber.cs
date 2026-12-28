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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Integrations.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Integrations.UI.Services;

/// <summary>
/// Subscribes to <see cref="NormalizedPlatformEvent"/> publications on <see cref="IEventBus"/> and updates
/// <see cref="IWorkspaceIntegrationLedgerService"/> for non-test tip, charity, merch, wishlist, and social events.
/// </summary>
public sealed partial class IntegrationLedgerEventSubscriber : IHostedService, IDisposable
{
    #region Private Constants

    /// <summary>
    /// Metadata key marking synthetic test events that must never mutate persisted workspace ledgers.
    /// </summary>
    private const string _isTestMetadataKey = "isTest";

    /// <summary>
    /// Fallback metadata key for a charity or campaign display name.
    /// </summary>
    private const string _charityNameMetadataKey = "charity_name";

    /// <summary>
    /// Fallback metadata key for the current raised amount on charity progress events.
    /// </summary>
    private const string _currentAmountMetadataKey = "current_amount";

    /// <summary>
    /// Fallback metadata key for the campaign fundraising goal amount.
    /// </summary>
    private const string _goalAmountMetadataKey = "goal_amount";

    /// <summary>
    /// Fallback metadata key indicating a surprise wishlist gift whose item name must remain masked.
    /// </summary>
    private const string _isSurpriseGiftMetadataKey = "is_surprise";

    /// <summary>
    /// Fallback metadata key indicating a surprise wishlist gift in camelCase form.
    /// </summary>
    private const string _isSurpriseGiftCamelMetadataKey = "isSurpriseGift";

    /// <summary>
    /// Fallback metadata key for a currency code when <see cref="IntegrationMetadataKeys.CurrencyCode"/> is absent.
    /// </summary>
    private const string _currencyFallbackMetadataKey = "currency";

    /// <summary>
    /// Fallback metadata key for a decimal amount when <see cref="IntegrationMetadataKeys.Amount"/> is absent.
    /// </summary>
    private const string _amountFallbackMetadataKey = "amount";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// In-process event bus publishing <see cref="NormalizedPlatformEvent"/> notifications.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Workspace integration ledger service receiving non-test updates.
    /// </summary>
    private readonly IWorkspaceIntegrationLedgerService _ledgerService;

    /// <summary>
    /// Time provider supplying fallback UTC timestamps when events omit timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for event processing diagnostics.
    /// </summary>
    private readonly ILogger<IntegrationLedgerEventSubscriber> _logger;

    /// <summary>
    /// Active event bus subscription handle.
    /// </summary>
    private IDisposable? _subscription;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationLedgerEventSubscriber"/> class.
    /// </summary>
    /// <param name="eventBus">The in-process event bus.</param>
    /// <param name="ledgerService">The workspace integration ledger service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="eventBus"/> or <paramref name="ledgerService"/> is <see langword="null"/>.</exception>
    public IntegrationLedgerEventSubscriber(
        IEventBus eventBus,
        IWorkspaceIntegrationLedgerService ledgerService,
        TimeProvider? timeProvider = null,
        ILogger<IntegrationLedgerEventSubscriber>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(ledgerService);

        this._eventBus = eventBus;
        this._ledgerService = ledgerService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<IntegrationLedgerEventSubscriber>.Instance;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        this._subscription ??= this._eventBus.Subscribe<NormalizedPlatformEvent>(this.HandleEventAsync);

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this.DisposeSubscription();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose() => this.DisposeSubscription();

    #endregion Public Methods

    #region Internal Methods

    /// <summary>
    /// Handles a single <see cref="NormalizedPlatformEvent"/> and persists any applicable ledger updates.
    /// </summary>
    /// <param name="platformEvent">The normalized event payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus subscriber must isolate failures per event so a single malformed record cannot interrupt subsequent events.")]
    internal async ValueTask HandleEventAsync(NormalizedPlatformEvent platformEvent, CancellationToken cancellationToken)
    {
        if (platformEvent is null || platformEvent.WorkspaceId == Guid.Empty)
        {
            return;
        }

        if (IsTestEvent(platformEvent.Metadata))
        {
            return;
        }

        string eventType = platformEvent.EventType?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return;
        }

        try
        {
            string provider = GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.ProviderId)
                ?? NormalizeProviderId(platformEvent.PlatformId)
                ?? "unknown";
            DateTimeOffset timestampUtc = ResolveTimestampUtc(platformEvent, this._timeProvider);

            switch (eventType)
            {
                case "TIP":
                case "DONATION":
                    await this.HandleTipAsync(platformEvent, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
                    break;

                case "CHARITY":
                case "CHARITY_DONATION":
                case "CHARITY.DONATION":
                    await this.HandleCharityAsync(platformEvent, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
                    break;

                case "CHARITY_PROGRESS":
                case "CHARITY.PROGRESS":
                case "CHARITY_TOTAL":
                case "CHARITY.TOTAL":
                    await this.HandleCharityTotalsAsync(platformEvent, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
                    break;

                case "MERCH":
                case "MERCH_ORDER":
                case "MERCH.ORDER":
                    await this.HandleMerchAsync(platformEvent, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
                    break;

                case "WISHLIST":
                case "WISHLIST_GIFT":
                case "WISHLIST.GIFT":
                    await this.HandleWishlistAsync(platformEvent, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
                    break;

                case "SOCIAL":
                case "SOCIAL.POST":
                case "SOCIAL_POST":
                case "SOCIAL.MENTION":
                case "SOCIAL_MENTION":
                case "SOCIAL.REPOST":
                case "SOCIAL_REPOST":
                    await this.HandleSocialAsync(platformEvent, eventType, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
                    break;

                default:
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogLedgerUpdateFailed(this._logger, platformEvent.WorkspaceId, eventType, ex);
        }
    }

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Persists a normalized tip or donation event.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="provider">The resolved provider identifier.</param>
    /// <param name="timestampUtc">The event timestamp in UTC.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask HandleTipAsync(
        NormalizedPlatformEvent platformEvent,
        string provider,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        string currency = ResolveCurrency(platformEvent.Metadata);
        decimal? amount = ResolveAmount(platformEvent.Metadata, currency);
        string donor = ResolveDonorName(platformEvent);
        string? message = platformEvent.ViewerMessageText
            ?? GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.Message);

        (CultureInfo culture, TimeZoneInfo _) = await this._ledgerService.GetFormattingOptionsAsync(platformEvent.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string? formatted = amount.HasValue ? CurrencyAmountHelper.FormatAmount(amount.Value, currency, culture) : null;

        await this._ledgerService.SetLastTipAsync(
            platformEvent.WorkspaceId,
            new TipLedgerEntry
            {
                DonorName = donor,
                Amount = amount,
                Currency = currency,
                FormattedAmount = formatted,
                Message = message,
                Provider = provider,
                OccurredAtUtc = timestampUtc,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists a normalized charity donation and any bundled campaign totals metadata.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="provider">The resolved provider identifier.</param>
    /// <param name="timestampUtc">The event timestamp in UTC.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask HandleCharityAsync(
        NormalizedPlatformEvent platformEvent,
        string provider,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        string currency = ResolveCurrency(platformEvent.Metadata);
        decimal? amount = ResolveAmount(platformEvent.Metadata, currency);
        string? charityName = GetMetadataValue(platformEvent.Metadata, _charityNameMetadataKey)
            ?? GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.CampaignId);
        string donor = ResolveDonorName(platformEvent);

        (CultureInfo culture, TimeZoneInfo _) = await this._ledgerService.GetFormattingOptionsAsync(platformEvent.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string? formatted = amount.HasValue ? CurrencyAmountHelper.FormatAmount(amount.Value, currency, culture) : null;

        await this._ledgerService.SetLastCharityDonationAsync(
            platformEvent.WorkspaceId,
            new CharityDonationLedgerEntry
            {
                DonorName = donor,
                Amount = amount,
                Currency = currency,
                FormattedAmount = formatted,
                CharityName = charityName,
                Provider = provider,
                OccurredAtUtc = timestampUtc,
            },
            cancellationToken).ConfigureAwait(false);

        await this.HandleCharityTotalsAsync(platformEvent, provider, timestampUtc, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists charity campaign totals when <c>current_amount</c> or <c>goal_amount</c> metadata is present.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="provider">The resolved provider identifier.</param>
    /// <param name="timestampUtc">The event timestamp in UTC.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask HandleCharityTotalsAsync(
        NormalizedPlatformEvent platformEvent,
        string provider,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        decimal? currentAmount = TryParseDecimal(GetMetadataValue(platformEvent.Metadata, _currentAmountMetadataKey));
        decimal? goalAmount = TryParseDecimal(GetMetadataValue(platformEvent.Metadata, _goalAmountMetadataKey));
        if (!currentAmount.HasValue && !goalAmount.HasValue)
        {
            return;
        }

        string currency = ResolveCurrency(platformEvent.Metadata);
        string? charityName = GetMetadataValue(platformEvent.Metadata, _charityNameMetadataKey)
            ?? GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.CampaignId);

        await this._ledgerService.SetCharityTotalsAsync(
            platformEvent.WorkspaceId,
            new CharityCampaignTotalsLedgerEntry
            {
                CurrentAmount = currentAmount,
                GoalAmount = goalAmount,
                Currency = currency,
                CharityName = charityName,
                Provider = provider,
                UpdatedAtUtc = timestampUtc,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists a normalized merchandise order event.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="provider">The resolved provider identifier.</param>
    /// <param name="timestampUtc">The event timestamp in UTC.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask HandleMerchAsync(
        NormalizedPlatformEvent platformEvent,
        string provider,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        string currency = ResolveCurrency(platformEvent.Metadata);
        decimal? amount = ResolveAmount(platformEvent.Metadata, currency);
        string buyer = ResolveDonorName(platformEvent);
        string? itemName = GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.ItemName);

        (CultureInfo culture, TimeZoneInfo _) = await this._ledgerService.GetFormattingOptionsAsync(platformEvent.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string? formatted = amount.HasValue ? CurrencyAmountHelper.FormatAmount(amount.Value, currency, culture) : null;

        await this._ledgerService.SetLastMerchOrderAsync(
            platformEvent.WorkspaceId,
            new MerchOrderLedgerEntry
            {
                BuyerName = buyer,
                ItemName = itemName,
                Amount = amount,
                Currency = currency,
                FormattedAmount = formatted,
                Provider = provider,
                OccurredAtUtc = timestampUtc,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists a normalized wishlist gift event, ensuring surprise gift item names are masked.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="provider">The resolved provider identifier.</param>
    /// <param name="timestampUtc">The event timestamp in UTC.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask HandleWishlistAsync(
        NormalizedPlatformEvent platformEvent,
        string provider,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        string currency = ResolveCurrency(platformEvent.Metadata);
        decimal? amount = ResolveAmount(platformEvent.Metadata, currency);
        string sender = ResolveDonorName(platformEvent);
        bool isSurprise = IsTrueMetadata(platformEvent.Metadata, _isSurpriseGiftMetadataKey)
            || IsTrueMetadata(platformEvent.Metadata, _isSurpriseGiftCamelMetadataKey);
        string? itemName = isSurprise
            ? WorkspaceIntegrationLedgerService.SurpriseGiftMask
            : GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.ItemName);

        (CultureInfo culture, TimeZoneInfo _) = await this._ledgerService.GetFormattingOptionsAsync(platformEvent.WorkspaceId, cancellationToken).ConfigureAwait(false);
        string? formatted = amount.HasValue ? CurrencyAmountHelper.FormatAmount(amount.Value, currency, culture) : null;

        await this._ledgerService.SetLastWishlistGiftAsync(
            platformEvent.WorkspaceId,
            new WishlistGiftLedgerEntry
            {
                SenderName = sender,
                ItemName = itemName,
                IsSurpriseGift = isSurprise,
                Amount = amount,
                Currency = currency,
                FormattedAmount = formatted,
                Provider = provider,
                OccurredAtUtc = timestampUtc,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists a normalized social post, mention, or repost entry by activity type and by platform.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="eventType">The lowercase normalized event type.</param>
    /// <param name="provider">The resolved provider identifier.</param>
    /// <param name="timestampUtc">The event timestamp in UTC.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    private async ValueTask HandleSocialAsync(
        NormalizedPlatformEvent platformEvent,
        string eventType,
        string provider,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        string activityType = ResolveSocialActivityType(eventType, platformEvent.Metadata);
        string? rawUrl = GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.SocialItemUrl);
        Uri? url = TryCreateSafeHttpUri(rawUrl);

        SocialLedgerEntry entry = new()
        {
            Id = GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.ExternalEventId) ?? platformEvent.MessageId,
            AuthorName = platformEvent.ActorLogin ?? platformEvent.ActorDisplayName,
            AuthorDisplayName = platformEvent.ActorDisplayName ?? platformEvent.ActorLogin,
            Text = platformEvent.ViewerMessageText ?? GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.Message),
            Url = url,
            PlatformId = provider,
            CreatedAtUtc = timestampUtc,
        };

        await this._ledgerService.SetLatestSocialByActivityAsync(platformEvent.WorkspaceId, activityType, entry, cancellationToken).ConfigureAwait(false);

        if (string.Equals(activityType, "post", StringComparison.OrdinalIgnoreCase)
            && provider is IntegrationProviderIds.Mastodon or IntegrationProviderIds.Bluesky or IntegrationProviderIds.Threads)
        {
            await this._ledgerService.SetLatestSocialByPlatformAsync(platformEvent.WorkspaceId, provider, entry, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Checks whether <paramref name="metadata"/> flags the event as a synthetic test event.
    /// </summary>
    /// <param name="metadata">The event metadata dictionary.</param>
    /// <returns><see langword="true"/> when <c>isTest</c> equals <c>"true"</c>; otherwise <see langword="false"/>.</returns>
    private static bool IsTestEvent(IReadOnlyDictionary<string, string>? metadata) =>
        IsTrueMetadata(metadata, _isTestMetadataKey);

    /// <summary>
    /// Checks whether the specified metadata key exists with a case-insensitive value of <c>"true"</c>.
    /// </summary>
    /// <param name="metadata">The event metadata dictionary.</param>
    /// <param name="key">The metadata key to inspect.</param>
    /// <returns><see langword="true"/> when the value parses as true; otherwise <see langword="false"/>.</returns>
    private static bool IsTrueMetadata(IReadOnlyDictionary<string, string>? metadata, string key) =>
        string.Equals(GetMetadataValue(metadata, key), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Looks up a trimmed non-empty metadata value case-insensitively.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The key to locate.</param>
    /// <returns>The trimmed value, or <see langword="null"/> if absent or blank.</returns>
    private static string? GetMetadataValue(IReadOnlyDictionary<string, string>? metadata, string key)
    {
        if (metadata is null)
        {
            return null;
        }

        if (metadata.TryGetValue(key, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            return exact.Trim();
        }

        foreach (KeyValuePair<string, string> pair in metadata)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                return pair.Value.Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the normalized currency code from event metadata.
    /// </summary>
    /// <param name="metadata">The event metadata dictionary.</param>
    /// <returns>The normalized ISO-4217 currency code.</returns>
    private static string ResolveCurrency(IReadOnlyDictionary<string, string>? metadata) =>
        CurrencyAmountHelper.NormalizeCurrencyCode(
            GetMetadataValue(metadata, IntegrationMetadataKeys.CurrencyCode)
            ?? GetMetadataValue(metadata, _currencyFallbackMetadataKey));

    /// <summary>
    /// Resolves a monetary amount from decimal or minor-unit metadata fields.
    /// </summary>
    /// <param name="metadata">The event metadata dictionary.</param>
    /// <param name="currency">The normalized ISO-4217 currency code.</param>
    /// <returns>The parsed monetary amount, or <see langword="null"/> when unavailable.</returns>
    private static decimal? ResolveAmount(IReadOnlyDictionary<string, string>? metadata, string currency)
    {
        decimal? decimalAmount = TryParseDecimal(GetMetadataValue(metadata, IntegrationMetadataKeys.Amount))
            ?? TryParseDecimal(GetMetadataValue(metadata, _amountFallbackMetadataKey));
        if (decimalAmount.HasValue)
        {
            return decimalAmount.Value;
        }

        string? minorUnitsRaw = GetMetadataValue(metadata, IntegrationMetadataKeys.AmountMinorUnits);
        return long.TryParse(minorUnitsRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long minorUnits)
            ? CurrencyAmountHelper.FromMinorUnits(minorUnits, currency)
            : null;
    }

    /// <summary>
    /// Resolves the supporter, donor, buyer, or sender display name, masking anonymous entries.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <returns>The display name, or <c>"Anonymous"</c>.</returns>
    private static string ResolveDonorName(NormalizedPlatformEvent platformEvent) => IsTrueMetadata(platformEvent.Metadata, IntegrationMetadataKeys.IsAnonymous)
            ? "Anonymous"
            : GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.DonorName)
            ?? (!string.IsNullOrWhiteSpace(platformEvent.ActorDisplayName) ? platformEvent.ActorDisplayName.Trim() : null)
            ?? (!string.IsNullOrWhiteSpace(platformEvent.ActorLogin) ? platformEvent.ActorLogin.Trim() : null)
            ?? "Anonymous";

    /// <summary>
    /// Normalizes a platform or provider identifier to canonical lowercase invariant form.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The trimmed lowercase identifier, or <see langword="null"/> when empty.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Integration provider identifiers are canonicalized to lowercase invariant.")]
    private static string? NormalizeProviderId(string? platformId) =>
        string.IsNullOrWhiteSpace(platformId) ? null : platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Resolves the normalized social activity bucket (<c>post</c>, <c>mention</c>, or <c>repost</c>).
    /// </summary>
    /// <param name="eventType">The uppercase event type.</param>
    /// <param name="metadata">The event metadata dictionary.</param>
    /// <returns>The normalized activity type key.</returns>
    private static string ResolveSocialActivityType(string eventType, IReadOnlyDictionary<string, string>? metadata)
    {
        if (eventType.EndsWith("MENTION", StringComparison.Ordinal))
        {
            return "mention";
        }

        if (eventType.EndsWith("REPOST", StringComparison.Ordinal))
        {
            return "repost";
        }

        string? itemType = GetMetadataValue(metadata, IntegrationMetadataKeys.SocialItemType)?.ToUpperInvariant();
        return itemType switch
        {
            "MENTION" => "mention",
            "REPOST" or "BOOST" or "SHARE" => "repost",
            _ => "post",
        };
    }

    /// <summary>
    /// Parses a decimal string using invariant culture.
    /// </summary>
    /// <param name="raw">The raw string value.</param>
    /// <returns>The parsed <see cref="decimal"/>, or <see langword="null"/> when invalid.</returns>
    private static decimal? TryParseDecimal(string? raw) =>
        decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : null;

    /// <summary>
    /// Parses an absolute HTTP or HTTPS <see cref="Uri"/> from metadata.
    /// </summary>
    /// <param name="rawUrl">The candidate URL string.</param>
    /// <returns>The validated <see cref="Uri"/>, or <see langword="null"/> if invalid or non-HTTP(S).</returns>
    private static Uri? TryCreateSafeHttpUri(string? rawUrl) =>
        Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;

    /// <summary>
    /// Resolves the UTC timestamp from metadata, event payload, or <paramref name="timeProvider"/>.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="timeProvider">The fallback time provider.</param>
    /// <returns>The resolved UTC timestamp.</returns>
    private static DateTimeOffset ResolveTimestampUtc(NormalizedPlatformEvent platformEvent, TimeProvider timeProvider)
    {
        string? metadataTimestamp = GetMetadataValue(platformEvent.Metadata, IntegrationMetadataKeys.TimestampUtc);
        return DateTimeOffset.TryParse(metadataTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed)
            ? parsed
            : platformEvent.OccurredAtUtc != default
            ? platformEvent.OccurredAtUtc.ToUniversalTime()
            : timeProvider.GetUtcNow();
    }

    /// <summary>
    /// Disposes and clears the active event bus subscription.
    /// </summary>
    private void DisposeSubscription()
    {
        IDisposable? subscription = Interlocked.Exchange(ref this._subscription, null);
        subscription?.Dispose();
    }

    /// <summary>
    /// Logs a warning when persisting a normalized event into the integration ledger fails.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    /// <param name="exception">The exception thrown during persistence.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Failed to update integration ledger for workspace {WorkspaceId} event {EventType}.")]
    private static partial void LogLedgerUpdateFailed(
        ILogger logger,
        Guid workspaceId,
        string eventType,
        Exception exception);

    #endregion Private Methods
}
