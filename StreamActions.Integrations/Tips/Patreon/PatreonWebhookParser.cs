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

using StreamActions.Common.Attributes;
using StreamActions.Integrations.Common;
using System.Text.Json;

namespace StreamActions.Integrations.Tips.Patreon;

/// <summary>
/// Verifies HMAC-MD5 signatures and parses Patreon JSON:API webhook deliveries.
/// </summary>
[DocParser("Patreon API and Webhooks", 290, "https://docs.patreon.com/", "patreon/PatreonParser")]
public static class PatreonWebhookParser
{
    /// <summary>
    /// HTTP header carrying the lowercase hex HMAC-MD5 signature computed over raw request body bytes.
    /// </summary>
    public const string SignatureHeader = "X-Patreon-Signature";

    /// <summary>
    /// HTTP header carrying the Patreon webhook trigger name (for example, <c>members:pledge:create</c>).
    /// </summary>
    public const string EventHeader = "X-Patreon-Event";

    /// <summary>
    /// Gets the set of supported Patreon webhook event trigger names.
    /// </summary>
    public static IReadOnlySet<string> SupportedEvents { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "members:create",
        "members:update",
        "members:delete",
        "members:pledge:create",
        "members:pledge:update",
        "members:pledge:delete",
        "posts:publish"
    };

    /// <summary>
    /// Verifies the <c>X-Patreon-Signature</c> HMAC-MD5 header and resolves JSON:API relationships against <c>included</c>.
    /// </summary>
    /// <param name="rawBody">The exact raw UTF-8 request body bytes.</param>
    /// <param name="secret">The configured webhook signing secret.</param>
    /// <param name="signatureHeader">The <c>X-Patreon-Signature</c> header value.</param>
    /// <param name="eventHeader">The <c>X-Patreon-Event</c> header value.</param>
    /// <returns>A <see cref="PatreonWebhookParseResult"/> describing acceptance or rejection.</returns>
    public static PatreonWebhookParseResult ParseAndVerify(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? signatureHeader,
        string? eventHeader)
    {
        if (!WebhookSignatureVerifier.VerifyHmacMd5Hex(rawBody, secret, signatureHeader))
        {
            return new()
            {
                Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.InvalidSignature,
                ErrorMessage = "Patreon HMAC-MD5 signature did not match."
            };
        }

        if (string.IsNullOrWhiteSpace(eventHeader))
        {
            return new()
            {
                Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Missing X-Patreon-Event header."
            };
        }

        string normalizedEvent = eventHeader.Trim();
        if (!SupportedEvents.Contains(normalizedEvent))
        {
            return new()
            {
                Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload,
                ErrorMessage = $"Unsupported Patreon webhook event '{normalizedEvent}'."
            };
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawBody.ToArray());
        }
        catch (JsonException)
        {
            return new()
            {
                Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Patreon webhook body is not valid JSON."
            };
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !PatreonJsonApiResolver.TryGetProperty(root, "data", out JsonElement dataElement)
                || dataElement.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Patreon webhook JSON must contain a 'data' object."
                };
            }

            Dictionary<string, JsonElement> includedIndex = PatreonJsonApiResolver.BuildIncludedIndex(root, out int includedCount);
            if (string.Equals(normalizedEvent, "posts:publish", StringComparison.OrdinalIgnoreCase))
            {
                JsonElement attributes = PatreonJsonApiResolver.TryGetProperty(dataElement, "attributes", out JsonElement attrEl) && attrEl.ValueKind == JsonValueKind.Object
                    ? attrEl
                    : default;
                JsonElement relationships = PatreonJsonApiResolver.TryGetProperty(dataElement, "relationships", out JsonElement relEl) && relEl.ValueKind == JsonValueKind.Object
                    ? relEl
                    : default;
                string? campaignId = PatreonJsonApiResolver.ReadSingleRelationshipId(relationships, "campaign", out JsonElement _, includedIndex);

                return new()
                {
                    Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.Success,
                    Payload = new()
                    {
                        EventType = normalizedEvent,
                        CampaignId = campaignId,
                        PostId = PatreonJsonApiResolver.ReadString(dataElement, "id"),
                        PostTitle = attributes.ValueKind == JsonValueKind.Object ? PatreonJsonApiResolver.ReadString(attributes, "title") : null,
                        PostUrl = attributes.ValueKind == JsonValueKind.Object ? PatreonJsonApiResolver.ReadUri(attributes, "url") : null,
                        IncludedCount = includedCount
                    }
                };
            }

            PatreonMember? member = PatreonJsonApiResolver.ResolveMember(dataElement, includedIndex);
            return new()
            {
                Status = PatreonWebhookParseResult.PatreonWebhookParseStatuses.Success,
                Payload = new()
                {
                    EventType = normalizedEvent,
                    Member = member,
                    CampaignId = member?.CampaignId,
                    IncludedCount = includedCount
                }
            };
        }
    }
}
