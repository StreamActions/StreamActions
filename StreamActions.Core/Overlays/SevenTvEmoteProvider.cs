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
using System.Text.Json;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Resolves global and channel emotes from the 7TV v3 API exclusively via <see cref="ISafeExternalHttpClient"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SevenTvEmoteProvider"/> class.
/// </para>
/// </remarks>
/// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
/// <param name="options">Optional endpoint configuration overriding the base URI.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class SevenTvEmoteProvider(
    ISafeExternalHttpClient httpClient,
    IOptions<EmoteProviderEndpointOptions>? options = null,
    ILogger<SevenTvEmoteProvider>? logger = null) : IEmoteProvider
{
    /// <summary>
    /// Trusted 7TV CDN host name.
    /// </summary>
    private const string _sevenTvCdnHost = "cdn.7tv.app";

    /// <summary>
    /// Trusted 7TV CDN origin prefix.
    /// </summary>
    private const string _sevenTvCdnOrigin = "https://cdn.7tv.app";

    /// <summary>
    /// Preferred 7TV WebP file names ordered by quality and overlay suitability.
    /// </summary>
    private static readonly string[] _preferredFileNames = ["3x.webp", "4x.webp", "2x.webp", "1x.webp"];

    /// <summary>
    /// SSRF-hardened external HTTP client.
    /// </summary>
    private readonly ISafeExternalHttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    /// <summary>
    /// Configured 7TV API base URI.
    /// </summary>
    private readonly Uri _baseUri = options?.Value.SevenTvBaseUri ?? new Uri("https://7tv.io");

    /// <summary>
    /// Logger for non-fatal fetch or parse diagnostics.
    /// </summary>
    private readonly ILogger<SevenTvEmoteProvider> _logger = logger ?? NullLogger<SevenTvEmoteProvider>.Instance;

    /// <inheritdoc/>
    public string PlatformId => "7tv";

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<EmoteDescriptor>> GetGlobalEmotesAsync(
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = new(this._baseUri, "/v3/emote-sets/global");
        try
        {
            SafeExternalHttpResponse response = await this._httpClient
                .SendAsync(new SafeExternalHttpRequest(requestUri.AbsoluteUri), cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(response.Body))
            {
                return [];
            }

            using JsonDocument doc = JsonDocument.Parse(response.Body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            string setId = GetNonEmptyString(doc.RootElement, "id") ?? "global";
            return !doc.RootElement.TryGetProperty("emotes", out JsonElement emotesEl)
                || emotesEl.ValueKind != JsonValueKind.Array
                ? (IReadOnlyList<EmoteDescriptor>)[]
                : ParseEmoteArray(emotesEl, isGlobal: true, setId);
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
        Uri requestUri = new(this._baseUri, $"/v3/users/twitch/{Uri.EscapeDataString(trimmedChannel)}");

        try
        {
            SafeExternalHttpResponse response = await this._httpClient
                .SendAsync(
                    new SafeExternalHttpRequest(
                        requestUri.AbsoluteUri,
                        WorkspaceId: workspaceId == Guid.Empty ? null : workspaceId),
                    cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(response.Body))
            {
                return [];
            }

            using JsonDocument doc = JsonDocument.Parse(response.Body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("emote_set", out JsonElement emoteSetEl)
                || emoteSetEl.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            string? setId = GetNonEmptyString(emoteSetEl, "id");
            return !emoteSetEl.TryGetProperty("emotes", out JsonElement emotesEl)
                || emotesEl.ValueKind != JsonValueKind.Array
                ? (IReadOnlyList<EmoteDescriptor>)[]
                : ParseEmoteArray(emotesEl, isGlobal: false, setId);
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
    /// Parses a 7TV v3 <c>emotes</c> JSON array into <see cref="EmoteDescriptor"/> records.
    /// </summary>
    /// <param name="emotesArray">The JSON array of 7TV emote entries.</param>
    /// <param name="isGlobal">Whether the emote set is global.</param>
    /// <param name="setId">The owning 7TV emote set identifier.</param>
    /// <returns>The parsed read-only list of valid emote descriptors.</returns>
    private static ReadOnlyCollection<EmoteDescriptor> ParseEmoteArray(
        JsonElement emotesArray,
        bool isGlobal,
        string? setId)
    {
        List<EmoteDescriptor> results = [];
        foreach (JsonElement item in emotesArray.EnumerateArray())
        {
            if (TryParseEmote(item, isGlobal, setId, out EmoteDescriptor? descriptor))
            {
                results.Add(descriptor!);
            }
        }

        return results.AsReadOnly();
    }

    /// <summary>
    /// Extracts and validates a single <see cref="EmoteDescriptor"/> from a 7TV v3 emote JSON object.
    /// </summary>
    /// <param name="item">The 7TV emote JSON object.</param>
    /// <param name="isGlobal">Whether the emote is global.</param>
    /// <param name="setId">The owning emote set identifier.</param>
    /// <param name="descriptor">The parsed descriptor when valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the emote and its CDN URLs are valid; otherwise <see langword="false"/>.</returns>
    private static bool TryParseEmote(
        JsonElement item,
        bool isGlobal,
        string? setId,
        out EmoteDescriptor? descriptor)
    {
        descriptor = null;
        if (item.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        bool hasData = item.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Object;
        string? emoteId = GetNonEmptyString(item, "id") ?? (hasData ? GetNonEmptyString(dataEl, "id") : null);
        string? code = GetNonEmptyString(item, "name") ?? (hasData ? GetNonEmptyString(dataEl, "name") : null);
        if (string.IsNullOrWhiteSpace(emoteId) || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        string cdnEmoteId = (hasData ? GetNonEmptyString(dataEl, "id") : null) ?? emoteId;
        bool isAnimated = hasData
            && dataEl.TryGetProperty("animated", out JsonElement animEl)
            && animEl.ValueKind == JsonValueKind.True;

        if (!TryResolveHostBaseUri(hasData, dataEl, cdnEmoteId, out Uri? hostBaseUri, out JsonElement filesEl))
        {
            return false;
        }

        (Uri? imageUri, Uri? staticUri) = SelectEmoteAssetUris(hostBaseUri!, filesEl, isAnimated);
        if (imageUri is null || !IsTrustedSevenTvCdnUri(imageUri))
        {
            return false;
        }

        Uri resolvedStaticUri = staticUri is not null && IsTrustedSevenTvCdnUri(staticUri)
            ? staticUri
            : imageUri;

        descriptor = new EmoteDescriptor(
            EmoteId: emoteId,
            Code: code,
            PlatformId: "7tv",
            ImageUrl: imageUri,
            IsAnimated: isAnimated,
            SetId: setId,
            IsGlobal: isGlobal,
            StaticImageUrl: resolvedStaticUri);
        return true;
    }

    /// <summary>
    /// Resolves and strictly validates the 7TV CDN base URI for an emote, rejecting any non-HTTPS or untrusted host.
    /// </summary>
    /// <param name="hasData">Whether the emote entry contained a <c>data</c> object.</param>
    /// <param name="dataEl">The <c>data</c> JSON element.</param>
    /// <param name="cdnEmoteId">The emote identifier used for fallback CDN URL construction.</param>
    /// <param name="hostBaseUri">The validated CDN base URI when successful.</param>
    /// <param name="filesEl">The <c>host.files</c> JSON array element when present.</param>
    /// <returns><see langword="true"/> when a trusted <c>https://cdn.7tv.app</c> base URI was resolved; otherwise <see langword="false"/>.</returns>
    private static bool TryResolveHostBaseUri(
        bool hasData,
        JsonElement dataEl,
        string cdnEmoteId,
        out Uri? hostBaseUri,
        out JsonElement filesEl)
    {
        filesEl = default;
        if (hasData
            && dataEl.TryGetProperty("host", out JsonElement hostEl)
            && hostEl.ValueKind == JsonValueKind.Object)
        {
            if (hostEl.TryGetProperty("files", out JsonElement candidateFiles)
                && candidateFiles.ValueKind == JsonValueKind.Array)
            {
                filesEl = candidateFiles;
            }

            if (hostEl.TryGetProperty("url", out JsonElement urlEl)
                && urlEl.ValueKind != JsonValueKind.Null
                && urlEl.ValueKind != JsonValueKind.Undefined)
            {
                hostBaseUri = null;
                return urlEl.ValueKind == JsonValueKind.String
                    && TryNormalizeTrustedCdnBaseUri(urlEl.GetString(), out hostBaseUri);
            }
        }

        string fallback = $"{_sevenTvCdnOrigin}/emote/{Uri.EscapeDataString(cdnEmoteId)}";
        return TryNormalizeTrustedCdnBaseUri(fallback, out hostBaseUri);
    }

    /// <summary>
    /// Selects the primary and static WebP image URIs from a 7TV <c>host.files</c> array or falls back to <c>3x.webp</c>.
    /// </summary>
    /// <param name="hostBaseUri">The validated <c>https://cdn.7tv.app</c> emote base URI.</param>
    /// <param name="filesEl">The optional <c>host.files</c> JSON array.</param>
    /// <param name="isAnimated">Whether the emote is animated.</param>
    /// <returns>The selected primary image URI and static fallback URI.</returns>
    private static (Uri? ImageUri, Uri? StaticUri) SelectEmoteAssetUris(
        Uri hostBaseUri,
        JsonElement filesEl,
        bool isAnimated)
    {
        Uri? selectedImageUri = null;
        string? selectedStaticName = null;

        if (filesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (string preferredName in _preferredFileNames)
            {
                if (TryFindFileEntry(filesEl, preferredName, out string? matchedName, out string? staticName)
                    && TryBuildCdnFileUri(hostBaseUri, matchedName!, out Uri? candidateUri))
                {
                    selectedImageUri = candidateUri;
                    selectedStaticName = staticName;
                    break;
                }
            }

            if (selectedImageUri is null)
            {
                foreach (JsonElement fileEl in filesEl.EnumerateArray())
                {
                    if (fileEl.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string? fileName = GetNonEmptyString(fileEl, "name");
                    string? format = GetNonEmptyString(fileEl, "format");
                    bool isWebp = string.Equals(format, "WEBP", StringComparison.OrdinalIgnoreCase)
                        || (fileName is not null && fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase));
                    if (isWebp
                        && fileName is not null
                        && TryBuildCdnFileUri(hostBaseUri, fileName, out Uri? fallbackWebpUri))
                    {
                        selectedImageUri = fallbackWebpUri;
                        selectedStaticName = GetNonEmptyString(fileEl, "static_name");
                        break;
                    }
                }
            }
        }

        if (selectedImageUri is null
            && !TryBuildCdnFileUri(hostBaseUri, "3x.webp", out selectedImageUri))
        {
            return (null, null);
        }

        if (!isAnimated)
        {
            return (selectedImageUri, selectedImageUri);
        }

        if (!string.IsNullOrWhiteSpace(selectedStaticName)
            && TryBuildCdnFileUri(hostBaseUri, selectedStaticName, out Uri? explicitStaticUri))
        {
            return (selectedImageUri, explicitStaticUri);
        }

        if (filesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement fileEl in filesEl.EnumerateArray())
            {
                if (fileEl.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? candidateStaticName = GetNonEmptyString(fileEl, "static_name");
                if (!string.IsNullOrWhiteSpace(candidateStaticName)
                    && TryBuildCdnFileUri(hostBaseUri, candidateStaticName, out Uri? anyStaticUri))
                {
                    return (selectedImageUri, anyStaticUri);
                }
            }
        }

        return TryBuildCdnFileUri(hostBaseUri, "3x_static.webp", out Uri? defaultStaticUri)
            ? (selectedImageUri, defaultStaticUri)
            : (selectedImageUri, selectedImageUri);
    }

    /// <summary>
    /// Searches <paramref name="filesEl"/> for a file entry matching <paramref name="targetName"/>.
    /// </summary>
    /// <param name="filesEl">The <c>host.files</c> JSON array.</param>
    /// <param name="targetName">The desired file name (for example, <c>3x.webp</c>).</param>
    /// <param name="matchedName">The matched file name when found.</param>
    /// <param name="staticName">The associated <c>static_name</c> value when present.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    private static bool TryFindFileEntry(
        JsonElement filesEl,
        string targetName,
        out string? matchedName,
        out string? staticName)
    {
        matchedName = null;
        staticName = null;

        foreach (JsonElement fileEl in filesEl.EnumerateArray())
        {
            if (fileEl.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? name = GetNonEmptyString(fileEl, "name");
            if (name is not null && string.Equals(name, targetName, StringComparison.OrdinalIgnoreCase))
            {
                matchedName = name;
                staticName = GetNonEmptyString(fileEl, "static_name");
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Normalizes a protocol-relative or HTTPS 7TV CDN base URL and ensures it targets <c>https://cdn.7tv.app</c>.
    /// </summary>
    /// <param name="rawUrl">The raw CDN base URL string.</param>
    /// <param name="uri">The validated absolute URI.</param>
    /// <returns><see langword="true"/> when valid and trusted; otherwise <see langword="false"/>.</returns>
    private static bool TryNormalizeTrustedCdnBaseUri(string? rawUrl, out Uri? uri)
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

        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? candidate)
            && IsTrustedSevenTvCdnUri(candidate)
            && AssignOut(candidate, out uri);
    }

    /// <summary>
    /// Appends a single safe file segment onto a validated <see cref="Uri"/> base path.
    /// </summary>
    /// <param name="hostBaseUri">The validated <c>https://cdn.7tv.app</c> base URI.</param>
    /// <param name="fileName">The relative file name segment (for example, <c>3x.webp</c>).</param>
    /// <param name="fileUri">The resulting validated absolute <see cref="Uri"/>.</param>
    /// <returns><see langword="true"/> when valid and trusted; otherwise <see langword="false"/>.</returns>
    private static bool TryBuildCdnFileUri(Uri hostBaseUri, string fileName, out Uri? fileUri)
    {
        fileUri = null;
        string trimmed = fileName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains('?', StringComparison.Ordinal)
            || trimmed.Contains('#', StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        string baseText = hostBaseUri.AbsoluteUri.TrimEnd('/');
        return Uri.TryCreate($"{baseText}/{trimmed}", UriKind.Absolute, out Uri? candidate)
            && IsTrustedSevenTvCdnUri(candidate)
            && AssignOut(candidate, out fileUri);
    }

    /// <summary>
    /// Validates that <paramref name="uri"/> uses HTTPS on the trusted <c>cdn.7tv.app</c> host.
    /// </summary>
    /// <param name="uri">The URI to validate.</param>
    /// <returns><see langword="true"/> if trusted; otherwise <see langword="false"/>.</returns>
    private static bool IsTrustedSevenTvCdnUri(Uri uri) =>
        uri.IsAbsoluteUri
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Host, _sevenTvCdnHost, StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort;

    /// <summary>
    /// Helper assigning a validated <see cref="Uri"/> to an <see langword="out"/> parameter inside boolean expressions.
    /// </summary>
    /// <param name="source">The validated source URI.</param>
    /// <param name="target">The destination parameter.</param>
    /// <returns>Always <see langword="true"/>.</returns>
    private static bool AssignOut(Uri source, out Uri? target)
    {
        target = source;
        return true;
    }

    /// <summary>
    /// Reads a trimmed non-empty string property from a JSON object.
    /// </summary>
    /// <param name="obj">The parent JSON object.</param>
    /// <param name="propertyName">The property name to read.</param>
    /// <returns>The trimmed string value, or <see langword="null"/> if absent or whitespace.</returns>
    private static string? GetNonEmptyString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out JsonElement el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? value = el.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>
    /// Logs a non-fatal outbound 7TV HTTP failure.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="target">The fetch target (<c>global</c> or channel identifier).</param>
    /// <param name="exception">The caught HTTP exception.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to fetch 7TV emotes for target {Target}.")]
    private static partial void LogFetchFailure(ILogger logger, string target, Exception exception);

    /// <summary>
    /// Logs a non-fatal 7TV JSON parse failure.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="target">The parse target (<c>global</c> or channel identifier).</param>
    /// <param name="exception">The caught JSON exception.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to parse 7TV emotes payload for target {Target}.")]
    private static partial void LogParseFailure(ILogger logger, string target, Exception exception);
}
