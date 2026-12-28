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

namespace StreamActions.Integrations.Tips.Throne;

/// <summary>
/// Represents a verified and parsed Throne wishlist webhook event.
/// </summary>
public sealed record ThroneWebhookEvent
{
    /// <summary>
    /// Gets the external Throne event identifier (<c>event_id</c>).
    /// </summary>
    public string? EventId { get; init; }

    /// <summary>
    /// Gets the Throne webhook event type (<c>gift_purchased</c>, <c>contribution_purchased</c>, or <c>gift_crowdfunded</c>).
    /// </summary>
    public string? EventType { get; init; }

    /// <summary>
    /// Gets the normalized internal event type (<c>"core.stream.wishlist_gift"</c> or <c>"core.stream.wishlist_contribution"</c>).
    /// </summary>
    public string? NormalizedEventType { get; init; }

    /// <summary>
    /// Gets the buyer or gifter display name.
    /// </summary>
    public string? BuyerName { get; init; }

    /// <summary>
    /// Gets the optional message attached to the gift or contribution.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the item name, masked to <see cref="ThroneWebhookParser.SurpriseGiftMask"/> when <see cref="IsSurpriseGift"/> is <see langword="true"/>.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets the item thumbnail URI, forced to <see langword="null"/> when <see cref="IsSurpriseGift"/> is <see langword="true"/>.
    /// </summary>
    public Uri? ItemThumbnailUrl { get; init; }

    /// <summary>
    /// Gets a value indicating whether the purchase is marked as a surprise gift (<c>is_surprise_gift</c>).
    /// </summary>
    public bool? IsSurpriseGift { get; init; }

    /// <summary>
    /// Gets a value indicating whether the sender chose to remain anonymous (<c>is_anonymous</c>).
    /// </summary>
    public bool? IsAnonymous { get; init; }

    /// <summary>
    /// Gets the integer monetary amount in minor currency units (for example, cents).
    /// </summary>
    public long? AmountMinorUnits { get; init; }

    /// <summary>
    /// Gets the decimal monetary amount converted from <see cref="AmountMinorUnits"/> using ISO-4217 currency scaling.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the UTC timestamp associated with the event.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }
}

/// <summary>
/// Represents the verification and parsing outcome of a Throne webhook delivery.
/// </summary>
public sealed record ThroneWebhookParseResult
{
    /// <summary>
    /// Gets the outcome classification.
    /// </summary>
    public ThroneWebhookParseStatuses? Status { get; init; }

    /// <summary>
    /// Gets the parsed webhook event when <see cref="Status"/> is <see cref="ThroneWebhookParseStatuses.Success"/>.
    /// </summary>
    public ThroneWebhookEvent? Event { get; init; }

    /// <summary>
    /// Gets the diagnostic error description when verification or parsing failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether timestamp validation, Ed25519 verification, and payload parsing succeeded.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => this.Status == ThroneWebhookParseStatuses.Success && this.Event is not null;

    /// <summary>
    /// Enumerates possible Throne webhook parsing outcomes.
    /// </summary>
    public enum ThroneWebhookParseStatuses
    {
        /// <summary>
        /// The replay window check, Ed25519 signature verification, and JSON parsing succeeded.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The public key override, timestamp header, or Ed25519 signature was missing or invalid.
        /// </summary>
        InvalidSignature = 1,

        /// <summary>
        /// The <c>X-Signature-Timestamp</c> value fell outside the allowed replay window.
        /// </summary>
        ExpiredTimestamp = 2,

        /// <summary>
        /// The JSON payload was malformed or carried an unsupported event type.
        /// </summary>
        MalformedPayload = 3
    }
}

/// <summary>
/// Provides defensive JSON field extraction helpers for Throne webhook payloads.
/// </summary>
internal static class ThroneJsonParser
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
    /// Reads a 64-bit integer value from a JSON number or integer string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed 64-bit integer, or <see langword="null"/> when absent or invalid.</returns>
    internal static long? ReadInt64(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long longValue)
            ? longValue
            : value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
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
    /// Reads an absolute HTTP or HTTPS <see cref="Uri"/> from the first matching property.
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
}
