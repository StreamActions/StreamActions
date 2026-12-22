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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Resolves global and channel emotes from the FrankerFaceZ API exclusively via <see cref="ISafeExternalHttpClient"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="FrankerFaceZEmoteProvider"/> class.
/// </para>
/// </remarks>
/// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
/// <param name="options">Optional endpoint configuration overriding the base URI.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class FrankerFaceZEmoteProvider(
    ISafeExternalHttpClient httpClient,
    IOptions<EmoteProviderEndpointOptions>? options = null,
    ILogger<FrankerFaceZEmoteProvider>? logger = null) : IEmoteProvider
{
    /// <summary>
    /// Preferred FrankerFaceZ image scale keys in descending resolution order.
    /// </summary>
    private static readonly string[] _preferredScales = ["4", "2", "1"];

    /// <summary>
    /// SSRF-hardened external HTTP client.
    /// </summary>
    private readonly ISafeExternalHttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    /// <summary>
    /// Configured FrankerFaceZ API base URI.
    /// </summary>
    private readonly Uri _baseUri = options?.Value.FrankerFaceZBaseUri ?? new Uri("https://api.frankerfacez.com");

    /// <summary>
    /// Logger for non-fatal fetch or parse diagnostics.
    /// </summary>
    private readonly ILogger<FrankerFaceZEmoteProvider> _logger = logger ?? NullLogger<FrankerFaceZEmoteProvider>.Instance;

    /// <inheritdoc/>
    public string PlatformId => "ffz";

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<EmoteDescriptor>> GetGlobalEmotesAsync(
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = new(this._baseUri, "/v1/set/global");
        try
        {
            SafeExternalHttpResponse response = await this._httpClient
                .SendAsync(new SafeExternalHttpRequest(requestUri.AbsoluteUri), cancellationToken)
                .ConfigureAwait(false);

            return !response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(response.Body)
                ? []
                : (IReadOnlyList<EmoteDescriptor>)ParseSetCatalog(response.Body, isGlobal: true);
        }
        catch (SafeExternalHttpException ex)
        {
            LogFetchFailure(this._logger, "global", ex);
            return [];
        }
        catch (JsonException ex)
        {
            LogParseFailure(this._logger, "global", ex);
            return [];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<EmoteDescriptor>> GetChannelEmotesAsync(
        Guid workspaceId,
        string channelId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(channelId))
        {
            return [];
        }

        string trimmedChannel = channelId.Trim();
        Uri requestUri = new(this._baseUri, $"/v1/room/id/{Uri.EscapeDataString(trimmedChannel)}");

        try
        {
            SafeExternalHttpResponse response = await this._httpClient
                .SendAsync(
                    new SafeExternalHttpRequest(
                        requestUri.AbsoluteUri,
                        WorkspaceId: workspaceId == Guid.Empty ? null : workspaceId),
                    cancellationToken)
                .ConfigureAwait(false);

            return !response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(response.Body)
                ? []
                : (IReadOnlyList<EmoteDescriptor>)ParseSetCatalog(response.Body, isGlobal: false);
        }
        catch (SafeExternalHttpException ex)
        {
            LogFetchFailure(this._logger, trimmedChannel, ex);
            return [];
        }
        catch (JsonException ex)
        {
            LogParseFailure(this._logger, trimmedChannel, ex);
            return [];
        }
    }

    /// <summary>
    /// Parses a FrankerFaceZ <c>/v1/set/global</c> or <c>/v1/room/id/{id}</c> JSON payload into <see cref="EmoteDescriptor"/> records.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <param name="isGlobal">Whether the catalog represents global emotes.</param>
    /// <returns>The parsed list of emote descriptors.</returns>
    private static ReadOnlyCollection<EmoteDescriptor> ParseSetCatalog(string json, bool isGlobal)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("sets", out JsonElement setsElement)
            || setsElement.ValueKind != JsonValueKind.Object)
        {
            return Array.AsReadOnly(Array.Empty<EmoteDescriptor>());
        }

        HashSet<string>? targetSetIds = null;
        if (isGlobal
            && doc.RootElement.TryGetProperty("default_sets", out JsonElement defaultSets)
            && defaultSets.ValueKind == JsonValueKind.Array)
        {
            targetSetIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement item in defaultSets.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long numericSetId))
                {
                    _ = targetSetIds.Add(numericSetId.ToString(CultureInfo.InvariantCulture));
                }
                else if (item.ValueKind == JsonValueKind.String && item.GetString() is string strSetId)
                {
                    _ = targetSetIds.Add(strSetId);
                }
            }
        }
        else if (!isGlobal
            && doc.RootElement.TryGetProperty("room", out JsonElement roomElement)
            && roomElement.ValueKind == JsonValueKind.Object
            && roomElement.TryGetProperty("set", out JsonElement roomSet)
            && roomSet.ValueKind == JsonValueKind.Number
            && roomSet.TryGetInt64(out long roomSetId))
        {
            targetSetIds = new HashSet<string>(StringComparer.Ordinal)
            {
                roomSetId.ToString(CultureInfo.InvariantCulture),
            };
        }

        List<EmoteDescriptor> results = [];
        foreach (JsonProperty setProp in setsElement.EnumerateObject())
        {
            if (targetSetIds is { Count: > 0 } && !targetSetIds.Contains(setProp.Name))
            {
                continue;
            }

            if (setProp.Value.ValueKind != JsonValueKind.Object
                || !setProp.Value.TryGetProperty("emoticons", out JsonElement emoticons)
                || emoticons.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement emote in emoticons.EnumerateArray())
            {
                if (TryParseEmoticon(emote, setProp.Name, isGlobal, out EmoteDescriptor? descriptor))
                {
                    results.Add(descriptor!);
                }
            }
        }

        return results.AsReadOnly();
    }

    /// <summary>
    /// Extracts a single <see cref="EmoteDescriptor"/> from a FrankerFaceZ emoticon JSON object.
    /// </summary>
    /// <param name="emote">The JSON emoticon object.</param>
    /// <param name="setId">The owning set identifier.</param>
    /// <param name="isGlobal">Whether the emote is global.</param>
    /// <param name="descriptor">The parsed descriptor when successful.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    private static bool TryParseEmoticon(
        JsonElement emote,
        string setId,
        bool isGlobal,
        out EmoteDescriptor? descriptor)
    {
        descriptor = null;
        if (emote.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        string? emoteId = null;
        if (emote.TryGetProperty("id", out JsonElement idEl))
        {
            emoteId = idEl.ValueKind switch
            {
                JsonValueKind.Number when idEl.TryGetInt64(out long numId) => numId.ToString(CultureInfo.InvariantCulture),
                JsonValueKind.String => idEl.GetString(),
                JsonValueKind.Undefined => throw new NotImplementedException(),
                JsonValueKind.Object => throw new NotImplementedException(),
                JsonValueKind.Array => throw new NotImplementedException(),
                JsonValueKind.True => throw new NotImplementedException(),
                JsonValueKind.False => throw new NotImplementedException(),
                JsonValueKind.Null => throw new NotImplementedException(),
                _ => null,
            };
        }

        string? code = emote.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String
            ? nameEl.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(emoteId) || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        Uri? staticUri = TryPickBestScaleUri(emote, "urls");
        Uri? animatedUri = TryPickBestScaleUri(emote, "animated");

        if (animatedUri is not null)
        {
            descriptor = new EmoteDescriptor(
                EmoteId: emoteId.Trim(),
                Code: code.Trim(),
                PlatformId: "ffz",
                ImageUrl: animatedUri,
                IsAnimated: true,
                SetId: setId,
                IsGlobal: isGlobal,
                StaticImageUrl: staticUri ?? animatedUri);
            return true;
        }

        if (staticUri is not null)
        {
            descriptor = new EmoteDescriptor(
                EmoteId: emoteId.Trim(),
                Code: code.Trim(),
                PlatformId: "ffz",
                ImageUrl: staticUri,
                IsAnimated: false,
                SetId: setId,
                IsGlobal: isGlobal,
                StaticImageUrl: staticUri);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Selects the highest-resolution valid URI from a FrankerFaceZ scale map property.
    /// </summary>
    /// <param name="emote">The parent emoticon JSON element.</param>
    /// <param name="propertyName">The scale dictionary property name (<c>urls</c> or <c>animated</c>).</param>
    /// <returns>The resolved <see cref="Uri"/>, or <see langword="null"/> if none found.</returns>
    private static Uri? TryPickBestScaleUri(JsonElement emote, string propertyName)
    {
        if (!emote.TryGetProperty(propertyName, out JsonElement map) || map.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (string scale in _preferredScales)
        {
            if (map.TryGetProperty(scale, out JsonElement urlEl)
                && urlEl.ValueKind == JsonValueKind.String
                && TryNormalizeCdnUri(urlEl.GetString(), out Uri? uri))
            {
                return uri;
            }
        }

        foreach (JsonProperty prop in map.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String
                && TryNormalizeCdnUri(prop.Value.GetString(), out Uri? fallbackUri))
            {
                return fallbackUri;
            }
        }

        return null;
    }

    /// <summary>
    /// Normalizes a FrankerFaceZ CDN URL (converting protocol-relative <c>//</c> URLs to <c>https://</c>).
    /// </summary>
    /// <param name="rawUrl">The raw URL string.</param>
    /// <param name="uri">The normalized absolute <see cref="Uri"/>.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    private static bool TryNormalizeCdnUri(string? rawUrl, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string trimmed = rawUrl.Trim();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            trimmed = $"https:{trimmed}";
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Logs a non-fatal outbound FrankerFaceZ HTTP failure.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to fetch FrankerFaceZ emotes for target {Target}.")]
    private static partial void LogFetchFailure(ILogger logger, string target, Exception exception);

    /// <summary>
    /// Logs a non-fatal FrankerFaceZ JSON parse failure.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to parse FrankerFaceZ emotes payload for target {Target}.")]
    private static partial void LogParseFailure(ILogger logger, string target, Exception exception);
}
