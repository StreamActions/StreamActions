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
using System.Text.Json;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Resolves global and channel emotes from the BetterTTV API exclusively via <see cref="ISafeExternalHttpClient"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BetterTtvEmoteProvider"/> class.
/// </para>
/// </remarks>
/// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
/// <param name="options">Optional endpoint configuration overriding the base URI.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class BetterTtvEmoteProvider(
    ISafeExternalHttpClient httpClient,
    IOptions<EmoteProviderEndpointOptions>? options = null,
    ILogger<BetterTtvEmoteProvider>? logger = null) : IEmoteProvider
{
    /// <summary>
    /// Base CDN origin for BetterTTV emote assets.
    /// </summary>
    private const string _bttvCdnBase = "https://cdn.betterttv.net/emote/";

    /// <summary>
    /// SSRF-hardened external HTTP client.
    /// </summary>
    private readonly ISafeExternalHttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    /// <summary>
    /// Configured BetterTTV API base URI.
    /// </summary>
    private readonly Uri _baseUri = options?.Value.BetterTtvBaseUri ?? new Uri("https://api.betterttv.net");

    /// <summary>
    /// Logger for non-fatal fetch or parse diagnostics.
    /// </summary>
    private readonly ILogger<BetterTtvEmoteProvider> _logger = logger ?? NullLogger<BetterTtvEmoteProvider>.Instance;

    /// <inheritdoc/>
    public string PlatformId => "bttv";

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<EmoteDescriptor>> GetGlobalEmotesAsync(
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = new(this._baseUri, "/3/cached/emotes/global");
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
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            List<EmoteDescriptor> results = [];
            CollectEmotesFromArray(doc.RootElement, isGlobal: true, setId: "global", results);
            return results.AsReadOnly();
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
        Uri requestUri = new(this._baseUri, $"/3/cached/users/twitch/{Uri.EscapeDataString(trimmedChannel)}");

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
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            List<EmoteDescriptor> results = [];
            if (doc.RootElement.TryGetProperty("channelEmotes", out JsonElement channelEmotes)
                && channelEmotes.ValueKind == JsonValueKind.Array)
            {
                CollectEmotesFromArray(channelEmotes, isGlobal: false, setId: "channel", results);
            }

            if (doc.RootElement.TryGetProperty("sharedEmotes", out JsonElement sharedEmotes)
                && sharedEmotes.ValueKind == JsonValueKind.Array)
            {
                CollectEmotesFromArray(sharedEmotes, isGlobal: false, setId: "shared", results);
            }

            return results.AsReadOnly();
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
    /// Appends parsed <see cref="EmoteDescriptor"/> records from a BetterTTV JSON emote array.
    /// </summary>
    /// <param name="array">The JSON array element.</param>
    /// <param name="isGlobal">Whether the entries are global emotes.</param>
    /// <param name="setId">Logical emote set tag (<c>global</c>, <c>channel</c>, or <c>shared</c>).</param>
    /// <param name="destination">The destination list.</param>
    private static void CollectEmotesFromArray(
        JsonElement array,
        bool isGlobal,
        string setId,
        List<EmoteDescriptor> destination)
    {
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? id = item.TryGetProperty("id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : null;
            string? code = item.TryGetProperty("code", out JsonElement codeEl) && codeEl.ValueKind == JsonValueKind.String
                ? codeEl.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            bool isAnimated = (item.TryGetProperty("animated", out JsonElement animEl)
                    && animEl.ValueKind == JsonValueKind.True)
                || (item.TryGetProperty("imageType", out JsonElement typeEl)
                    && typeEl.ValueKind == JsonValueKind.String
                    && string.Equals(typeEl.GetString(), "gif", StringComparison.OrdinalIgnoreCase));

            string escapedId = Uri.EscapeDataString(id.Trim());
            Uri imageUri = new($"{_bttvCdnBase}{escapedId}/3x", UriKind.Absolute);
            Uri staticUri = isAnimated
                ? new Uri($"{_bttvCdnBase}{escapedId}/static/3x", UriKind.Absolute)
                : imageUri;

            destination.Add(new EmoteDescriptor(
                EmoteId: id.Trim(),
                Code: code.Trim(),
                PlatformId: "bttv",
                ImageUrl: imageUri,
                IsAnimated: isAnimated,
                SetId: setId,
                IsGlobal: isGlobal,
                StaticImageUrl: staticUri));
        }
    }

    /// <summary>
    /// Logs a non-fatal outbound BetterTTV HTTP failure.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to fetch BetterTTV emotes for target {Target}.")]
    private static partial void LogFetchFailure(ILogger logger, string target, Exception exception);

    /// <summary>
    /// Logs a non-fatal BetterTTV JSON parse failure.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to parse BetterTTV emotes payload for target {Target}.")]
    private static partial void LogParseFailure(ILogger logger, string target, Exception exception);
}
