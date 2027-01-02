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

using Microsoft.AspNetCore.Http;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Charity.Tiltify;
using StreamActions.Integrations.Common;
using System.Globalization;

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Validates timestamped Base64 HMAC-SHA256 Tiltify API v5 webhooks (<c>X-Tiltify-Signature</c> and
/// ISO-8601 <c>X-Tiltify-Timestamp</c> within ±5 minutes), tolerates Tiltify's misspelled
/// <c>X-Tiltify-Verision</c> header, returns <c>200 OK</c>, and normalizes donation and fact updates.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="TiltifyWebhookHandler"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Workspace-scoped store holding Tiltify webhook signing secrets.</param>
/// <param name="timeProvider">Optional clock instance used for replay window validation; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class TiltifyWebhookHandler(
    IWorkspaceKeyValueStore keyValueStore,
    TimeProvider? timeProvider = null) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Workspace-scoped key-value store holding Tiltify webhook signing secrets.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Clock supplying the current UTC time for ±5 minute replay validation.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public string ProviderId => IntegrationProviderIds.Tiltify;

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
                "Tiltify webhook secret is not configured for this workspace.");
        }

        string? signatureHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, TiltifyWebhookParser.SignatureHeader);
        string? timestampHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, TiltifyWebhookParser.TimestampHeader);
        string? versionHeader = TiltifyWebhookParser.ResolveVersionHeader(request.Headers, out bool usedMisspelledVersionHeader);

        TiltifyWebhookParseResult parseResult = TiltifyWebhookParser.ParseAndVerify(
            request.RawBody.Span,
            secret,
            signatureHeader,
            timestampHeader,
            this._timeProvider,
            versionHeader,
            usedMisspelledVersionHeader);

        if (!parseResult.IsValid || parseResult.Event is null)
        {
            return parseResult.Status switch
            {
                TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.InvalidSignature =>
                    IntegrationWebhookValidationResult.Unauthorized(
                        IntegrationWebhookRejectionReason.InvalidSignature,
                        parseResult.ErrorMessage),
                TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.ExpiredTimestamp =>
                    IntegrationWebhookValidationResult.Unauthorized(
                        IntegrationWebhookRejectionReason.ExpiredTimestamp,
                        parseResult.ErrorMessage),
                TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.MalformedPayload =>
                    IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage),
                TiltifyWebhookParseResult.TiltifyWebhookParseStatuses.Success or null =>
                    IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage),
                _ => IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage)
            };
        }

        TiltifyWebhookEvent parsedEvent = parseResult.Event;
        string normalizedEventType = parsedEvent.NormalizedEventType ?? "core.stream.charity_donation";
        bool isAnonymous = parsedEvent.Donation?.IsAnonymous == true;
        string actorName = parsedEvent.Donation is not null
            ? IntegrationWebhookHandlerHelpers.ResolveDisplayName(parsedEvent.Donation.DonorName, isAnonymous)
            : (string.IsNullOrWhiteSpace(parsedEvent.Facts?.Name) ? "Tiltify" : parsedEvent.Facts.Name.Trim());
        DateTimeOffset occurredAtUtc = (parsedEvent.EventCreatedAtUtc ?? this._timeProvider.GetUtcNow()).ToUniversalTime();

        decimal? amount = parsedEvent.Donation?.Amount?.Value
            ?? parsedEvent.Facts?.TotalAmountRaised?.Value
            ?? parsedEvent.Facts?.AmountRaised?.Value;
        string currency = CurrencyAmountHelper.NormalizeCurrencyCode(
            parsedEvent.Donation?.Amount?.Currency
            ?? parsedEvent.Facts?.TotalAmountRaised?.Currency
            ?? parsedEvent.Facts?.AmountRaised?.Currency);

        string? externalId = parsedEvent.Donation?.Id ?? parsedEvent.MetaId ?? parsedEvent.DataId;
        string? message = parsedEvent.Donation?.DonorComment;

        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            this.ProviderId,
            externalId,
            actorName,
            amount,
            amountMinorUnits: null,
            currency,
            message,
            itemName: parsedEvent.Facts?.Name,
            tierName: null,
            isAnonymous,
            isTest: false,
            occurredAtUtc);

        metadata[IntegrationMetadataKeys.Area] = IntegrationArea.Charity.ToString();

        if (!string.IsNullOrWhiteSpace(parsedEvent.CampaignId))
        {
            metadata[IntegrationMetadataKeys.CampaignId] = parsedEvent.CampaignId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(parsedEvent.EventType))
        {
            metadata["tiltify_event"] = parsedEvent.EventType;
        }

        if (!string.IsNullOrWhiteSpace(parsedEvent.Version))
        {
            metadata["tiltify_version"] = parsedEvent.Version;
        }

        if (parsedEvent.UsedMisspelledVersionHeader == true)
        {
            metadata["tiltify_version_header_typo"] = "true";
        }

        if (parsedEvent.Facts?.Goal?.Value is decimal goalValue)
        {
            metadata["goal_amount"] = goalValue.ToString(CultureInfo.InvariantCulture);
        }

        if (parsedEvent.Facts?.TotalAmountRaised?.Value is decimal totalRaised)
        {
            metadata["total_raised"] = totalRaised.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(parsedEvent.Donation?.RewardId))
        {
            metadata["reward_id"] = parsedEvent.Donation.RewardId.Trim();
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
                externalId),
            EventType: normalizedEventType,
            ActorDisplayName: actorName,
            ViewerMessageText: message,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);

        return IntegrationWebhookValidationResult.Accepted([normalized], StatusCodes.Status200OK);
    }
}
