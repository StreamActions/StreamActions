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

using StreamActions.Integrations.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Tips.Fourthwall;

/// <summary>
/// Represents a Fourthwall <c>{ "value", "currency" }</c> monetary object.
/// </summary>
public sealed record FourthwallMoney
{
    /// <summary>
    /// Gets the decimal monetary amount parsed from a JSON number or numeric string.
    /// </summary>
    [JsonPropertyName("value")]
    public decimal? Value { get; init; }

    /// <summary>
    /// Gets the normalized ISO-4217 currency code.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// Parses a <see cref="FourthwallMoney"/> object defensively from a JSON element.
    /// </summary>
    /// <param name="element">The JSON object expected to contain <c>value</c> and <c>currency</c>.</param>
    /// <returns>The parsed <see cref="FourthwallMoney"/>, or <see langword="null"/> when absent or invalid.</returns>
    internal static FourthwallMoney? FromJsonElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        decimal? value = FourthwallJsonParser.ReadDecimal(element, "value", "amount");
        string? currency = FourthwallJsonParser.ReadString(element, "currency", "currencyCode");
        return value.HasValue || !string.IsNullOrWhiteSpace(currency)
            ? new()
            {
                Value = value,
                Currency = CurrencyAmountHelper.NormalizeCurrencyCode(currency)
            }
            : null;
    }
}

/// <summary>
/// Represents parameters sent to the Fourthwall Platform App OAuth2 token endpoint.
/// </summary>
public sealed record FourthwallOAuthTokenRequest
{
    /// <summary>
    /// Gets the OAuth2 grant type (<c>"authorization_code"</c>, <c>"refresh_token"</c>, or <c>"client_credentials"</c>).
    /// </summary>
    [JsonPropertyName("grant_type")]
    public string? GrantType { get; init; }

    /// <summary>
    /// Gets the Platform App client identifier.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the Platform App client secret.
    /// </summary>
    [JsonPropertyName("client_secret")]
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Gets the authorization code when exchanging an authorization code.
    /// </summary>
    [JsonPropertyName("code")]
    public string? Code { get; init; }

    /// <summary>
    /// Gets the refresh token when refreshing an access token.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the redirect URI associated with an authorization code exchange.
    /// </summary>
    [JsonPropertyName("redirect_uri")]
    public Uri? RedirectUri { get; init; }
}

/// <summary>
/// Represents the JSON response returned by <c>POST /open-api/v1.0/platform/token</c>.
/// </summary>
public sealed record FourthwallOAuthTokenResponse
{
    /// <summary>
    /// Gets the issued bearer access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the refresh token, when issued.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// Gets the issued token type (typically <c>"Bearer"</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

    /// <summary>
    /// Gets the access token lifetime in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public long? ExpiresInSeconds { get; init; }

    /// <summary>
    /// Gets the access token lifetime parsed as a <see cref="TimeSpan"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? ExpiresIn => this.ExpiresInSeconds.HasValue
        ? TimeSpan.FromSeconds(this.ExpiresInSeconds.Value)
        : null;

    /// <summary>
    /// Gets the granted space-delimited scope string.
    /// </summary>
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }
}

/// <summary>
/// Represents the payload sent to <c>POST /open-api/v1.0/webhooks</c> to register a Fourthwall webhook subscription.
/// </summary>
public sealed record FourthwallWebhookRegistrationRequest
{
    /// <summary>
    /// Gets the HTTPS webhook receiver destination URI.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the list of subscribed Fourthwall webhook event types (for example, <c>ORDER_PLACED</c> or <c>DONATION</c>).
    /// </summary>
    [JsonPropertyName("allowedTypes")]
    public IReadOnlyList<string>? AllowedTypes { get; init; }
}

/// <summary>
/// Represents the webhook subscription returned by <c>POST /open-api/v1.0/webhooks</c>.
/// </summary>
/// <remarks>
/// <para>
/// Fourthwall does not return the HMAC signing secret in the registration API response; copy the signing secret
/// from the Fourthwall dashboard into workspace secret storage before enabling signature verification.
/// </para>
/// </remarks>
public sealed record FourthwallWebhookRegistrationResponse
{
    /// <summary>
    /// Gets the webhook subscription identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the registered destination URL.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the subscribed webhook event types.
    /// </summary>
    [JsonPropertyName("allowedTypes")]
    public IReadOnlyList<string>? AllowedTypes { get; init; }
}

/// <summary>
/// Represents a parsed Fourthwall webhook delivery payload.
/// </summary>
public sealed record FourthwallWebhookEvent
{
    /// <summary>
    /// Gets the unique Fourthwall webhook event identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the Fourthwall event type (such as <c>ORDER_PLACED</c>, <c>DONATION</c>, or <c>SUBSCRIPTION_PURCHASED</c>).
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Gets the normalized internal event type (<c>"tip"</c>, <c>"membership"</c>, or <c>"core.stream.merch_order"</c>).
    /// </summary>
    public string? NormalizedEventType { get; init; }

    /// <summary>
    /// Gets the webhook schema version string.
    /// </summary>
    public string? ApiVersion { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when Fourthwall created the event.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }

    /// <summary>
    /// Gets a value indicating whether the webhook represents a test-mode delivery.
    /// </summary>
    public bool? TestMode { get; init; }

    /// <summary>
    /// Gets the Fourthwall shop identifier, if present.
    /// </summary>
    public string? ShopId { get; init; }

    /// <summary>
    /// Gets the order, donation, or subscription entity identifier from <c>data</c>.
    /// </summary>
    public string? EntityId { get; init; }

    /// <summary>
    /// Gets the supporter, buyer, or subscriber display name.
    /// </summary>
    public string? SupporterName { get; init; }

    /// <summary>
    /// Gets the monetary amount parsed from <c>{ "value", "currency" }</c>.
    /// </summary>
    public FourthwallMoney? Amount { get; init; }

    /// <summary>
    /// Gets the supporter message or order note, when present.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the purchased item or offer name summary for commerce events.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets the membership tier name for subscription events.
    /// </summary>
    public string? TierName { get; init; }

    /// <summary>
    /// Gets the order or subscription status string, when present.
    /// </summary>
    public string? Status { get; init; }
}

/// <summary>
/// Represents the verification and parsing outcome of a Fourthwall webhook delivery.
/// </summary>
public sealed record FourthwallWebhookParseResult
{
    /// <summary>
    /// Gets the outcome classification.
    /// </summary>
    public FourthwallWebhookParseStatuses? Status { get; init; }

    /// <summary>
    /// Gets the parsed webhook event when <see cref="Status"/> is <see cref="FourthwallWebhookParseStatuses.Success"/>.
    /// </summary>
    public FourthwallWebhookEvent? Event { get; init; }

    /// <summary>
    /// Gets the diagnostic error description when verification or parsing failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Gets a value indicating whether signature verification and parsing succeeded.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => this.Status == FourthwallWebhookParseStatuses.Success && this.Event is not null;

    /// <summary>
    /// Enumerates possible Fourthwall webhook parsing outcomes.
    /// </summary>
    public enum FourthwallWebhookParseStatuses
    {
        /// <summary>
        /// The Base64 HMAC-SHA256 signature matched and the webhook JSON parsed cleanly.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The signature header was missing or did not match.
        /// </summary>
        InvalidSignature = 1,

        /// <summary>
        /// The webhook body was malformed or carried an unsupported event type.
        /// </summary>
        MalformedPayload = 2
    }
}

/// <summary>
/// Provides defensive JSON extraction helpers for Fourthwall API and webhook documents.
/// </summary>
internal static class FourthwallJsonParser
{
    /// <summary>
    /// Attempts to read a JSON property by exact or case-insensitive name.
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
    /// <returns>The parsed decimal value, or <see langword="null"/> when absent or invalid.</returns>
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
    /// Reads a boolean property value.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when absent or invalid.</returns>
    internal static bool? ReadBoolean(JsonElement element, params string[] propertyNames) =>
        !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out bool parsed) => parsed,
                global::System.Text.Json.JsonValueKind.Undefined => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Object => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Array => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Number => throw new global::System.NotImplementedException(),
                global::System.Text.Json.JsonValueKind.Null => throw new global::System.NotImplementedException(),
                _ => null
            };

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
    /// Reads a nested string property given a sequence of object property segments.
    /// </summary>
    /// <param name="root">The starting JSON object.</param>
    /// <param name="path">Ordered nested property names.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when any segment is missing.</returns>
    internal static string? ReadNestedString(JsonElement root, params string[] path)
    {
        JsonElement current = root;
        for (int i = 0; i < path.Length - 1; i++)
        {
            if (current.ValueKind != JsonValueKind.Object || !TryGetProperty(current, [path[i]], out current))
            {
                return null;
            }
        }

        return current.ValueKind == JsonValueKind.Object && path.Length > 0
            ? ReadString(current, path[^1])
            : null;
    }

    /// <summary>
    /// Reads a nested <see cref="FourthwallMoney"/> object given a sequence of object property segments.
    /// </summary>
    /// <param name="root">The starting JSON object.</param>
    /// <param name="path">Ordered nested property names targeting the money object.</param>
    /// <returns>The parsed <see cref="FourthwallMoney"/>, or <see langword="null"/> when missing.</returns>
    internal static FourthwallMoney? ReadNestedMoney(JsonElement root, params string[] path)
    {
        JsonElement current = root;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !TryGetProperty(current, [segment], out current))
            {
                return null;
            }
        }

        return FourthwallMoney.FromJsonElement(current);
    }
}
