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

using StreamActions.Common;
using StreamActions.Common.Attributes;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace StreamActions.Integrations.Tips.TipeeeStream;

/// <summary>
/// HTTP client for TipeeeStream's two-step Socket.IO endpoint discovery (<c>/v2.0/site/socket</c>)
/// and REST event history fallback (<c>/v1.0/events.json</c>).
/// </summary>
[DocParser("TipeeeStream API", 288, "https://api.tipeeestream.com/api-doc/events", "tipeeestream/TipeeeStreamParser")]
public sealed class TipeeeStreamClient
{
    /// <summary>
    /// Gets the default TipeeeStream API base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://api.tipeeestream.com/");

    /// <summary>
    /// Default event types filter requested when querying REST history.
    /// </summary>
    private static readonly string[] _defaultEventTypes = ["donation"];

    /// <summary>
    /// Caller-owned HTTP client used for outgoing REST requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="TipeeeStreamClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outgoing requests.</param>
    /// <param name="apiBaseUri">Optional TipeeeStream API base URI. Defaults to <see cref="DefaultApiBaseUri"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public TipeeeStreamClient(HttpClient httpClient, Uri? apiBaseUri = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this.ApiBaseUri = EnsureTrailingSlash(apiBaseUri ?? DefaultApiBaseUri);
    }

    /// <summary>
    /// Gets the configured TipeeeStream API base URI.
    /// </summary>
    public Uri ApiBaseUri { get; }

    /// <summary>
    /// Discovers the dynamic Socket.IO host and port via <c>GET /v2.0/site/socket</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The validated <see cref="TipeeeStreamSocketEndpoint"/> containing host and port.</returns>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response lacks a valid host or port.</exception>
    public async Task<TipeeeStreamSocketEndpoint> DiscoverSocketEndpointAsync(CancellationToken cancellationToken = default)
    {
        Uri requestUri = new(this.ApiBaseUri, "v2.0/site/socket");
        using HttpResponseMessage response = await this._httpClient.GetAsync(requestUri, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        TipeeeStreamSocketDiscoveryResponse? envelope = await response.Content
            .ReadFromJsonAsync<TipeeeStreamSocketDiscoveryResponse>(cancellationToken)
            .ConfigureAwait(false);

        TipeeeStreamSocketEndpoint? endpoint = envelope?.Datas;
        return endpoint is null || string.IsNullOrWhiteSpace(endpoint.Host) || endpoint.Port is not > 0
            ? throw new InvalidOperationException("TipeeeStream socket discovery response did not include a valid host and port.")
            : endpoint;
    }

    /// <summary>
    /// Retrieves event history from <c>GET /v1.0/events.json</c> for REST backfill or fallback polling.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid query parameters,
    /// <c>401 Unauthorized</c> or <c>403 Forbidden</c> when the API key is invalid, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="apiKey">The TipeeeStream API key.</param>
    /// <param name="types">Optional event type filters (defaults to <c>["donation"]</c> when omitted or empty).</param>
    /// <param name="limit">Optional maximum number of events to return.</param>
    /// <param name="page">Optional one-based page index.</param>
    /// <param name="start">Optional inclusive start timestamp filter.</param>
    /// <param name="end">Optional inclusive end timestamp filter.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="TipeeeStreamEventsResponse"/> envelope.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="apiKey"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="limit"/> or <paramref name="page"/> is less than or equal to zero.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public async Task<TipeeeStreamEventsResponse> GetEventsAsync(
        string apiKey,
        IReadOnlyList<string>? types = null,
        int? limit = null,
        int? page = null,
        DateTimeOffset? start = null,
        DateTimeOffset? end = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        if (limit is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be a positive integer.");
        }

        if (page is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(page), page, "Page must be a positive integer.");
        }

        NameValueCollection queryParameters = new()
        {
            ["apiKey"] = apiKey.Trim()
        };

        bool addedType = false;
        if (types is not null && types.Count > 0)
        {
            foreach (string type in types)
            {
                if (!string.IsNullOrWhiteSpace(type))
                {
                    queryParameters.Add("type[]", type.Trim());
                    addedType = true;
                }
            }
        }

        if (!addedType)
        {
            foreach (string defaultType in _defaultEventTypes)
            {
                queryParameters.Add("type[]", defaultType);
            }
        }

        if (limit.HasValue)
        {
            queryParameters["limit"] = limit.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (page.HasValue)
        {
            queryParameters["page"] = page.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (start.HasValue)
        {
            queryParameters["start"] = start.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        }

        if (end.HasValue)
        {
            queryParameters["end"] = end.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        }

        Uri requestUri = Util.BuildUri(new Uri(this.ApiBaseUri, "v1.0/events.json"), queryParameters);
        using HttpResponseMessage response = await this._httpClient.GetAsync(requestUri, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        Stream contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        JsonDocument document;
        await using (contentStream.ConfigureAwait(false))
        {
            document = await JsonDocument.ParseAsync(contentStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new()
                {
                    Events = []
                };
            }

            string? message = root.TryGetProperty("message", out JsonElement messageElement) && messageElement.ValueKind == JsonValueKind.String
                ? messageElement.GetString()
                : null;
            int? totalCount = root.TryGetProperty("total_count", out JsonElement totalElement) && totalElement.ValueKind == JsonValueKind.Number && totalElement.TryGetInt32(out int parsedCount)
                ? parsedCount
                : null;

            List<TipeeeStreamEvent> events = [];
            if (root.TryGetProperty("events", out JsonElement eventsElement) && eventsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in eventsElement.EnumerateArray())
                {
                    TipeeeStreamEvent? parsed = TipeeeStreamEvent.FromJsonElement(item);
                    if (parsed is not null)
                    {
                        events.Add(parsed);
                    }
                }
            }

            return new()
            {
                Message = message,
                TotalCount = totalCount,
                Events = events
            };
        }
    }

    /// <summary>
    /// Ensures a base URI ends with a trailing slash so relative paths resolve properly.
    /// </summary>
    /// <param name="uri">The base URI to normalize.</param>
    /// <returns>A URI guaranteed to end with <c>'/'</c>.</returns>
    private static Uri EnsureTrailingSlash(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string text = uri.ToString();
        return text.EndsWith('/') ? uri : new Uri(text + "/");
    }
}
