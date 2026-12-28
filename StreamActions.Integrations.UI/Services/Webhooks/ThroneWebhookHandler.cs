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
using StreamActions.Integrations.Tips.Throne;

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Validates timestamped Ed25519 Throne wishlist webhooks (enforcing a ±5 minute replay window)
/// and masks item names and thumbnails for surprise gifts.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ThroneWebhookHandler"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Workspace-scoped store providing optional Ed25519 public key overrides.</param>
/// <param name="timeProvider">Optional clock instance used for replay window validation; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class ThroneWebhookHandler(
    IWorkspaceKeyValueStore keyValueStore,
    TimeProvider? timeProvider = null) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Workspace-scoped key-value store checked for an optional Ed25519 <c>public_key</c> override.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Clock supplying the current UTC time for ±5 minute replay protection.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public string ProviderId => IntegrationProviderIds.Throne;

    /// <inheritdoc/>
    public async ValueTask<IntegrationWebhookValidationResult> ValidateAndParseAsync(
        IntegrationWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? publicKeyOverride = await this._keyValueStore
            .GetStringAsync(
                request.WorkspaceId,
                IntegrationWebhookHandlerHelpers.SecretsTableName,
                this.ProviderId,
                IntegrationWebhookHandlerHelpers.PublicKeyVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);

        string? signatureHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, ThroneWebhookParser.SignatureHeader);
        string? timestampHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, ThroneWebhookParser.TimestampHeader);

        ThroneWebhookParseResult parseResult = ThroneWebhookParser.ParseAndVerify(
            request.RawBody.Span,
            signatureHeader,
            timestampHeader,
            this._timeProvider,
            publicKeyOverride);
        if (!parseResult.IsValid || parseResult.Event is null)
        {
            return parseResult.Status switch
            {
                ThroneWebhookParseResult.ThroneWebhookParseStatuses.ExpiredTimestamp =>
                    IntegrationWebhookValidationResult.Unauthorized(
                        IntegrationWebhookRejectionReason.ExpiredTimestamp,
                        parseResult.ErrorMessage),
                ThroneWebhookParseResult.ThroneWebhookParseStatuses.InvalidSignature =>
                    IntegrationWebhookValidationResult.Unauthorized(
                        IntegrationWebhookRejectionReason.InvalidSignature,
                        parseResult.ErrorMessage),
                ThroneWebhookParseResult.ThroneWebhookParseStatuses.Success => throw new NotImplementedException(),
                ThroneWebhookParseResult.ThroneWebhookParseStatuses.MalformedPayload => throw new NotImplementedException(),
                null => throw new NotImplementedException(),
                _ => IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage)
            };
        }

        ThroneWebhookEvent parsedEvent = parseResult.Event;
        string normalizedEventType = parsedEvent.NormalizedEventType ?? "core.stream.wishlist_gift";
        bool isSurpriseGift = parsedEvent.IsSurpriseGift == true;
        bool isAnonymous = parsedEvent.IsAnonymous == true;
        string donorName = IntegrationWebhookHandlerHelpers.ResolveDisplayName(parsedEvent.BuyerName, isAnonymous);
        DateTimeOffset occurredAtUtc = (parsedEvent.CreatedAtUtc ?? this._timeProvider.GetUtcNow()).ToUniversalTime();
        string? itemName = isSurpriseGift ? ThroneWebhookParser.SurpriseGiftMask : parsedEvent.ItemName;

        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            this.ProviderId,
            parsedEvent.EventId,
            donorName,
            parsedEvent.Amount,
            parsedEvent.AmountMinorUnits,
            CurrencyAmountHelper.NormalizeCurrencyCode(parsedEvent.Currency),
            parsedEvent.Message,
            itemName,
            tierName: null,
            isAnonymous,
            isTest: false,
            occurredAtUtc);

        metadata["is_surprise"] = isSurpriseGift ? "true" : "false";
        metadata["isSurpriseGift"] = isSurpriseGift ? "true" : "false";

        if (!string.IsNullOrWhiteSpace(parsedEvent.EventType))
        {
            metadata["throne_event"] = parsedEvent.EventType;
        }

        if (!isSurpriseGift && parsedEvent.ItemThumbnailUrl is not null)
        {
            metadata["item_thumbnail_url"] = parsedEvent.ItemThumbnailUrl.ToString();
        }

        NormalizedPlatformEvent normalized = new(
            WorkspaceId: request.WorkspaceId,
            PlatformId: this.ProviderId,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: this.ProviderId,
            ChannelLogin: this.ProviderId,
            MessageId: IntegrationWebhookHandlerHelpers.BuildMessageId(this.ProviderId, normalizedEventType, parsedEvent.EventId),
            EventType: normalizedEventType,
            ActorDisplayName: donorName,
            ViewerMessageText: parsedEvent.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);

        return IntegrationWebhookValidationResult.Accepted([normalized]);
    }
}
