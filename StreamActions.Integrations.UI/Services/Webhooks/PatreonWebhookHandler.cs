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

using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Tips.Patreon;

namespace StreamActions.Integrations.UI.Services.Webhooks;

/// <summary>
/// Validates Patreon HMAC-MD5 webhooks and emits normalized <c>"membership"</c> events for <c>members:*</c> deliveries.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PatreonWebhookHandler"/> class.
/// </para>
/// </remarks>
/// <param name="keyValueStore">Workspace-scoped secret store.</param>
/// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class PatreonWebhookHandler(
    IWorkspaceKeyValueStore keyValueStore,
    TimeProvider? timeProvider = null) : IIntegrationWebhookHandler
{
    /// <summary>
    /// Workspace-scoped key-value store holding Patreon webhook signing secrets.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore = keyValueStore ?? throw new ArgumentNullException(nameof(keyValueStore));

    /// <summary>
    /// Clock supplying fallback event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public string ProviderId => IntegrationProviderIds.Patreon;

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
                "Patreon webhook secret is not configured for this workspace.");
        }

        string? signatureHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, PatreonWebhookParser.SignatureHeader);
        string? eventHeader = IntegrationWebhookHandlerHelpers.GetHeaderValue(request.Headers, PatreonWebhookParser.EventHeader);

        PatreonWebhookParseResult parseResult = PatreonWebhookParser.ParseAndVerify(
            request.RawBody.Span,
            secret,
            signatureHeader,
            eventHeader);
        if (!parseResult.IsValid || parseResult.Payload is null)
        {
            return parseResult.Status == PatreonWebhookParseResult.PatreonWebhookParseStatuses.InvalidSignature
                ? IntegrationWebhookValidationResult.Unauthorized(
                    IntegrationWebhookRejectionReason.InvalidSignature,
                    parseResult.ErrorMessage)
                : IntegrationWebhookValidationResult.BadRequest(parseResult.ErrorMessage);
        }

        PatreonWebhookPayload payload = parseResult.Payload;
        if (string.Equals(payload.EventType, "posts:publish", StringComparison.OrdinalIgnoreCase) || payload.Member is null)
        {
            return IntegrationWebhookValidationResult.Accepted([]);
        }

        PatreonMember member = payload.Member;
        string donorName = IntegrationWebhookHandlerHelpers.ResolveDisplayName(member.FullName, isAnonymous: false);
        string? tierName = member.EntitledTiers is { Count: > 0 }
            ? string.Join(", ", member.EntitledTiers.Where(static t => !string.IsNullOrWhiteSpace(t.Title)).Select(static t => t.Title!.Trim()))
            : null;
        if (string.IsNullOrWhiteSpace(tierName))
        {
            tierName = null;
        }

        DateTimeOffset occurredAtUtc = (member.LastChargeDateUtc
            ?? member.PledgeRelationshipStartUtc
            ?? (request.ReceivedAtUtc != default ? request.ReceivedAtUtc : this._timeProvider.GetUtcNow())).ToUniversalTime();

        Dictionary<string, string> metadata = IntegrationWebhookHandlerHelpers.CreateBaseMetadata(
            this.ProviderId,
            member.Id,
            donorName,
            member.PledgeAmount,
            member.PledgeAmountCents,
            CurrencyAmountHelper.NormalizeCurrencyCode(member.CurrencyCode),
            message: null,
            itemName: null,
            tierName,
            isAnonymous: false,
            isTest: false,
            occurredAtUtc);

        if (!string.IsNullOrWhiteSpace(payload.EventType))
        {
            metadata["patreon_event"] = payload.EventType;
        }

        if (!string.IsNullOrWhiteSpace(member.PatronStatus))
        {
            metadata["patron_status"] = member.PatronStatus;
        }

        if (!string.IsNullOrWhiteSpace(payload.CampaignId))
        {
            metadata[IntegrationMetadataKeys.CampaignId] = payload.CampaignId;
        }

        NormalizedPlatformEvent normalized = new(
            WorkspaceId: request.WorkspaceId,
            PlatformId: this.ProviderId,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: this.ProviderId,
            ChannelLogin: this.ProviderId,
            MessageId: IntegrationWebhookHandlerHelpers.BuildMessageId(this.ProviderId, payload.EventType ?? "membership", member.Id),
            EventType: "membership",
            ActorUserId: member.UserId,
            ActorDisplayName: donorName,
            OccurredAtUtc: occurredAtUtc,
            Metadata: metadata);

        return IntegrationWebhookValidationResult.Accepted([normalized]);
    }
}
