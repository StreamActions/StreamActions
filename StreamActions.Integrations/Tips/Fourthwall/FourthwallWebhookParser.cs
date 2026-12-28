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

namespace StreamActions.Integrations.Tips.Fourthwall;

/// <summary>
/// Verifies Base64 HMAC-SHA256 signatures and parses Fourthwall Open API and Platform App webhook deliveries.
/// </summary>
[DocParser("Fourthwall Open API and Webhooks", 292, "https://docs.fourthwall.com/llms.txt", "fourthwall/FourthwallParser")]
public static class FourthwallWebhookParser
{
    /// <summary>
    /// HTTP header carrying the Base64 HMAC-SHA256 signature for standard shop webhooks.
    /// </summary>
    public const string HmacSignatureHeader = "X-Fourthwall-Hmac-SHA256";

    /// <summary>
    /// HTTP header carrying the Base64 HMAC-SHA256 signature for Platform App webhooks.
    /// </summary>
    public const string AppsHmacSignatureHeader = "X-Fourthwall-Hmac-Apps-SHA256";

    /// <summary>
    /// Gets the set of supported Fourthwall webhook event types.
    /// </summary>
    public static IReadOnlySet<string> SupportedEventTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ORDER_PLACED",
        "ORDER_UPDATED",
        "DONATION",
        "GIFT_PURCHASE",
        "SUBSCRIPTION_PURCHASED",
        "SUBSCRIPTION_CHANGED",
        "SUBSCRIPTION_EXPIRED",
        "THANK_YOU_SENT"
    };

    /// <summary>
    /// Resolves the signature header value from either <see cref="HmacSignatureHeader"/> or <see cref="AppsHmacSignatureHeader"/>.
    /// </summary>
    /// <param name="headers">The HTTP request headers dictionary.</param>
    /// <returns>The first non-empty signature header value, or <see langword="null"/> if neither header is present.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="headers"/> is <see langword="null"/>.</exception>
    public static string? ResolveSignatureHeader(IReadOnlyDictionary<string, string?> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        string? primary = FindHeader(headers, HmacSignatureHeader);
        return !string.IsNullOrWhiteSpace(primary)
            ? primary
            : FindHeader(headers, AppsHmacSignatureHeader);
    }

    /// <summary>
    /// Verifies the Base64 HMAC-SHA256 signature and parses a Fourthwall webhook JSON document.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The configured webhook signing secret copied from the Fourthwall dashboard.</param>
    /// <param name="signatureHeader">The value of <c>X-Fourthwall-Hmac-SHA256</c> or <c>X-Fourthwall-Hmac-Apps-SHA256</c>.</param>
    /// <returns>A <see cref="FourthwallWebhookParseResult"/> describing acceptance or rejection.</returns>
    public static FourthwallWebhookParseResult ParseAndVerify(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? signatureHeader)
    {
        if (!WebhookSignatureVerifier.VerifyHmacSha256Base64(rawBody, secret, signatureHeader))
        {
            return new()
            {
                Status = FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.InvalidSignature,
                ErrorMessage = "Fourthwall HMAC-SHA256 Base64 signature did not match."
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
                Status = FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Fourthwall webhook body is not valid JSON."
            };
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Fourthwall webhook payload must be a JSON object."
                };
            }

            string? eventType = FourthwallJsonParser.ReadString(root, "type");
            if (string.IsNullOrWhiteSpace(eventType) || !SupportedEventTypes.Contains(eventType.Trim()))
            {
                return new()
                {
                    Status = FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = $"Unsupported or missing Fourthwall webhook event type '{eventType}'."
                };
            }

            string trimmedType = eventType.Trim().ToUpperInvariant();
            string normalizedEventType = MapNormalizedEventType(trimmedType);

            JsonElement data = FourthwallJsonParser.TryGetProperty(root, ["data"], out JsonElement dataElement) && dataElement.ValueKind == JsonValueKind.Object
                ? dataElement
                : root;

            FourthwallMoney? amount = FourthwallJsonParser.ReadNestedMoney(data, "amounts", "total")
                ?? FourthwallJsonParser.ReadNestedMoney(data, "amount")
                ?? FourthwallJsonParser.ReadNestedMoney(data, "total")
                ?? FourthwallJsonParser.ReadNestedMoney(data, "subscription", "amount");

            string? itemName = ExtractItemName(data);
            string? supporterName = FourthwallJsonParser.ReadString(data, "username", "buyerName", "name", "from")
                ?? FourthwallJsonParser.ReadNestedString(data, "shipping", "name")
                ?? FourthwallJsonParser.ReadNestedString(data, "buyer", "name")
                ?? FourthwallJsonParser.ReadNestedString(data, "supporter", "name");

            string? tierName = FourthwallJsonParser.ReadNestedString(data, "variant", "tier", "name")
                ?? FourthwallJsonParser.ReadNestedString(data, "tier", "name")
                ?? FourthwallJsonParser.ReadString(data, "membershipTier", "tierName");

            return new()
            {
                Status = FourthwallWebhookParseResult.FourthwallWebhookParseStatuses.Success,
                Event = new()
                {
                    Id = FourthwallJsonParser.ReadString(root, "id"),
                    Type = trimmedType,
                    NormalizedEventType = normalizedEventType,
                    ApiVersion = FourthwallJsonParser.ReadString(root, "apiVersion"),
                    CreatedAtUtc = FourthwallJsonParser.ReadTimestampUtc(root, "createdAt"),
                    TestMode = FourthwallJsonParser.ReadBoolean(root, "testMode"),
                    ShopId = FourthwallJsonParser.ReadString(root, "shopId")
                        ?? FourthwallJsonParser.ReadString(data, "shopId"),
                    EntityId = FourthwallJsonParser.ReadString(data, "id", "friendlyId"),
                    SupporterName = supporterName,
                    Amount = amount,
                    Message = FourthwallJsonParser.ReadString(data, "message", "note", "comment"),
                    ItemName = itemName,
                    TierName = tierName,
                    Status = FourthwallJsonParser.ReadString(data, "status")
                }
            };
        }
    }

    /// <summary>
    /// Maps a Fourthwall uppercase webhook type to its normalized platform event type.
    /// </summary>
    /// <param name="eventType">The uppercase Fourthwall event type.</param>
    /// <returns><c>"tip"</c>, <c>"membership"</c>, or <c>"core.stream.merch_order"</c>.</returns>
    public static string MapNormalizedEventType(string eventType) => eventType switch
    {
        "DONATION" or "THANK_YOU_SENT" => "tip",
        "SUBSCRIPTION_PURCHASED" or "SUBSCRIPTION_CHANGED" or "SUBSCRIPTION_EXPIRED" => "membership",
        _ => "core.stream.merch_order"
    };

    /// <summary>
    /// Extracts a single or comma-joined product or offer title from the webhook <c>data</c> object.
    /// </summary>
    /// <param name="data">The webhook <c>data</c> object.</param>
    /// <returns>The item title summary, or <see langword="null"/> when unavailable.</returns>
    private static string? ExtractItemName(JsonElement data)
    {
        string? singleOffer = FourthwallJsonParser.ReadNestedString(data, "offer", "name")
            ?? FourthwallJsonParser.ReadNestedString(data, "product", "name")
            ?? FourthwallJsonParser.ReadString(data, "offerName", "itemName");
        if (!string.IsNullOrWhiteSpace(singleOffer))
        {
            return singleOffer.Trim();
        }

        if (!FourthwallJsonParser.TryGetProperty(data, ["offers", "items"], out JsonElement offersElement)
            || offersElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<string> names = [];
        foreach (JsonElement offer in offersElement.EnumerateArray())
        {
            if (offer.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? name = FourthwallJsonParser.ReadString(offer, "name", "title");
            if (!string.IsNullOrWhiteSpace(name))
            {
                names.Add(name.Trim());
            }
        }

        return names.Count > 0 ? string.Join(", ", names) : null;
    }

    /// <summary>
    /// Looks up a header value case-insensitively regardless of dictionary comparer.
    /// </summary>
    /// <param name="headers">The header dictionary.</param>
    /// <param name="headerName">The target header name.</param>
    /// <returns>The header value if found; otherwise <see langword="null"/>.</returns>
    private static string? FindHeader(IReadOnlyDictionary<string, string?> headers, string headerName)
    {
        if (headers.TryGetValue(headerName, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            return exact;
        }

        foreach (KeyValuePair<string, string?> entry in headers)
        {
            if (string.Equals(entry.Key, headerName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(entry.Value))
            {
                return entry.Value;
            }
        }

        return null;
    }
}
