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

namespace StreamActions.Integrations.Tips.TipeeeStream;

/// <summary>
/// Represents the dynamic Socket.IO host and port returned by <c>GET /v2.0/site/socket</c>.
/// </summary>
public sealed record TipeeeStreamSocketEndpoint
{
    /// <summary>
    /// Gets the discovered socket server hostname or origin.
    /// </summary>
    [JsonPropertyName("host")]
    public string? Host { get; init; }

    /// <summary>
    /// Gets the discovered socket server port number.
    /// </summary>
    [JsonPropertyName("port")]
    public int? Port { get; init; }

    /// <summary>
    /// Converts this discovered endpoint into a WebSocket <see cref="Uri"/>.
    /// </summary>
    /// <param name="useTls">When <see langword="true"/>, builds a <c>wss://</c> URI unless <see cref="Host"/> already specifies a scheme.</param>
    /// <returns>The constructed WebSocket endpoint <see cref="Uri"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="Host"/> is blank or <see cref="Port"/> is missing or non-positive.</exception>
    public Uri ToWebSocketUri(bool useTls = true)
    {
        if (string.IsNullOrWhiteSpace(this.Host))
        {
            throw new InvalidOperationException("TipeeeStream socket discovery did not return a host.");
        }

        if (this.Port is not > 0)
        {
            throw new InvalidOperationException("TipeeeStream socket discovery did not return a valid port.");
        }

        string trimmedHost = this.Host.Trim();
        if (Uri.TryCreate(trimmedHost, UriKind.Absolute, out Uri? explicitUri))
        {
            string mappedScheme = explicitUri.Scheme.ToUpperInvariant() switch
            {
                "HTTPS" or "WSS" => "wss",
                "HTTP" or "WS" => "ws",
                _ => useTls ? "wss" : "ws"
            };

            UriBuilder builder = new(explicitUri)
            {
                Scheme = mappedScheme,
                Port = this.Port.Value
            };

            return builder.Uri;
        }

        string scheme = useTls ? "wss" : "ws";
        return new($"{scheme}://{trimmedHost}:{this.Port.Value.ToString(CultureInfo.InvariantCulture)}/");
    }
}

/// <summary>
/// Represents the JSON response envelope returned by <c>GET https://api.tipeeestream.com/v2.0/site/socket</c>.
/// </summary>
public sealed record TipeeeStreamSocketDiscoveryResponse
{
    /// <summary>
    /// Gets the API status code returned in the envelope.
    /// </summary>
    [JsonPropertyName("code")]
    public int? Code { get; init; }

    /// <summary>
    /// Gets the status message returned in the envelope.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// Gets the discovered socket endpoint details.
    /// </summary>
    [JsonPropertyName("datas")]
    public TipeeeStreamSocketEndpoint? Datas { get; init; }
}

/// <summary>
/// Represents a TipeeeStream event received via REST history or Socket.IO <c>new-event</c> notifications.
/// </summary>
public sealed record TipeeeStreamEvent
{
    /// <summary>
    /// Gets the unique event identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the event type (for example, <c>"donation"</c>).
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the provider event reference string.
    /// </summary>
    [JsonPropertyName("ref")]
    public string? Ref { get; init; }

    /// <summary>
    /// Gets the supporter username.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// Gets the numeric monetary amount parsed from either a JSON number or string.
    /// </summary>
    public decimal? Amount { get; init; }

    /// <summary>
    /// Gets the ISO-4217 currency code.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>
    /// Gets the pre-formatted display amount string, when supplied.
    /// </summary>
    public string? FormattedAmount { get; init; }

    /// <summary>
    /// Gets the optional supporter message attached to the event.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the event was created.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }

    /// <summary>
    /// Gets the raw JSON payload text representing this event.
    /// </summary>
    public string? RawPayloadJson { get; init; }

    /// <summary>
    /// Parses a <see cref="TipeeeStreamEvent"/> from either a wrapped <c>{ "event": { ... } }</c> socket frame or a direct REST event object.
    /// </summary>
    /// <param name="element">The JSON object element to parse.</param>
    /// <returns>The parsed <see cref="TipeeeStreamEvent"/>, or <see langword="null"/> when <paramref name="element"/> is not an object.</returns>
    internal static TipeeeStreamEvent? FromJsonElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement eventObject = TryGetObject(element, "event") ?? element;
        JsonElement parametersObject = TryGetObject(eventObject, "parameters") ?? eventObject;

        return new()
        {
            Id = ReadString(eventObject, "id") ?? ReadString(parametersObject, "id"),
            Type = ReadString(eventObject, "type") ?? ReadString(parametersObject, "type"),
            Ref = ReadString(eventObject, "ref") ?? ReadString(parametersObject, "ref"),
            Username = ReadString(parametersObject, "username", "name", "from") ?? ReadString(eventObject, "username", "name"),
            Amount = ReadDecimal(parametersObject, "amount") ?? ReadDecimal(eventObject, "amount"),
            Currency = ReadString(parametersObject, "currency") ?? ReadString(eventObject, "currency"),
            FormattedAmount = ReadString(eventObject, "formattedAmount", "formatted_amount")
                ?? ReadString(parametersObject, "formattedAmount", "formatted_amount"),
            Message = ReadString(parametersObject, "message", "formattedMessage")
                ?? ReadString(eventObject, "message", "formattedMessage"),
            CreatedAtUtc = ReadTimestampUtc(eventObject, "created_at", "createdAt")
                ?? ReadTimestampUtc(parametersObject, "created_at", "createdAt"),
            RawPayloadJson = eventObject.GetRawText()
        };
    }

    /// <summary>
    /// Attempts to read a nested JSON object property by name.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyName">The property name to locate.</param>
    /// <returns>The nested object element, or <see langword="null"/> if absent or not an object.</returns>
    private static JsonElement? TryGetObject(JsonElement element, string propertyName) =>
        TryGetProperty(element, [propertyName], out JsonElement value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    /// <summary>
    /// Locates the first matching JSON property using exact and case-insensitive comparisons.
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
    /// Reads a string value from the first matching property.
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
/// Represents the JSON response envelope returned by <c>GET https://api.tipeeestream.com/v1.0/events.json</c>.
/// </summary>
public sealed record TipeeeStreamEventsResponse
{
    /// <summary>
    /// Gets the response message returned by TipeeeStream.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// Gets the total matching event count reported by the API.
    /// </summary>
    [JsonPropertyName("total_count")]
    public int? TotalCount { get; init; }

    /// <summary>
    /// Gets the parsed event records returned in this page.
    /// </summary>
    [JsonPropertyName("events")]
    public IReadOnlyList<TipeeeStreamEvent>? Events { get; init; }
}

/// <summary>
/// Provides event data for <see cref="TipeeeStreamSocketClient.DonationReceived"/>.
/// </summary>
/// <param name="donation">The parsed TipeeeStream donation event.</param>
public sealed class TipeeeStreamEventArgs(TipeeeStreamEvent donation) : EventArgs
{
    /// <summary>
    /// Gets the parsed TipeeeStream donation event.
    /// </summary>
    public TipeeeStreamEvent Donation { get; } = donation;
}
