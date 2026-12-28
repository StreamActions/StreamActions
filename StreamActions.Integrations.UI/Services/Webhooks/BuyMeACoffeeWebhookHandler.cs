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
using StreamActions.Integrations.Tips.BuyMeACoffee;

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Validates Buy Me a Coffee HMAC-SHA256 webhooks and normalizes them to <c>"tip"</c>, <c>"membership"</c>,
/// or <c>"core.stream.merch_order"</c> events.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BuyMeACoffeeWebhookHandler"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Workspace-scoped secret store.</param>
/// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class BuyMeACoffeeWebhookHandler(
    IWorkspaceKeyValueStore keyValueStore,
    TimeProvider? timeProvider = null) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Workspace-scoped key-value store holding Buy Me a Coffee webhook signing secrets.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Clock supplying fallback event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public string ProviderId => IntegrationProviderIds.BuyMeACoffee;

    /// <inheritdoc/>
    public async ValueTask<IntegrationWebhookValidationResult> ValidateAndParseAsync(
        IntegrationWebhookRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? secret = await this._keyValueStore
            .GetStringAsync(
                request.WorkspaceId,
                IntegrationWebhookHandlerHelpers.SecretsTableName,
                this.ProviderId,
                IntegrationWebhookHandlerHelpers.WebhookSecretVariable,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret))
        {
            return IntegrationWebhookValidationResult.Unauthorized(
                IntegrationWebhookRejectionReason.InvalidSignature,
                "Buy Me a Coffee webhook secret is not configured for this workspace.");
        }

        string? signatureHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, BuyMeACoffeeWebhookParser.SignatureHeader);
        BuyMeACoffeeWebhookParseResult parseResult = BuyMeACoffeeWebhookParser.ParseAndVerify(
            request.RawBody.Span,
            secret,
            signatureHeader);
        if (!parseResult.IsValid || parseResult.Event is null)
        {
            return parseResult.Status == BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.InvalidSignature
                ? IntegrationWebhookValidationResult.Unauthorized(
                    IntegrationWebhookRejectionReason.InvalidSignature,
                    parseResult.ErrorMessage)
                : IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage);
        }

        BuyMeACoffeeWebhookEvent parsedEvent = parseResult.Event;
        string normalizedEventType = parsedEvent.NormalizedEventType switch
        {
            "membership" => "membership",
            "merch" => "core.stream.merch_order",
            _ => "tip"
        };

        string donorName = IntegrationWebhookHandlerHelpers.ResolveDisplayName(parsedEvent.SupporterName, isAnonymous: false);
        bool isTest = parsedEvent.LiveMode == false;
        DateTimeOffset occurredAtUtc = (parsedEvent.CreatedAtUtc
            ?? (request.ReceivedAtUtc != default ? request.ReceivedAtUtc : this._timeProvider.GetUtcNow())).ToUniversalTime();

        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            this.ProviderId,
            parsedEvent.EventId,
            donorName,
            parsedEvent.Amount,
            amountMinorUnits: null,
            CurrencyAmountHelper.NormalizeCurrencyCode(parsedEvent.Currency),
            parsedEvent.Message,
            parsedEvent.ItemName,
            parsedEvent.TierName,
            isAnonymous: false,
            isTest,
            occurredAtUtc);

        if (!string.IsNullOrWhiteSpace(parsedEvent.EventType))
        {
            metadata["bmc_event"] = parsedEvent.EventType;
        }

        if (!string.IsNullOrWhiteSpace(parsedEvent.Status))
        {
            metadata["status"] = parsedEvent.Status;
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
