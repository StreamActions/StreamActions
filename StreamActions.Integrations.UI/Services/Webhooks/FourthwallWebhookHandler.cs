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

using Microsoft.AspNetCore.Http;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.Fourthwall;

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Validates Fourthwall Base64 HMAC-SHA256 webhooks (<c>X-Fourthwall-Hmac-SHA256</c> or
/// <c>X-Fourthwall-Hmac-Apps-SHA256</c>) and returns <c>200 OK</c> upon acceptance as required by Fourthwall.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="FourthwallWebhookHandler"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Workspace-scoped secret store.</param>
/// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class FourthwallWebhookHandler(
    IWorkspaceKeyValueStore keyValueStore,
    TimeProvider? timeProvider = null) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Workspace-scoped key-value store holding Fourthwall webhook signing secrets copied from the dashboard.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Clock supplying fallback event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public string ProviderId => IntegrationProviderIds.Fourthwall;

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
                "Fourthwall webhook secret is not configured for this workspace.");
        }

        string? signatureHeader = FourthwallWebhookParser.ResolveSignatureHeader(request.Headers);
        FourthwallWebhookParseResult parseResult = FourthwallWebhookParser.ParseAndVerify(
            request.RawBody.Span,
            secret,
            signatureHeader);
        if (!parseResult.IsValid || parseResult.Event is null)
        {
            return parseResult.Status == FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.InvalidSignature
                ? IntegrationWebhookValidationResult.Unauthorized(
                    IntegrationWebhookRejectionReason.InvalidSignature,
                    parseResult.ErrorMessage)
                : IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage);
        }

        FourthwallWebhookEvent parsedEvent = parseResult.Event;
        string normalizedEventType = parsedEvent.NormalizedEventType ?? "core.stream.merch_order";
        string donorName = IntegrationWebhookHandlerHelpers.ResolveDisplayName(parsedEvent.SupporterName, isAnonymous: false);
        DateTimeOffset occurredAtUtc = (parsedEvent.CreatedAtUtc
            ?? (request.ReceivedAtUtc != default ? request.ReceivedAtUtc : this._timeProvider.GetUtcNow())).ToUniversalTime();

        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            this.ProviderId,
            parsedEvent.Id ?? parsedEvent.EntityId,
            donorName,
            parsedEvent.Amount?.Value,
            amountMinorUnits: null,
            CurrencyAmountHelper.NormalizeCurrencyCode(parsedEvent.Amount?.Currency),
            parsedEvent.Message,
            parsedEvent.ItemName,
            parsedEvent.TierName,
            isAnonymous: false,
            parsedEvent.TestMode == true,
            occurredAtUtc);

        if (!string.IsNullOrWhiteSpace(parsedEvent.Type))
        {
            metadata["fourthwall_event"] = parsedEvent.Type;
        }

        if (!string.IsNullOrWhiteSpace(parsedEvent.EntityId))
        {
            metadata["order_id"] = parsedEvent.EntityId;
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
            MessageId: IntegrationWebhookHandlerHelpers.BuildMessageId(
                this.ProviderId,
                normalizedEventType,
                parsedEvent.Id ?? parsedEvent.EntityId),
            EventType: normalizedEventType,
            ActorDisplayName: donorName,
            ViewerMessageText: parsedEvent.Message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);

        return IntegrationWebhookValidationResult.Accepted([normalized], StatusCodes.Status200OK);
    }
}
