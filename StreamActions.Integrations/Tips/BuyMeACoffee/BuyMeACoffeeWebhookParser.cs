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

namespace StreamActions.Integrations.Tips.BuyMeACoffee;

/// <summary>
/// Verifies lowercase hex HMAC-SHA256 signatures and normalizes Buy Me a Coffee webhook payloads.
/// </summary>
[DocParser("Buy Me a Coffee Webhooks OpenAPI", 291, "https://cdn.buymeacoffee.com/assets/integrations/bmc-webhooks-openapi.json", "buymeacoffee/BuyMeACoffeeParser")]
[DocParser("Buy Me a Coffee Developer Portal", 291, "https://developers.buymeacoffee.com/", "buymeacoffee/BuyMeACoffeeParser")]
public static class BuyMeACoffeeWebhookParser
{
    /// <summary>
    /// HTTP header carrying the lowercase hexadecimal HMAC-SHA256 signature.
    /// </summary>
    public const string SignatureHeader = "x-signature-sha256";

    /// <summary>
    /// Verifies <c>x-signature-sha256</c> and parses either <c>data</c> or legacy <c>response</c> webhook envelopes.
    /// </summary>
    /// <param name="rawBody">The raw UTF-8 webhook request body bytes.</param>
    /// <param name="secret">The configured webhook signing secret.</param>
    /// <param name="signatureHeader">The <c>x-signature-sha256</c> header value.</param>
    /// <returns>A <see cref="BuyMeACoffeeWebhookParseResult"/> describing acceptance or rejection.</returns>
    public static BuyMeACoffeeWebhookParseResult ParseAndVerify(
        ReadOnlySpan<byte> rawBody,
        string? secret,
        string? signatureHeader)
    {
        if (!WebhookSignatureVerifier.VerifyHmacSha256Hex(rawBody, secret, signatureHeader))
        {
            return new()
            {
                Status = BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.InvalidSignature,
                ErrorMessage = "Buy Me a Coffee HMAC-SHA256 signature did not match."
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
                Status = BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.MalformedPayload,
                ErrorMessage = "Buy Me a Coffee webhook body is not valid JSON."
            };
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Status = BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = "Buy Me a Coffee webhook payload must be a JSON object."
                };
            }

            string? eventType = BuyMeACoffeeJsonParser.ReadString(root, "type", "event");
            string? normalizedType = MapNormalizedEventType(eventType);
            if (string.IsNullOrWhiteSpace(eventType) || normalizedType is null)
            {
                return new()
                {
                    Status = BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.MalformedPayload,
                    ErrorMessage = $"Unsupported or missing Buy Me a Coffee webhook event type '{eventType}'."
                };
            }

            JsonElement payload = ResolveEnvelope(root);
            (string? extraTitle, int? extraQuantity, decimal? extraAmount) = ExtractExtrasSummary(payload);

            decimal? amount = BuyMeACoffeeJsonParser.ReadDecimal(payload, "amount", "total", "price", "extra_price");
            int? quantity = BuyMeACoffeeJsonParser.ReadInt32(payload, "quantity", "support_coffees", "coffee_count") ?? extraQuantity;
            if (!amount.HasValue)
            {
                decimal? coffeePrice = BuyMeACoffeeJsonParser.ReadDecimal(payload, "support_coffee_price", "coffee_price");
                amount = coffeePrice.HasValue ? quantity is > 0 ? coffeePrice.Value * quantity.Value : coffeePrice.Value : extraAmount;
            }

            string? currency = BuyMeACoffeeJsonParser.ReadString(payload, "currency", "support_currency", "extra_currency");
            string? eventId = BuyMeACoffeeJsonParser.ReadString(root, "event_id")
                ?? BuyMeACoffeeJsonParser.ReadString(payload, "event_id", "id", "support_id", "subscription_id", "purchase_id", "transaction_id");

            string? itemName = BuyMeACoffeeJsonParser.ReadString(payload, "extra_title", "title", "product_name") ?? extraTitle;
            bool? liveMode = BuyMeACoffeeJsonParser.ReadBoolean(root, "live_mode")
                ?? BuyMeACoffeeJsonParser.ReadBoolean(payload, "live_mode");

            return new()
            {
                Status = BuyMeACoffeeWebhookParseResult.BuyMeACoffeeWebhookParseStatuses.Success,
                Event = new()
                {
                    EventType = eventType.Trim(),
                    NormalizedEventType = normalizedType,
                    EventId = eventId,
                    SupporterName = BuyMeACoffeeJsonParser.ReadString(payload, "supporter_name", "payer_name", "name"),
                    Amount = amount,
                    Currency = CurrencyAmountHelper.NormalizeCurrencyCode(currency),
                    Message = BuyMeACoffeeJsonParser.ReadString(payload, "support_note", "message", "note", "supporter_feedback"),
                    TierName = BuyMeACoffeeJsonParser.ReadString(payload, "membership_level_name", "tier_name", "level_name"),
                    ItemName = itemName,
                    Quantity = quantity,
                    Status = BuyMeACoffeeJsonParser.ReadString(payload, "status"),
                    LiveMode = liveMode,
                    CreatedAtUtc = BuyMeACoffeeJsonParser.ReadTimestampUtc(payload, "created_on", "support_created_on", "subscription_created_on", "timestamp")
                        ?? BuyMeACoffeeJsonParser.ReadTimestampUtc(root, "created", "timestamp")
                }
            };
        }
    }

    /// <summary>
    /// Maps a Buy Me a Coffee webhook event name to its normalized category.
    /// </summary>
    /// <param name="eventType">The raw event type string.</param>
    /// <returns><c>"tip"</c>, <c>"membership"</c>, <c>"merch"</c>, or <see langword="null"/> when unsupported.</returns>
    public static string? MapNormalizedEventType(string? eventType) => string.IsNullOrWhiteSpace(eventType)
            ? null
            : eventType.Trim().ToUpperInvariant() switch
            {
                "DONATION.CREATED" => "tip",
                "MEMBERSHIP.STARTED" or "MEMBERSHIP.UPDATED" or "MEMBERSHIP.CANCELLED" => "membership",
                "EXTRA_PURCHASE.CREATED" => "merch",
                _ => null
            };

    /// <summary>
    /// Resolves the inner payload object from <c>data</c>, falling back to legacy <c>response</c> or the root object.
    /// </summary>
    /// <param name="root">The root JSON document object.</param>
    /// <returns>The envelope object containing supporter and payment fields.</returns>
    private static JsonElement ResolveEnvelope(JsonElement root) =>
        BuyMeACoffeeJsonParser.TryGetProperty(root, ["data"], out JsonElement dataElement) && dataElement.ValueKind == JsonValueKind.Object
            ? dataElement
            : BuyMeACoffeeJsonParser.TryGetProperty(root, ["response"], out JsonElement responseElement) && responseElement.ValueKind == JsonValueKind.Object
            ? responseElement
            : root;

    /// <summary>
    /// Extracts item summary title, total quantity, and total amount from an <c>extras</c> array when present.
    /// </summary>
    /// <param name="payload">The resolved webhook payload object.</param>
    /// <returns>A tuple containing joined item title, summed quantity, and summed amount.</returns>
    private static (string? Title, int? Quantity, decimal? Amount) ExtractExtrasSummary(JsonElement payload)
    {
        if (!BuyMeACoffeeJsonParser.TryGetProperty(payload, ["extras"], out JsonElement extrasElement)
            || extrasElement.ValueKind != JsonValueKind.Array)
        {
            return (null, null, null);
        }

        List<string> titles = [];
        int totalQuantity = 0;
        bool hasQuantity = false;
        decimal totalAmount = 0m;
        bool hasAmount = false;

        foreach (JsonElement extra in extrasElement.EnumerateArray())
        {
            if (extra.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? title = BuyMeACoffeeJsonParser.ReadString(extra, "title", "extra_title", "name");
            if (!string.IsNullOrWhiteSpace(title))
            {
                titles.Add(title.Trim());
            }

            int? quantity = BuyMeACoffeeJsonParser.ReadInt32(extra, "quantity");
            if (quantity.HasValue)
            {
                totalQuantity += quantity.Value;
                hasQuantity = true;
            }

            decimal? price = BuyMeACoffeeJsonParser.ReadDecimal(extra, "amount", "price", "extra_price");
            if (price.HasValue)
            {
                totalAmount += quantity is > 0 ? price.Value * quantity.Value : price.Value;
                hasAmount = true;
            }
        }

        return (
            titles.Count > 0 ? string.Join(", ", titles) : null,
            hasQuantity ? totalQuantity : null,
            hasAmount ? totalAmount : null);
    }
}
