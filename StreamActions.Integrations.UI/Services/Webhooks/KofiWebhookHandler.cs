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

using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.Kofi;
using System.Globalization;

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Validates and normalizes inbound Ko-fi webhooks using constant-time verification token checks
/// and secondary deduplication on <c>kofi_transaction_id</c> alongside <c>message_id</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="KofiWebhookHandler"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Workspace-scoped secret and deduplication store.</param>
/// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class KofiWebhookHandler(
    IWorkspaceKeyValueStore keyValueStore,
    TimeProvider? timeProvider = null) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Workspace-scoped key-value store holding Ko-fi verification tokens and deduplication keys.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Clock supplying fallback event timestamps and deduplication record timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public string ProviderId => IntegrationProviderIds.KoFi;

    /// <inheritdoc/>
    public async ValueTask<IntegrationWebhookValidationResult> ValidateAndParseAsync(
        IntegrationWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? expectedToken = await this._keyValueStore
            .GetStringAsync(
                request.WorkspaceId,
                IntegrationWebhookHandlerHelpers.SecretsTableName,
                this.ProviderId,
                IntegrationWebhookHandlerHelpers.VerificationTokenVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(expectedToken))
        {
            return IntegrationWebhookValidationResult.Unauthorized(
                IntegrationWebhookRejectionReason.InvalidSignature,
                "Ko-fi verification token is not configured for this workspace.");
        }

        KofiWebhookParseResult parseResult = KofiWebhookParser.ParseAndVerify(request.RawBodyText, expectedToken);
        if (!parseResult.IsValid || parseResult.Payload is null)
        {
            return parseResult.Status == KofiWebhookParseResult.KofiWebhookParseStatuses.InvalidToken
                ? IntegrationWebhookValidationResult.Unauthorized(
                    IntegrationWebhookRejectionReason.InvalidSignature,
                    parseResult.ErrorMessage)
                : IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage);
        }

        KofiWebhookPayload payload = parseResult.Payload;
        string? messageIdKey = string.IsNullOrWhiteSpace(payload.MessageId) ? null : $"msg:{payload.MessageId.Trim()}";
        string? transactionIdKey = string.IsNullOrWhiteSpace(payload.KofiTransactionId) ? null : $"tx:{payload.KofiTransactionId.Trim()}";

        if (messageIdKey is not null)
        {
            string? seenMessage = await this._keyValueStore
                .GetStringAsync(request.WorkspaceId, IntegrationWebhookHandlerHelpers.DedupTableName, this.ProviderId, messageIdKey, null, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(seenMessage))
            {
                return IntegrationWebhookValidationResult.Accepted([]);
            }
        }

        if (transactionIdKey is not null)
        {
            string? seenTransaction = await this._keyValueStore
                .GetStringAsync(request.WorkspaceId, IntegrationWebhookHandlerHelpers.DedupTableName, this.ProviderId, transactionIdKey, null, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(seenTransaction))
            {
                return IntegrationWebhookValidationResult.Accepted([]);
            }
        }

        string recordedAt = this._timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);
        if (messageIdKey is not null)
        {
            await this._keyValueStore
                .SetAsync(request.WorkspaceId, IntegrationWebhookHandlerHelpers.DedupTableName, this.ProviderId, messageIdKey, recordedAt, cancellationToken)
                .ConfigureAwait(false);
        }

        if (transactionIdKey is not null)
        {
            await this._keyValueStore
                .SetAsync(request.WorkspaceId, IntegrationWebhookHandlerHelpers.DedupTableName, this.ProviderId, transactionIdKey, recordedAt, cancellationToken)
                .ConfigureAwait(false);
        }

        string normalizedEventType = MapEventType(payload);
        bool isAnonymous = payload.IsPublic == false;
        string donorName = IntegrationWebhookHandlerHelpers.ResolveDisplayName(payload.FromName, isAnonymous);
        DateTimeOffset occurredAtUtc = (payload.TimestampUtc ?? request.ReceivedAtUtc).ToUniversalTime();
        string? itemName = FormatShopItems(payload.ShopItems);

        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            this.ProviderId,
            parseResult.CompositeDedupKey,
            donorName,
            payload.Amount,
            amountMinorUnits: null,
            CurrencyAmountHelper.NormalizeCurrencyCode(payload.Currency),
            payload.Message,
            itemName,
            payload.TierName,
            isAnonymous,
            isTest: false,
            occurredAtUtc);

        if (!string.IsNullOrWhiteSpace(payload.Type))
        {
            metadata["kofi_type"] = payload.Type.Trim();
        }

        if (!string.IsNullOrWhiteSpace(payload.MessageId))
        {
            metadata["kofi_message_id"] = payload.MessageId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(payload.KofiTransactionId))
        {
            metadata["kofi_transaction_id"] = payload.KofiTransactionId.Trim();
        }

        if (payload.IsPublic.HasValue)
        {
            metadata["is_public"] = payload.IsPublic.Value ? "true" : "false";
        }

        if (payload.IsSubscriptionPayment.HasValue)
        {
            metadata["is_subscription_payment"] = payload.IsSubscriptionPayment.Value ? "true" : "false";
        }

        if (payload.IsFirstSubscriptionPayment.HasValue)
        {
            metadata["is_first_subscription_payment"] = payload.IsFirstSubscriptionPayment.Value ? "true" : "false";
        }

        if (payload.Url is not null)
        {
            metadata["url"] = payload.Url.ToString();
        }

        NormalizedPlatformEvent normalized = new(
            WorkspaceId: request.WorkspaceId,
            PlatformId: this.ProviderId,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: this.ProviderId,
            ChannelLogin: this.ProviderId,
            MessageId: IntegrationWebhookHandlerHelpers.BuildMessageId(this.ProviderId, normalizedEventType, parseResult.CompositeDedupKey),
            EventType: normalizedEventType,
            ActorDisplayName: donorName,
            ViewerMessageText: payload.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);

        return IntegrationWebhookValidationResult.Accepted([normalized]);
    }

    /// <summary>
    /// Maps a Ko-fi payload type and subscription flag to its normalized event type.
    /// </summary>
    /// <param name="payload">The parsed Ko-fi webhook payload.</param>
    /// <returns><c>"membership"</c>, <c>"core.stream.merch_order"</c>, or <c>"tip"</c>.</returns>
    private static string MapEventType(KofiWebhookPayload payload) => string.Equals(payload.Type?.Trim(), "Shop Order", StringComparison.OrdinalIgnoreCase)
            ? "core.stream.merch_order"
            : payload.IsSubscriptionPayment == true
            || string.Equals(payload.Type?.Trim(), "Subscription", StringComparison.OrdinalIgnoreCase)
            ? "membership"
            : "tip";

    /// <summary>
    /// Formats Ko-fi shop order items into a compact display summary.
    /// </summary>
    /// <param name="items">The shop items collection, if present.</param>
    /// <returns>A comma-delimited summary string, or <see langword="null"/> when empty.</returns>
    private static string? FormatShopItems(IReadOnlyList<KofiShopItem>? items)
    {
        if (items is null || items.Count == 0)
        {
            return null;
        }

        List<string> labels = [];
        foreach (KofiShopItem item in items)
        {
            string? codeOrVariation = !string.IsNullOrWhiteSpace(item.VariationName)
                ? item.VariationName.Trim()
                : !string.IsNullOrWhiteSpace(item.DirectLinkCode)
                ? item.DirectLinkCode.Trim()
                : null;
            if (codeOrVariation is null)
            {
                continue;
            }

            labels.Add(item.Quantity is > 1
                ? $"{codeOrVariation} x{item.Quantity.Value.ToString(CultureInfo.InvariantCulture)}"
                : codeOrVariation);
        }

        return labels.Count > 0 ? string.Join(", ", labels) : null;
    }
}
