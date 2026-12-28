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

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Tips.Kofi;

/// <summary>
/// Represents a single line item inside a Ko-fi <c>Shop Order</c> webhook payload.
/// </summary>
public sealed record KofiShopItem
{
    /// <summary>
    /// Gets the direct link product code identifying the purchased shop item.
    /// </summary>
    [JsonPropertyName("direct_link_code")]
    public string? DirectLinkCode { get; init; }

    /// <summary>
    /// Gets the selected item variation name, if applicable.
    /// </summary>
    [JsonPropertyName("variation_name")]
    public string? VariationName { get; init; }

    /// <summary>
    /// Gets the purchased item quantity.
    /// </summary>
    [JsonPropertyName("quantity")]
    public int? Quantity { get; init; }

    /// <summary>
    /// Parses a <see cref="KofiShopItem"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object element representing the shop item.</param>
    /// <returns>The parsed <see cref="KofiShopItem"/>, or <see langword="null"/> when <paramref name="element"/> is not an object.</returns>
    internal static KofiShopItem? FromJsonElement(JsonElement element) => element.ValueKind != JsonValueKind.Object
        ? null
        : new()
        {
            DirectLinkCode = KofiJsonParser.ReadString(element, "direct_link_code"),
            VariationName = KofiJsonParser.ReadString(element, "variation_name"),
            Quantity = KofiJsonParser.ReadInt32(element, "quantity")
        };
}

/// <summary>
/// Represents the decoded JSON payload delivered inside the <c>data</c> form field of a Ko-fi webhook request.
/// </summary>
public sealed record KofiWebhookPayload
{
    /// <summary>
    /// Gets the static verification token configured for the creator's Ko-fi webhook.
    /// </summary>
    [JsonPropertyName("verification_token")]
    public string? VerificationToken { get; init; }

    /// <summary>
    /// Gets the unique Ko-fi webhook delivery message identifier.
    /// </summary>
    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }

    /// <summary>
    /// Gets the Ko-fi transaction identifier associated with the payment.
    /// </summary>
    [JsonPropertyName("kofi_transaction_id")]
    public string? KofiTransactionId { get; init; }

    /// <summary>
    /// Gets the UTC timestamp reported by Ko-fi for the event.
    /// </summary>
    [JsonPropertyName("timestamp")]
    public DateTimeOffset? TimestampUtc { get; init; }

    /// <summary>
    /// Gets the Ko-fi event type (<c>Donation</c>, <c>Subscription</c>, <c>Shop Order</c>, or <c>Commission</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets a value indicating whether the supporter chose to make the event public.
    /// </summary>
    [JsonPropertyName("is_public")]
    public bool? IsPublic { get; init; }

    /// <summary>
    /// Gets the supporter display name.
    /// </summary>
    [JsonPropertyName("from_name")]
    public string? FromName { get; init; }

    /// <summary>
    /// Gets the optional supporter message attached to the event.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// Gets the monetary amount parsed from a string or numeric JSON value.
    /// </summary>
    [JsonPropertyName("amount")]
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// Gets a value indicating whether the payment belongs to a recurring subscription.
    /// </summary>
    [JsonPropertyName("is_subscription_payment")]
    public bool? IsSubscriptionPayment { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is the supporter's first payment for a subscription.
    /// </summary>
    [JsonPropertyName("is_first_subscription_payment")]
    public bool? IsFirstSubscriptionPayment { get; init; }

    /// <summary>
    /// Gets the membership tier name when <see cref="IsSubscriptionPayment"/> is <see langword="true"/>.
    /// </summary>
    [JsonPropertyName("tier_name")]
    public string? TierName { get; init; }

    /// <summary>
    /// Gets the purchased shop line items when <see cref="Type"/> is <c>Shop Order</c>.
    /// </summary>
    [JsonPropertyName("shop_items")]
    public IReadOnlyList<KofiShopItem>? ShopItems { get; init; }

    /// <summary>
    /// Gets the canonical Ko-fi URL associated with the event.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    /// <summary>
    /// Builds a composite deduplication key combining <see cref="MessageId"/> and <see cref="KofiTransactionId"/>.
    /// </summary>
    /// <returns>The composite key string, or <see langword="null"/> when both identifiers are absent.</returns>
    public string? BuildCompositeDedupKey()
    {
        string? messageId = string.IsNullOrWhiteSpace(this.MessageId) ? null : this.MessageId.Trim();
        string? transactionId = string.IsNullOrWhiteSpace(this.KofiTransactionId) ? null : this.KofiTransactionId.Trim();

        return messageId is not null && transactionId is not null
            ? $"{messageId}:{transactionId}"
            : messageId ?? transactionId;
    }

    /// <summary>
    /// Parses a <see cref="KofiWebhookPayload"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The root JSON object element decoded from the Ko-fi <c>data</c> field.</param>
    /// <returns>The parsed <see cref="KofiWebhookPayload"/>, or <see langword="null"/> when <paramref name="element"/> is not an object.</returns>
    internal static KofiWebhookPayload? FromJsonElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        List<KofiShopItem>? shopItems = null;
        if (KofiJsonParser.TryGetProperty(element, "shop_items", out JsonElement itemsElement) && itemsElement.ValueKind == JsonValueKind.Array)
        {
            shopItems = [];
            foreach (JsonElement item in itemsElement.EnumerateArray())
            {
                KofiShopItem? parsedItem = KofiShopItem.FromJsonElement(item);
                if (parsedItem is not null)
                {
                    shopItems.Add(parsedItem);
                }
            }
        }

        return new()
        {
            VerificationToken = KofiJsonParser.ReadString(element, "verification_token"),
            MessageId = KofiJsonParser.ReadString(element, "message_id"),
            KofiTransactionId = KofiJsonParser.ReadString(element, "kofi_transaction_id"),
            TimestampUtc = KofiJsonParser.ReadTimestampUtc(element, "timestamp"),
            Type = KofiJsonParser.ReadString(element, "type"),
            IsPublic = KofiJsonParser.ReadBoolean(element, "is_public"),
            FromName = KofiJsonParser.ReadString(element, "from_name"),
            Message = KofiJsonParser.ReadString(element, "message"),
            Amount = KofiJsonParser.ReadDecimal(element, "amount"),
            Currency = KofiJsonParser.ReadString(element, "currency"),
            IsSubscriptionPayment = KofiJsonParser.ReadBoolean(element, "is_subscription_payment"),
            IsFirstSubscriptionPayment = KofiJsonParser.ReadBoolean(element, "is_first_subscription_payment"),
            TierName = KofiJsonParser.ReadString(element, "tier_name"),
            ShopItems = shopItems,
            Url = KofiJsonParser.ReadUri(element, "url")
        };
    }
}

/// <summary>
/// Represents the verification and parsing outcome of a Ko-fi webhook request.
/// </summary>
public sealed record KofiWebhookParseResult
{
    /// <summary>
    /// Gets the outcome classification.
    /// </summary>
    public KofiWebhookParseStatuses? Status { get; init; }

    /// <summary>
    /// Gets the parsed webhook payload when <see cref="Status"/> is <see cref="KofiWebhookParseStatuses.Success"/>.
    /// </summary>
    public KofiWebhookPayload? Payload { get; init; }

    /// <summary>
    /// Gets the composite deduplication key derived from <see cref="KofiWebhookPayload.MessageId"/>
    /// and <see cref="KofiWebhookPayload.KofiTransactionId"/>.
    /// </summary>
    public string? CompositeDedupKey { get; init; }

    /// <summary>
    /// Gets the diagnostic error description when parsing or verification failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether verification and parsing succeeded.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => this.Status == KofiWebhookParseStatuses.Success && this.Payload is not null;

    /// <summary>
    /// Enumerates possible Ko-fi webhook parsing outcomes.
    /// </summary>
    public enum KofiWebhookParseStatuses
    {
        /// <summary>
        /// The form body decoded, JSON parsed, and verification token matched.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The payload verification token was missing or did not match the configured token.
        /// </summary>
        InvalidToken = 1,

        /// <summary>
        /// The form body or embedded JSON payload was missing or malformed.
        /// </summary>
        MalformedPayload = 2
    }
}

/// <summary>
/// Provides defensive JSON field extraction helpers for Ko-fi webhook payloads.
/// </summary>
internal static class KofiJsonParser
{
    /// <summary>
    /// Attempts to read a JSON property by exact or case-insensitive name.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the matching property value.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    internal static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value) && value.ValueKind != JsonValueKind.Undefined)
        {
            return true;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Reads a string property, converting primitive JSON tokens to invariant text.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when absent or null.</returns>
    internal static string? ReadString(JsonElement element, string propertyName) =>
        !TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                JsonValueKind.Undefined => throw new NotImplementedException(),
                JsonValueKind.Object => throw new NotImplementedException(),
                JsonValueKind.Array => throw new NotImplementedException(),
                JsonValueKind.Null => throw new NotImplementedException(),
                _ => null
            };

    /// <summary>
    /// Reads a 32-bit integer property from a JSON number or integer string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed integer, or <see langword="null"/> when absent or invalid.</returns>
    internal static int? ReadInt32(JsonElement element, string propertyName) =>
        !TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int intValue)
            ? intValue
            : value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a decimal amount from a JSON number or numeric string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed decimal value, or <see langword="null"/> when absent or invalid.</returns>
    internal static decimal? ReadDecimal(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDecimal(out decimal numeric)
                ? numeric
                : value.TryGetDouble(out double doubleValue)
                ? Convert.ToDecimal(doubleValue, CultureInfo.InvariantCulture)
                : null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString();
            return !string.IsNullOrWhiteSpace(raw)
                && decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
                ? parsed
                : null;
        }

        return null;
    }

    /// <summary>
    /// Reads a boolean value from a JSON boolean, integer, or string representation.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when absent or invalid.</returns>
    internal static bool? ReadBoolean(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int numeric))
        {
            return numeric != 0;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString()?.Trim();
            return bool.TryParse(raw, out bool parsed)
                ? parsed
                : string.Equals(raw, "1", StringComparison.Ordinal)
                ? true
                : string.Equals(raw, "0", StringComparison.Ordinal)
                ? false
                : null;
        }

        return null;
    }

    /// <summary>
    /// Reads a UTC timestamp from an ISO-8601 string or Unix epoch seconds.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/> when absent or invalid.</returns>
    internal static DateTimeOffset? ReadTimestampUtc(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long unixSeconds))
        {
            try
            {
                return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string? raw = value.GetString();
            if (!string.IsNullOrWhiteSpace(raw)
                && DateTimeOffset.TryParse(
                    raw.Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out DateTimeOffset parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads an absolute HTTP or HTTPS <see cref="Uri"/> from a JSON string property.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The target property name.</param>
    /// <returns>The parsed HTTP(S) URI, or <see langword="null"/> when absent, invalid, or non-HTTP(S).</returns>
    internal static Uri? ReadUri(JsonElement element, string propertyName)
    {
        string? raw = ReadString(element, propertyName);
        return !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
    }
}
