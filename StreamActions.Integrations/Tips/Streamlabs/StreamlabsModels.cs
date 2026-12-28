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

namespace StreamActions.Integrations.Tips.Streamlabs;

/// <summary>
/// Defines canonical OAuth2 scopes used by the Streamlabs API client.
/// </summary>
public static class StreamlabsScopes
{
    /// <summary>
    /// Grants read access to donation history records.
    /// </summary>
    public const string DonationsRead = "donations.read";

    /// <summary>
    /// Grants access to retrieve the Socket.IO connection token.
    /// </summary>
    public const string SocketToken = "socket.token";
}

/// <summary>
/// Represents parameters required to build a Streamlabs OAuth2 authorization URL.
/// </summary>
public sealed record StreamlabsOAuthAuthorizeRequest
{
    /// <summary>
    /// Gets the registered Streamlabs OAuth2 client identifier.
    /// </summary>
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the redirect URI configured for the Streamlabs OAuth2 application.
    /// </summary>
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets the requested OAuth2 scopes.
    /// </summary>
    public IReadOnlyList<string>? Scopes { get; init; }

    /// <summary>
    /// Gets an optional opaque CSRF protection state value.
    /// </summary>
    public string? State { get; init; }

    /// <summary>
    /// Gets the optional OAuth2 response type (defaults to <c>"code"</c> when omitted).
    /// </summary>
    public string? ResponseType { get; init; }
}

/// <summary>
/// Represents parameters sent to the Streamlabs OAuth2 token endpoint.
/// </summary>
public sealed record StreamlabsOAuthTokenRequest
{
    /// <summary>
    /// Gets the OAuth2 grant type (<c>"authorization_code"</c> or <c>"refresh_token"</c>).
    /// </summary>
    [JsonPropertyName("grant_type")]
    public string? GrantType { get; init; }

    /// <summary>
    /// Gets the registered Streamlabs OAuth2 client identifier.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Gets the registered Streamlabs OAuth2 client secret.
    /// </summary>
    [JsonPropertyName("client_secret")]
    public string? ClientSecret { get; init; }

    /// <summary>
    /// Gets the redirect URI associated with the authorization request.
    /// </summary>
    [JsonPropertyName("redirect_uri")]
    public Uri? RedirectUri { get; init; }

    /// <summary>
    /// Gets the authorization code when <see cref="GrantType"/> is <c>"authorization_code"</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only present for authorization code exchanges.
    /// </para>
    /// </remarks>
    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; }

    /// <summary>
    /// Gets the refresh token when <see cref="GrantType"/> is <c>"refresh_token"</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only present for refresh token exchanges.
    /// </para>
    /// </remarks>
    [JsonPropertyName("refresh_token")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RefreshToken { get; init; }
}

/// <summary>
/// Represents the JSON response returned by the Streamlabs OAuth2 token endpoint.
/// </summary>
public sealed record StreamlabsOAuthTokenResponse
{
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
    /// Gets the bearer access token.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// Gets the refresh token used to obtain subsequent access tokens.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }
}

/// <summary>
/// Represents the JSON response returned by <c>GET /api/v2.0/socket/token</c> or <c>GET /api/v1.0/socket/token</c>.
/// </summary>
public sealed record StreamlabsSocketTokenResponse
{
    /// <summary>
    /// Gets the Socket.IO connection token.
    /// </summary>
    [JsonPropertyName("socket_token")]
    public string? SocketToken { get; init; }
}

/// <summary>
/// Represents a Streamlabs tip or donation received from REST history or the realtime socket.
/// </summary>
public sealed record StreamlabsDonation
{
    /// <summary>
    /// Gets the external donation identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the donor display name resolved from <c>name</c> or <c>from</c>.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the numeric donation amount parsed from either a JSON string or number.
    /// </summary>
    [JsonPropertyName("amount")]
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the pre-formatted donation amount resolved from <c>formatted_amount</c> or <c>formattedAmount</c>.
    /// </summary>
    [JsonPropertyName("formatted_amount")]
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the optional supporter message attached to the donation.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// Gets a value indicating whether the donation is a synthetic test event.
    /// </summary>
    [JsonPropertyName("isTest")]
    public bool? IsTest { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the donation was created.
    /// </summary>
    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAtUtc { get; init; }

    /// <summary>
    /// Parses a <see cref="StreamlabsDonation"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object element representing the donation.</param>
    /// <returns>The parsed <see cref="StreamlabsDonation"/>, or <see langword="null"/> when <paramref name="element"/> is not an object.</returns>
    internal static StreamlabsDonation? FromJsonElement(JsonElement element) => element.ValueKind != JsonValueKind.Object
            ? null
            : new()
            {
                Id = StreamlabsJsonParser.ReadString(element, "id", "donation_id"),
                Name = StreamlabsJsonParser.ReadString(element, "name", "from"),
                Amount = StreamlabsJsonParser.ReadDecimal(element, "amount"),
                FormattedAmount = StreamlabsJsonParser.ReadString(element, "formatted_amount", "formattedAmount"),
                Currency = StreamlabsJsonParser.ReadString(element, "currency"),
                Message = StreamlabsJsonParser.ReadString(element, "message"),
                IsTest = StreamlabsJsonParser.ReadBoolean(element, "isTest", "is_test"),
                CreatedAtUtc = StreamlabsJsonParser.ReadTimestampUtc(element, "created_at", "createdAt")
            };
}

/// <summary>
/// Represents a Streamlabs Charity donation event received on the realtime socket.
/// </summary>
public sealed record StreamlabsCharityDonation
{
    /// <summary>
    /// Gets the Streamlabs Charity donation identifier (<c>charity_donation_id</c>).
    /// </summary>
    [JsonPropertyName("charity_donation_id")]
    public string? CharityDonationId { get; init; }

    /// <summary>
    /// Gets the event or record identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the donor display name.
    /// </summary>
    [JsonPropertyName("from")]
    public string? From { get; init; }

    /// <summary>
    /// Gets the charity or campaign recipient display name.
    /// </summary>
    [JsonPropertyName("to_name")]
    public string? ToName { get; init; }

    /// <summary>
    /// Gets the numeric donation amount parsed from either a JSON string or number.
    /// </summary>
    [JsonPropertyName("amount")]
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the pre-formatted donation amount string.
    /// </summary>
    [JsonPropertyName("formatted_amount")]
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the optional supporter message attached to the charity donation.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// Gets the fundraising campaign identifier.
    /// </summary>
    [JsonPropertyName("campaign_id")]
    public string? CampaignId { get; init; }

    /// <summary>
    /// Gets the optional donor user identifier.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    /// <summary>
    /// Gets the optional campaign member identifier.
    /// </summary>
    [JsonPropertyName("member_id")]
    public string? MemberId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the charity donation is a synthetic test event.
    /// </summary>
    [JsonPropertyName("isTest")]
    public bool? IsTest { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the charity donation was created.
    /// </summary>
    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAtUtc { get; init; }

    /// <summary>
    /// Parses a <see cref="StreamlabsCharityDonation"/> defensively from a JSON object element.
    /// </summary>
    /// <param name="element">The JSON object element representing the charity donation.</param>
    /// <returns>The parsed <see cref="StreamlabsCharityDonation"/>, or <see langword="null"/> when <paramref name="element"/> is not an object.</returns>
    internal static StreamlabsCharityDonation? FromJsonElement(JsonElement element) => element.ValueKind != JsonValueKind.Object
            ? null
            : new()
            {
                CharityDonationId = StreamlabsJsonParser.ReadString(element, "charity_donation_id", "charityDonationId"),
                Id = StreamlabsJsonParser.ReadString(element, "id"),
                From = StreamlabsJsonParser.ReadString(element, "from", "name"),
                ToName = StreamlabsJsonParser.ReadString(element, "to_name", "toName"),
                Amount = StreamlabsJsonParser.ReadDecimal(element, "amount"),
                FormattedAmount = StreamlabsJsonParser.ReadString(element, "formatted_amount", "formattedAmount"),
                Currency = StreamlabsJsonParser.ReadString(element, "currency"),
                Message = StreamlabsJsonParser.ReadString(element, "message"),
                CampaignId = StreamlabsJsonParser.ReadString(element, "campaign_id", "campaignId"),
                UserId = StreamlabsJsonParser.ReadString(element, "user_id", "userId"),
                MemberId = StreamlabsJsonParser.ReadString(element, "member_id", "memberId"),
                IsTest = StreamlabsJsonParser.ReadBoolean(element, "isTest", "is_test"),
                CreatedAtUtc = StreamlabsJsonParser.ReadTimestampUtc(element, "created_at", "createdAt")
            };
}

/// <summary>
/// Represents a relayed non-tip, non-Streamlabs-Charity event emitted by the Streamlabs Socket.IO stream.
/// </summary>
public sealed record StreamlabsRelayedEvent
{
    /// <summary>
    /// Gets the event source platform discriminator (<c>for</c>), for example <c>"twitch_account"</c> or <c>"youtube_account"</c>.
    /// </summary>
    public string? For { get; init; }

    /// <summary>
    /// Gets the event type discriminator (<c>type</c>), for example <c>"subscription"</c>, <c>"bits"</c>, or <c>"superchat"</c>.
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Gets the raw JSON representation of the <c>message</c> field carried inside the socket event envelope.
    /// </summary>
    public string? RawMessageJson { get; init; }
}

/// <summary>
/// Provides event data for <see cref="StreamlabsSocketClient.DonationReceived"/>.
/// </summary>
/// <param name="donation">The parsed Streamlabs donation.</param>
public sealed class StreamlabsDonationEventArgs(StreamlabsDonation donation) : EventArgs
{
    /// <summary>
    /// Gets the parsed Streamlabs donation.
    /// </summary>
    public StreamlabsDonation Donation { get; } = donation;
}

/// <summary>
/// Provides event data for <see cref="StreamlabsSocketClient.CharityDonationReceived"/>.
/// </summary>
/// <param name="charityDonation">The parsed Streamlabs Charity donation.</param>
public sealed class StreamlabsCharityDonationEventArgs(StreamlabsCharityDonation charityDonation) : EventArgs
{
    /// <summary>
    /// Gets the parsed Streamlabs Charity donation.
    /// </summary>
    public StreamlabsCharityDonation CharityDonation { get; } = charityDonation;
}

/// <summary>
/// Provides event data for <see cref="StreamlabsSocketClient.RelayedEventReceived"/>.
/// </summary>
/// <param name="relayedEvent">The relayed Streamlabs socket event.</param>
public sealed class StreamlabsRelayedEventArgs(StreamlabsRelayedEvent relayedEvent) : EventArgs
{
    /// <summary>
    /// Gets the relayed Streamlabs socket event.
    /// </summary>
    public StreamlabsRelayedEvent RelayedEvent { get; } = relayedEvent;
}

/// <summary>
/// Provides defensive JSON field extraction helpers for Streamlabs REST and Socket.IO payloads.
/// </summary>
internal static class StreamlabsJsonParser
{
    /// <summary>
    /// Attempts to locate the first matching JSON property using exact and case-insensitive comparisons.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the matching property value.</param>
    /// <returns><see langword="true"/> when a matching non-undefined property is found; otherwise <see langword="false"/>.</returns>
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
    /// Reads a string value from the first matching property, converting numeric values using invariant formatting.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when missing or null.</returns>
    internal static string? ReadString(JsonElement element, params string[] propertyNames) => !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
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
    /// Reads a decimal amount from either a JSON number or a numeric string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed <see cref="decimal"/> amount, or <see langword="null"/> when absent or invalid.</returns>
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
    /// Reads a boolean flag from a JSON boolean, integer (<c>0</c>/<c>1</c>), or string representation.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed <see cref="bool"/> value, or <see langword="null"/> when absent or invalid.</returns>
    internal static bool? ReadBoolean(JsonElement element, params string[] propertyNames) => !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when value.TryGetInt32(out int intVal) => intVal != 0,
                JsonValueKind.String => ParseBoolString(value.GetString()),
                JsonValueKind.Undefined => throw new NotImplementedException(),
                JsonValueKind.Object => throw new NotImplementedException(),
                JsonValueKind.Array => throw new NotImplementedException(),
                JsonValueKind.Null => throw new NotImplementedException(),
                _ => null
            };

    /// <summary>
    /// Reads a UTC timestamp from an ISO-8601 string, UTC date-time string, or Unix epoch seconds number.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed UTC <see cref="DateTimeOffset"/>, or <see langword="null"/> when absent or invalid.</returns>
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
    /// Parses a string representation of a boolean flag.
    /// </summary>
    /// <param name="raw">The raw string value.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when unrecognized.</returns>
    private static bool? ParseBoolString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        return bool.TryParse(trimmed, out bool parsed)
            ? parsed
            : string.Equals(trimmed, "1", StringComparison.Ordinal)
            ? true
            : string.Equals(trimmed, "0", StringComparison.Ordinal)
            ? false
            : null;
    }
}
