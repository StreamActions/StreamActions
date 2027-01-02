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

using StreamActions.Common.Json.Serialization;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Tips.StreamElements;

/// <summary>
/// Defines the authentication token types supported by StreamElements Astro WebSocket subscriptions.
/// </summary>
[JsonConverter(typeof(JsonCustomEnumConverter<StreamElementsTokenType>))]
public enum StreamElementsTokenType
{
    /// <summary>
    /// JSON Web Token (<c>"jwt"</c>).
    /// </summary>
    [JsonCustomEnum("jwt")]
    Jwt = 0,

    /// <summary>
    /// API key token (<c>"apikey"</c>).
    /// </summary>
    [JsonCustomEnum("apikey")]
    ApiKey = 1,

    /// <summary>
    /// OAuth2 bearer access token (<c>"oauth2"</c>).
    /// </summary>
    [JsonCustomEnum("oauth2")]
    OAuth2 = 2
}

/// <summary>
/// Represents the payload of a StreamElements Astro <c>welcome</c> frame.
/// </summary>
public sealed record StreamElementsAstroWelcomeData
{
    /// <summary>
    /// Gets the server-assigned WebSocket connection identifier.
    /// </summary>
    [JsonPropertyName("connection_id")]
    public string? ConnectionId { get; init; }

    /// <summary>
    /// Gets the reconnect token used to resume the session on subsequent connections.
    /// </summary>
    [JsonPropertyName("reconnect_token")]
    public string? ReconnectToken { get; init; }
}

/// <summary>
/// Represents the payload of a StreamElements Astro <c>subscribe</c> command frame.
/// </summary>
public sealed record StreamElementsAstroSubscribeData
{
    /// <summary>
    /// Gets the subscription topic (for example, <c>"channel.activities"</c>).
    /// </summary>
    [JsonPropertyName("topic")]
    public string? Topic { get; init; }

    /// <summary>
    /// Gets the authentication token authorizing the subscription.
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    /// <summary>
    /// Gets the token type (<c>jwt</c>, <c>apikey</c>, or <c>oauth2</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public StreamElementsTokenType? TokenType { get; init; }

    /// <summary>
    /// Gets the optional room or channel identifier when required by the topic.
    /// </summary>
    [JsonPropertyName("room")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Room { get; init; }
}

/// <summary>
/// Represents an outbound or inbound StreamElements Astro WebSocket JSON envelope.
/// </summary>
public sealed record StreamElementsAstroFrame
{
    /// <summary>
    /// Gets the frame identifier, if supplied.
    /// </summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the Astro frame type (<c>"welcome"</c>, <c>"subscribe"</c>, <c>"response"</c>, or <c>"message"</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the correlation nonce echoed between <c>subscribe</c> and <c>response</c> frames.
    /// </summary>
    [JsonPropertyName("nonce")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Nonce { get; init; }

    /// <summary>
    /// Gets the optional Astro topic name on <c>message</c> frames.
    /// </summary>
    [JsonPropertyName("topic")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Topic { get; init; }

    /// <summary>
    /// Gets the optional error string when a <c>response</c> frame indicates failure.
    /// </summary>
    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; init; }

    /// <summary>
    /// Gets the frame-specific JSON data element.
    /// </summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Data { get; init; }
}

/// <summary>
/// Represents a parsed StreamElements activity event received over the Astro <c>channel.activities</c> topic.
/// </summary>
public sealed record StreamElementsActivity
{
    /// <summary>
    /// Gets the external activity identifier.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the activity occurred.
    /// </summary>
    public DateTimeOffset? TimestampUtc { get; init; }

    /// <summary>
    /// Gets the Astro topic name that carried the activity.
    /// </summary>
    public string? Topic { get; init; }

    /// <summary>
    /// Gets the originating provider reported by StreamElements (for example, <c>"streamelements"</c>, <c>"twitch"</c>, or <c>"youtube"</c>).
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// Gets the StreamElements channel identifier.
    /// </summary>
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets the activity type (for example, <c>"tip"</c>, <c>"merch"</c>, or <c>"charityCampaignDonation"</c>).
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Gets the actor username.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// Gets the actor display name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Gets the monetary amount parsed from either a JSON number or string.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the optional supporter message attached to the activity.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the purchased merchandise item name, when present.
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets the charity or campaign display name for charity donations, when present.
    /// </summary>
    public string? CharityName { get; init; }

    /// <summary>
    /// Gets a value indicating whether the activity is a synthetic mock or test event.
    /// </summary>
    public bool? IsTest { get; init; }

    /// <summary>
    /// Gets the raw JSON payload string for the activity envelope.
    /// </summary>
    public string? RawPayloadJson { get; init; }

    /// <summary>
    /// Parses a <see cref="StreamElementsActivity"/> from an Astro <c>message</c> frame payload.
    /// </summary>
    /// <param name="topic">The Astro topic reported on the outer frame.</param>
    /// <param name="dataElement">The <c>data</c> JSON object carrying the activity details.</param>
    /// <returns>The parsed <see cref="StreamElementsActivity"/>, or <see langword="null"/> when <paramref name="dataElement"/> is not an object.</returns>
    internal static StreamElementsActivity? FromJsonElement(string? topic, JsonElement dataElement)
    {
        if (dataElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement nestedData = TryGetObject(dataElement, "data") ?? dataElement;
        string? itemName = ReadString(nestedData, "itemName", "item") ?? ReadFirstItemName(nestedData);
        string? charityName = ReadString(nestedData, "charityName", "campaignName", "charity", "fundraiser")
            ?? ReadString(dataElement, "charityName", "campaignName");

        return new()
        {
            Id = ReadString(dataElement, "_id", "id") ?? ReadString(nestedData, "_id", "id"),
            TimestampUtc = ReadTimestampUtc(dataElement, "createdAt", "timestamp", "created_at")
                ?? ReadTimestampUtc(nestedData, "createdAt", "timestamp", "created_at"),
            Topic = topic ?? ReadString(dataElement, "topic"),
            Provider = ReadString(dataElement, "provider") ?? ReadString(nestedData, "provider"),
            ChannelId = ReadString(dataElement, "channel", "channelId", "channel_id"),
            Type = ReadString(dataElement, "type") ?? ReadString(nestedData, "type"),
            Username = ReadString(nestedData, "username", "name"),
            DisplayName = ReadString(nestedData, "displayName", "display_name", "username", "name"),
            Amount = ReadDecimal(nestedData, "amount") ?? ReadDecimal(dataElement, "amount"),
            Currency = ReadString(nestedData, "currency") ?? ReadString(dataElement, "currency"),
            Message = ReadString(nestedData, "message") ?? ReadString(dataElement, "message"),
            ItemName = itemName,
            CharityName = charityName,
            IsTest = ReadBoolean(dataElement, "isMock", "isTest", "is_test")
                ?? ReadBoolean(nestedData, "isMock", "isTest", "is_test"),
            RawPayloadJson = dataElement.GetRawText()
        };
    }

    /// <summary>
    /// Attempts to read a nested JSON object property by name.
    /// </summary>
    /// <param name="element">The parent object.</param>
    /// <param name="propertyName">The property name.</param>
    /// <returns>The nested object element, or <see langword="null"/> if absent or not an object.</returns>
    private static JsonElement? TryGetObject(JsonElement element, string propertyName) =>
        TryGetProperty(element, [propertyName], out JsonElement value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    /// <summary>
    /// Extracts the first item name from an <c>items</c> array on merchandise orders.
    /// </summary>
    /// <param name="element">The activity <c>data</c> object.</param>
    /// <returns>The first item name, or <see langword="null"/> when unavailable.</returns>
    private static string? ReadFirstItemName(JsonElement element)
    {
        if (!TryGetProperty(element, ["items"], out JsonElement items) || items.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement item in items.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                string? name = ReadString(item, "name", "title", "itemName");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
            else if (item.ValueKind == JsonValueKind.String)
            {
                string? name = item.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Looks up the first matching property using exact and case-insensitive checks.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the matching property value.</param>
    /// <returns><see langword="true"/> when found; otherwise <see langword="false"/>.</returns>
    private static bool TryGetProperty(JsonElement element, ReadOnlySpan<string> propertyNames, out JsonElement value)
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
    /// Reads a string property value from a JSON object.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The extracted string value, or <see langword="null"/> when absent.</returns>
    private static string? ReadString(JsonElement element, params string[] propertyNames) => !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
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
    /// Reads a decimal amount from either a JSON number or string.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed decimal amount, or <see langword="null"/> when absent or invalid.</returns>
    private static decimal? ReadDecimal(JsonElement element, params string[] propertyNames)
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
    /// Reads a boolean flag from a JSON boolean, integer, or string property.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed boolean, or <see langword="null"/> when absent or invalid.</returns>
    private static bool? ReadBoolean(JsonElement element, params string[] propertyNames) => !TryGetProperty(element, propertyNames, out JsonElement value) || value.ValueKind == JsonValueKind.Null
            ? null
            : value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when value.TryGetInt32(out int intVal) => intVal != 0,
                JsonValueKind.String when bool.TryParse(value.GetString(), out bool parsed) => parsed,
                JsonValueKind.Undefined => throw new NotImplementedException(),
                JsonValueKind.Object => throw new NotImplementedException(),
                JsonValueKind.Array => throw new NotImplementedException(),
                JsonValueKind.Null => throw new NotImplementedException(),
                _ => null
            };

    /// <summary>
    /// Reads a UTC timestamp from an ISO-8601 string or Unix epoch seconds number.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/> when absent or invalid.</returns>
    private static DateTimeOffset? ReadTimestampUtc(JsonElement element, params string[] propertyNames)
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
}

/// <summary>
/// Provides event data for <see cref="StreamElementsAstroClient.WelcomeReceived"/>.
/// </summary>
/// <param name="connectionId">The server-assigned connection identifier, if provided.</param>
/// <param name="reconnectToken">The session reconnect token, if provided.</param>
public sealed class StreamElementsWelcomeEventArgs(string? connectionId, string? reconnectToken) : EventArgs
{
    /// <summary>
    /// Gets the server-assigned connection identifier, if provided.
    /// </summary>
    public string? ConnectionId { get; } = connectionId;

    /// <summary>
    /// Gets the session reconnect token, if provided.
    /// </summary>
    public string? ReconnectToken { get; } = reconnectToken;
}

/// <summary>
/// Provides event data for <see cref="StreamElementsAstroClient.SubscribeResponseReceived"/>.
/// </summary>
/// <param name="nonce">The echoed correlation nonce, if provided.</param>
/// <param name="succeeded">Whether the subscription succeeded without error.</param>
/// <param name="error">Optional server error message.</param>
/// <param name="rawPayloadJson">Optional raw JSON string for the response <c>data</c> object.</param>
public sealed class StreamElementsSubscribeResponseEventArgs(
    string? nonce,
    bool succeeded,
    string? error,
    string? rawPayloadJson) : EventArgs
{
    /// <summary>
    /// Gets the echoed correlation nonce, if provided.
    /// </summary>
    public string? Nonce { get; } = nonce;

    /// <summary>
    /// Gets a value indicating whether the subscription succeeded without error.
    /// </summary>
    public bool Succeeded { get; } = succeeded;

    /// <summary>
    /// Gets the server error message when <see cref="Succeeded"/> is <see langword="false"/>.
    /// </summary>
    public string? Error { get; } = error;

    /// <summary>
    /// Gets the raw JSON string for the response <c>data</c> object.
    /// </summary>
    public string? RawPayloadJson { get; } = rawPayloadJson;
}

/// <summary>
/// Provides event data for <see cref="StreamElementsAstroClient.ActivityReceived"/>.
/// </summary>
/// <param name="activity">The parsed StreamElements activity event.</param>
public sealed class StreamElementsActivityEventArgs(StreamElementsActivity activity) : EventArgs
{
    /// <summary>
    /// Gets the parsed StreamElements activity event.
    /// </summary>
    public StreamElementsActivity Activity { get; } = activity;
}

/// <summary>
/// Provides event data for <see cref="StreamElementsAstroClient.Closed"/>.
/// </summary>
/// <param name="closeStatus">The WebSocket close status, if available.</param>
/// <param name="closeDescription">The close reason description, if available.</param>
public sealed class StreamElementsClosedEventArgs(WebSocketCloseStatus? closeStatus, string? closeDescription) : EventArgs
{
    /// <summary>
    /// Gets the WebSocket close status, if available.
    /// </summary>
    public WebSocketCloseStatus? CloseStatus { get; } = closeStatus;

    /// <summary>
    /// Gets the close reason description, if available.
    /// </summary>
    public string? CloseDescription { get; } = closeDescription;
}
