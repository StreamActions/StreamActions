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

namespace StreamActions.Integrations.Tips.BuyMeACoffee;

/// <summary>
/// Represents a normalized Buy Me a Coffee webhook event extracted from either <c>data</c> or legacy <c>response</c> envelopes.
/// </summary>
public sealed record BuyMeACoffeeWebhookEvent
{
    /// <summary>
    /// Gets the raw Buy Me a Coffee webhook event type (for example, <c>donation.created</c>).
    /// </summary>
    public string? EventType { get; init; }

    /// <summary>
    /// Gets the normalized event category (<c>"tip"</c>, <c>"membership"</c>, or <c>"merch"</c>).
    /// </summary>
    public string? NormalizedEventType { get; init; }

    /// <summary>
    /// Gets the external event or transaction identifier.
    /// </summary>
    public string? EventId { get; init; }

    /// <summary>
    /// Gets the supporter or buyer display name.
    /// </summary>
    public string? SupporterName { get; init; }

    /// <summary>
    /// Gets the monetary amount parsed from a JSON string or number.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the supporter message or purchase note, if provided.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the membership level or tier name for membership events.
    /// </summary>
    public string? TierName { get; init; }

    /// <summary>
    /// Gets the extra product title or summary for <c>extra_purchase.created</c> events.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets the purchased item or coffee quantity.
    /// </summary>
    public int? Quantity { get; init; }

    /// <summary>
    /// Gets the provider-reported status string, if present.
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// Gets a value indicating whether the webhook originated in live mode (<see langword="false"/> indicates a test delivery).
    /// </summary>
    public bool? LiveMode { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the event was created.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Represents the verification and parsing outcome of a Buy Me a Coffee webhook delivery.
/// </summary>
public sealed record BuyMeACoffeeWebhookParseResult
{
    /// <summary>
    /// Gets the outcome classification.
    /// </summary>
    public BuyMeACoffeeWebhookParseStatuses? Status { get; init; }

    /// <summary>
    /// Gets the parsed webhook event when <see cref="Status"/> is <see cref="BuyMeACoffeeWebhookParseStatuses.Success"/>.
    /// </summary>
    public BuyMeACoffeeWebhookEvent? Event { get; init; }

    /// <summary>
    /// Gets the diagnostic error description when verification or parsing failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether signature verification and parsing succeeded.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => this.Status == BuyMeACoffeeWebhookParseStatuses.Success && this.Event is not null;

    /// <summary>
    /// Enumerates possible Buy Me a Coffee webhook parsing outcomes.
    /// </summary>
    public enum BuyMeACoffeeWebhookParseStatuses
    {
        /// <summary>
        /// The HMAC-SHA256 signature matched and the webhook payload parsed successfully.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The <c>x-signature-sha256</c> header was missing or did not match.
        /// </summary>
        InvalidSignature = 1,

        /// <summary>
        /// The webhook body was malformed or carried an unsupported event type.
        /// </summary>
        MalformedPayload = 2
    }
}

/// <summary>
/// Represents a Laravel-style paginated response envelope returned by Buy Me a Coffee REST v1 endpoints.
/// </summary>
/// <typeparam name="T">The item record type carried in <see cref="Data"/>.</typeparam>
public sealed record BuyMeACoffeePagedResponse<T>
{
    /// <summary>
    /// Gets the parsed items on the current page.
    /// </summary>
    public IReadOnlyList<T>? Data { get; init; }

    /// <summary>
    /// Gets the current 1-based page number (<c>current_page</c>).
    /// </summary>
    public int? CurrentPage { get; init; }

    /// <summary>
    /// Gets the final 1-based page number (<c>last_page</c>).
    /// </summary>
    public int? LastPage { get; init; }

    /// <summary>
    /// Gets the page size reported by the API (<c>per_page</c>).
    /// </summary>
    public int? PerPage { get; init; }

    /// <summary>
    /// Gets the total number of records across all pages (<c>total</c>).
    /// </summary>
    public int? Total { get; init; }

    /// <summary>
    /// Gets the next page URL reported by the API (<c>next_page_url</c>), or <see langword="null"/> on the final page.
    /// </summary>
    public Uri? NextPageUrl { get; init; }
}

/// <summary>
/// Represents a supporter donation record returned by <c>GET /api/v1/supporters</c>.
/// </summary>
public sealed record BuyMeACoffeeSupporter
{
    /// <summary>
    /// Gets the unique support transaction identifier.
    /// </summary>
    public string? SupportId { get; init; }

    /// <summary>
    /// Gets the supporter display name.
    /// </summary>
    public string? PayerName { get; init; }

    /// <summary>
    /// Gets the number of coffees purchased.
    /// </summary>
    public int? SupportCoffees { get; init; }

    /// <summary>
    /// Gets the price per coffee parsed from a string or number.
    /// </summary>
    public decimal? SupportCoffeePrice { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the optional supporter message.
    /// </summary>
    public string? SupportNote { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the support record was created.
    /// </summary>
    public DateTimeOffset? SupportCreatedOnUtc { get; init; }

    /// <summary>
    /// Gets a value indicating whether the support payment was refunded.
    /// </summary>
    public bool? IsRefunded { get; init; }

    /// <summary>
    /// Parses a <see cref="BuyMeACoffeeSupporter"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing the supporter entry.</param>
    /// <returns>The parsed record, or <see langword="null"/> when invalid.</returns>
    internal static BuyMeACoffeeSupporter? FromJsonElement(JsonElement element) => element.ValueKind != JsonValueKind.Object
        ? null
        : new()
        {
            SupportId = BuyMeACoffeeJsonParser.ReadString(element, "support_id", "id"),
            PayerName = BuyMeACoffeeJsonParser.ReadString(element, "payer_name", "supporter_name"),
            SupportCoffees = BuyMeACoffeeJsonParser.ReadInt32(element, "support_coffees"),
            SupportCoffeePrice = BuyMeACoffeeJsonParser.ReadDecimal(element, "support_coffee_price", "amount"),
            Currency = BuyMeACoffeeJsonParser.ReadString(element, "support_currency", "currency"),
            SupportNote = BuyMeACoffeeJsonParser.ReadString(element, "support_note", "note"),
            SupportCreatedOnUtc = BuyMeACoffeeJsonParser.ReadTimestampUtc(element, "support_created_on", "created_on"),
            IsRefunded = BuyMeACoffeeJsonParser.ReadBoolean(element, "is_refunded")
        };
}

/// <summary>
/// Represents a recurring membership record returned by <c>GET /api/v1/subscriptions</c>.
/// </summary>
public sealed record BuyMeACoffeeSubscription
{
    /// <summary>
    /// Gets the subscription identifier.
    /// </summary>
    public string? SubscriptionId { get; init; }

    /// <summary>
    /// Gets the subscriber display name.
    /// </summary>
    public string? PayerName { get; init; }

    /// <summary>
    /// Gets the membership tier title.
    /// </summary>
    public string? MembershipLevelName { get; init; }

    /// <summary>
    /// Gets the UTC start timestamp of the current billing period.
    /// </summary>
    public DateTimeOffset? CurrentPeriodStartUtc { get; init; }

    /// <summary>
    /// Gets the UTC end timestamp of the current billing period.
    /// </summary>
    public DateTimeOffset? CurrentPeriodEndUtc { get; init; }

    /// <summary>
    /// Gets the recurring coffee unit count.
    /// </summary>
    public int? SubscriptionCoffeeNum { get; init; }

    /// <summary>
    /// Gets the recurring coffee unit price.
    /// </summary>
    public decimal? SubscriptionCoffeePrice { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets a value indicating whether the subscription is cancelled.
    /// </summary>
    public bool? IsCancelled { get; init; }

    /// <summary>
    /// Gets a value indicating whether cancellation takes effect at period end.
    /// </summary>
    public bool? IsCancelledAtPeriodEnd { get; init; }

    /// <summary>
    /// Gets the optional subscriber message.
    /// </summary>
    public string? SubscriptionMessage { get; init; }

    /// <summary>
    /// Parses a <see cref="BuyMeACoffeeSubscription"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing the subscription entry.</param>
    /// <returns>The parsed record, or <see langword="null"/> when invalid.</returns>
    internal static BuyMeACoffeeSubscription? FromJsonElement(JsonElement element) => element.ValueKind != JsonValueKind.Object
        ? null
        : new()
        {
            SubscriptionId = BuyMeACoffeeJsonParser.ReadString(element, "subscription_id", "id"),
            PayerName = BuyMeACoffeeJsonParser.ReadString(element, "payer_name", "supporter_name"),
            MembershipLevelName = BuyMeACoffeeJsonParser.ReadString(element, "membership_level_name", "tier_name"),
            CurrentPeriodStartUtc = BuyMeACoffeeJsonParser.ReadTimestampUtc(element, "subscription_current_period_start"),
            CurrentPeriodEndUtc = BuyMeACoffeeJsonParser.ReadTimestampUtc(element, "subscription_current_period_end"),
            SubscriptionCoffeeNum = BuyMeACoffeeJsonParser.ReadInt32(element, "subscription_coffee_num"),
            SubscriptionCoffeePrice = BuyMeACoffeeJsonParser.ReadDecimal(element, "subscription_coffee_price", "amount"),
            Currency = BuyMeACoffeeJsonParser.ReadString(element, "subscription_currency", "currency"),
            IsCancelled = BuyMeACoffeeJsonParser.ReadBoolean(element, "subscription_is_cancelled"),
            IsCancelledAtPeriodEnd = BuyMeACoffeeJsonParser.ReadBoolean(element, "subscription_is_cancelled_at_period_end"),
            SubscriptionMessage = BuyMeACoffeeJsonParser.ReadString(element, "subscription_message", "message")
        };
}

/// <summary>
/// Represents an extra shop purchase or catalog item returned by <c>GET /api/v1/extras</c>.
/// </summary>
public sealed record BuyMeACoffeeExtra
{
    /// <summary>
    /// Gets the extra item or purchase identifier.
    /// </summary>
    public string? ExtraId { get; init; }

    /// <summary>
    /// Gets the extra item title.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the item price parsed from a string or number.
    /// </summary>
    public decimal? Price { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the buyer prompt question configured on the extra item.
    /// </summary>
    public string? PurchaseQuestion { get; init; }

    /// <summary>
    /// Gets the item description text.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the extra record was created.
    /// </summary>
    public DateTimeOffset? CreatedOnUtc { get; init; }

    /// <summary>
    /// Parses a <see cref="BuyMeACoffeeExtra"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object representing the extra entry.</param>
    /// <returns>The parsed record, or <see langword="null"/> when invalid.</returns>
    internal static BuyMeACoffeeExtra? FromJsonElement(JsonElement element) => element.ValueKind != JsonValueKind.Object
        ? null
        : new()
        {
            ExtraId = BuyMeACoffeeJsonParser.ReadString(element, "extra_id", "purchase_id", "id"),
            Title = BuyMeACoffeeJsonParser.ReadString(element, "extra_title", "title"),
            Price = BuyMeACoffeeJsonParser.ReadDecimal(element, "extra_price", "purchase_amount", "price", "amount"),
            Currency = BuyMeACoffeeJsonParser.ReadString(element, "extra_currency", "purchase_currency", "currency"),
            PurchaseQuestion = BuyMeACoffeeJsonParser.ReadString(element, "purchase_question"),
            Description = BuyMeACoffeeJsonParser.ReadString(element, "description"),
            CreatedOnUtc = BuyMeACoffeeJsonParser.ReadTimestampUtc(element, "created_on", "purchased_on")
        };
}

/// <summary>
/// Provides defensive JSON field extraction helpers for Buy Me a Coffee REST and webhook payloads.
/// </summary>
internal static class BuyMeACoffeeJsonParser
{
    /// <summary>
    /// Attempts to read the first matching property by exact or case-insensitive name.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the matching property value.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    internal static bool TryGetProperty(JsonElement element, ReadOnlySpan<string> propertyNames, out JsonElement value)
    {
        foreach (string name in propertyNames)
        {
            if (element.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Undefined)
            {
                return true;
            }
        }

        foreach (string name in propertyNames)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Reads a string property value from the first matching candidate name.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when absent or null.</returns>
    internal static string? ReadString(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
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
    /// Reads a decimal amount from a JSON number or numeric string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed decimal amount, or <see langword="null"/> when absent or invalid.</returns>
    internal static decimal? ReadDecimal(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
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
    /// Reads a 32-bit integer value from a JSON number or integer string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed integer, or <see langword="null"/> when absent or invalid.</returns>
    internal static int? ReadInt32(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int numeric)
            ? numeric
            : value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : null;

    /// <summary>
    /// Reads a boolean value from a JSON boolean, integer, or string representation.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when absent or invalid.</returns>
    internal static bool? ReadBoolean(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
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
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/> when absent or invalid.</returns>
    internal static DateTimeOffset? ReadTimestampUtc(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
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
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long stringUnix))
            {
                try
                {
                    return DateTimeOffset.FromUnixTimeSeconds(stringUnix);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return null;
                }
            }

            if (DateTimeOffset.TryParse(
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
    /// Reads an absolute HTTP or HTTPS <see cref="Uri"/> from the first matching candidate property.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed HTTP(S) URI, or <see langword="null"/> when absent, invalid, or non-HTTP(S).</returns>
    internal static Uri? ReadUri(JsonElement element, params string[] propertyNames)
    {
        string? raw = ReadString(element, propertyNames);
        return !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
    }

    /// <summary>
    /// Parses a Laravel-style paginated JSON document into a <see cref="BuyMeACoffeePagedResponse{T}"/>.
    /// </summary>
    /// <typeparam name="T">The item record type.</typeparam>
    /// <param name="root">The root JSON object element.</param>
    /// <param name="itemParser">Delegate parsing each element in the <c>data</c> array.</param>
    /// <returns>The parsed paginated response.</returns>
    internal static BuyMeACoffeePagedResponse<T> ParsePagedResponse<T>(
        JsonElement root,
        Func<JsonElement, T?> itemParser) where T : class
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new() { Data = [] };
        }

        List<T> items = [];
        if (TryGetProperty(root, ["data"], out JsonElement dataElement) && dataElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in dataElement.EnumerateArray())
            {
                T? parsed = itemParser(item);
                if (parsed is not null)
                {
                    items.Add(parsed);
                }
            }
        }

        return new()
        {
            Data = items,
            CurrentPage = ReadInt32(root, "current_page"),
            LastPage = ReadInt32(root, "last_page"),
            PerPage = ReadInt32(root, "per_page"),
            Total = ReadInt32(root, "total"),
            NextPageUrl = ReadUri(root, "next_page_url")
        };
    }
}
