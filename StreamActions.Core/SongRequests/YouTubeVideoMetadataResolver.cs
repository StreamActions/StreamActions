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

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Default <see cref="IYouTubeVideoMetadataResolver"/> backed by <see cref="ISafeExternalHttpClient"/>
/// and YouTube Data API v3 <c>videos</c> and <c>search</c> JSON endpoints.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="YouTubeVideoMetadataResolver"/> class.
/// </para>
/// </remarks>
/// <param name="httpClient">Optional SSRF-hardened external HTTP client.</param>
/// <param name="options">Optional YouTube Data API configuration options.</param>
/// <param name="configuration">Optional application configuration fallback for <c>YouTube:ApiKey</c>.</param>
/// <param name="secretVault">Optional workspace secret vault for resolving <c>$secret.youtube_api_key</c>.</param>
/// <param name="logger">Optional diagnostic logger.</param>
[method: ActivatorUtilitiesConstructor]
public sealed partial class YouTubeVideoMetadataResolver(
    ISafeExternalHttpClient? httpClient = null,
    IOptions<YouTubeDataApiOptions>? options = null,
    IConfiguration? configuration = null,
    ISecretVault? secretVault = null,
    ILogger<YouTubeVideoMetadataResolver>? logger = null) : IYouTubeVideoMetadataResolver
{
    /// <summary>
    /// Optional SSRF-hardened outbound HTTP client.
    /// </summary>
    private readonly ISafeExternalHttpClient? _httpClient = httpClient;

    /// <summary>
    /// Configured YouTube Data API options.
    /// </summary>
    private readonly YouTubeDataApiOptions _options = options?.Value ?? new YouTubeDataApiOptions();

    /// <summary>
    /// Optional configuration root for reading <c>YouTube:ApiKey</c> when options are unbound.
    /// </summary>
    private readonly IConfiguration? _configuration = configuration;

    /// <summary>
    /// Optional workspace secret vault for checking workspace-level YouTube API key secrets.
    /// </summary>
    private readonly ISecretVault? _secretVault = secretVault;

    /// <summary>
    /// Optional diagnostic logger.
    /// </summary>
    private readonly ILogger<YouTubeVideoMetadataResolver>? _logger = logger;

    /// <inheritdoc/>
    public async ValueTask<YouTubeMetadataResolutionResult> ResolveAsync(
        Guid workspaceId,
        string inputOrQuery,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(inputOrQuery))
        {
            return new YouTubeMetadataResolutionResult(
                YouTubeMetadataResolutionStatus.InvalidInput,
                FailureReason: "empty_input");
        }

        string trimmed = inputOrQuery.Trim();
        bool parsedDirectId = YouTubeVideoIdParser.TryParseVideoId(trimmed, out string videoId);

        if (!parsedDirectId && Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? candidateUri)
            && (candidateUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || candidateUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || candidateUri.Scheme.Equals("javascript", StringComparison.OrdinalIgnoreCase)))
        {
            return new YouTubeMetadataResolutionResult(
                YouTubeMetadataResolutionStatus.InvalidInput,
                FailureReason: "invalid_youtube_url");
        }

        if (this._httpClient is null)
        {
            return new YouTubeMetadataResolutionResult(
                YouTubeMetadataResolutionStatus.NotConfigured,
                FailureReason: "http_client_unavailable");
        }

        string? apiKeyToken = await this.ResolveApiKeyTokenAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKeyToken))
        {
            return new YouTubeMetadataResolutionResult(
                YouTubeMetadataResolutionStatus.NotConfigured,
                FailureReason: "youtube_api_not_configured");
        }

        string baseUrl = this._options.BaseUrl.TrimEnd('/');
        Guid? requestWorkspaceId = workspaceId == Guid.Empty ? null : workspaceId;

        if (!parsedDirectId)
        {
            (YouTubeMetadataResolutionResult? searchFailure, string? foundVideoId) = await this.SearchVideoIdAsync(
                baseUrl,
                trimmed,
                apiKeyToken,
                requestWorkspaceId,
                cancellationToken).ConfigureAwait(false);

            if (searchFailure is not null)
            {
                return searchFailure;
            }

            videoId = foundVideoId!;
        }

        return await this.FetchVideoMetadataAsync(
            baseUrl,
            videoId,
            apiKeyToken,
            requestWorkspaceId,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Searches YouTube Data API v3 for a single video matching <paramref name="query"/>.
    /// </summary>
    /// <param name="baseUrl">The YouTube Data API base URL.</param>
    /// <param name="query">The search query text.</param>
    /// <param name="apiKeyToken">The escaped API key or <c>$secret.NAME</c> token.</param>
    /// <param name="workspaceId">The optional workspace identifier for secret resolution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Either a failure result or the validated 11-character video ID.</returns>
    private async ValueTask<(YouTubeMetadataResolutionResult? Failure, string? VideoId)> SearchVideoIdAsync(
        string baseUrl,
        string query,
        string apiKeyToken,
        Guid? workspaceId,
        CancellationToken cancellationToken)
    {
        string searchUrl = $"{baseUrl}/search?part=snippet&type=video&maxResults=1&q={Uri.EscapeDataString(query)}&key={apiKeyToken}";

        SafeExternalHttpResponse response;
        try
        {
            response = await this._httpClient!
                .SendAsync(new SafeExternalHttpRequest(searchUrl, HttpMethod.Get, WorkspaceId: workspaceId), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SafeExternalHttpException ex)
        {
            if (this._logger is not null)
            {
                LogMetadataLookupFailed(this._logger, ex);
            }

            return (new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: "youtube_api_request_failed"), null);
        }
        catch (HttpRequestException ex)
        {
            if (this._logger is not null)
            {
                LogMetadataLookupFailed(this._logger, ex);
            }

            return (new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: "youtube_api_request_failed"), null);
        }
        catch (TimeoutException ex)
        {
            if (this._logger is not null)
            {
                LogMetadataLookupFailed(this._logger, ex);
            }

            return (new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: "youtube_api_request_failed"), null);
        }

        if (!response.IsSuccessStatusCode)
        {
            return (new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: $"youtube_api_http_{response.StatusCode.ToString(CultureInfo.InvariantCulture)}"), null);
        }

        if (!TryExtractFirstSearchVideoId(response.Body, out string? foundId))
        {
            return (new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.NotFound, FailureReason: "video_not_found"), null);
        }

        return (null, foundId);
    }

    /// <summary>
    /// Fetches detailed video metadata from the YouTube Data API v3 <c>videos</c> endpoint.
    /// </summary>
    /// <param name="baseUrl">The YouTube Data API base URL.</param>
    /// <param name="videoId">The validated 11-character YouTube video identifier.</param>
    /// <param name="apiKeyToken">The escaped API key or <c>$secret.NAME</c> token.</param>
    /// <param name="workspaceId">The optional workspace identifier for secret resolution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolution result containing parsed metadata or an error/not-found status.</returns>
    private async ValueTask<YouTubeMetadataResolutionResult> FetchVideoMetadataAsync(
        string baseUrl,
        string videoId,
        string apiKeyToken,
        Guid? workspaceId,
        CancellationToken cancellationToken)
    {
        string videosUrl = $"{baseUrl}/videos?part=snippet,contentDetails,statistics,status&id={Uri.EscapeDataString(videoId)}&key={apiKeyToken}";

        SafeExternalHttpResponse response;
        try
        {
            response = await this._httpClient!
                .SendAsync(new SafeExternalHttpRequest(videosUrl, HttpMethod.Get, WorkspaceId: workspaceId), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SafeExternalHttpException ex)
        {
            if (this._logger is not null)
            {
                LogMetadataLookupFailed(this._logger, ex);
            }

            return new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: "youtube_api_request_failed");
        }
        catch (HttpRequestException ex)
        {
            if (this._logger is not null)
            {
                LogMetadataLookupFailed(this._logger, ex);
            }

            return new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: "youtube_api_request_failed");
        }
        catch (TimeoutException ex)
        {
            if (this._logger is not null)
            {
                LogMetadataLookupFailed(this._logger, ex);
            }

            return new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Error, FailureReason: "youtube_api_request_failed");
        }

        return !response.IsSuccessStatusCode
            ? new YouTubeMetadataResolutionResult(
                YouTubeMetadataResolutionStatus.Error,
                FailureReason: $"youtube_api_http_{response.StatusCode.ToString(CultureInfo.InvariantCulture)}")
            : !TryParseVideosPayload(response.Body, out YouTubeVideoMetadata? metadata)
            ? new YouTubeMetadataResolutionResult(
                YouTubeMetadataResolutionStatus.NotFound,
                FailureReason: "video_not_found")
            : new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Resolved, metadata);
    }

    /// <summary>
    /// Resolves the API key query parameter value from options, configuration, or workspace secret metadata.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An escaped API key or <c>$secret.NAME</c> token, or <see langword="null"/> when unconfigured.</returns>
    private async ValueTask<string?> ResolveApiKeyTokenAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(this._options.ApiKey))
        {
            return Uri.EscapeDataString(this._options.ApiKey.Trim());
        }

        string? configKey = this._configuration?["YouTube:ApiKey"]
            ?? this._configuration?["SongRequests:YouTubeApiKey"];
        if (!string.IsNullOrWhiteSpace(configKey))
        {
            return Uri.EscapeDataString(configKey.Trim());
        }

        if (this._secretVault is not null && workspaceId != Guid.Empty && !string.IsNullOrWhiteSpace(this._options.WorkspaceSecretName))
        {
            IReadOnlyList<WorkspaceSecretMetadata> secrets = await this._secretVault
                .GetSecretsMetadataAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceSecretMetadata? match = secrets.FirstOrDefault(s =>
                s.HasSecretConfigured
                && !s.IsExpired
                && string.Equals(s.SecretName, this._options.WorkspaceSecretName, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                return $"$secret.{match.SecretName}";
            }
        }

        return null;
    }

    /// <summary>
    /// Parses the first validated video identifier from a YouTube Data API v3 <c>search</c> JSON response.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <param name="videoId">When successful, receives the validated 11-character video identifier.</param>
    /// <returns><see langword="true"/> if a valid video identifier was found; otherwise, <see langword="false"/>.</returns>
    internal static bool TryExtractFirstSearchVideoId(string json, out string? videoId)
    {
        videoId = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out JsonElement items)
                || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() == 0)
            {
                return false;
            }

            JsonElement first = items[0];
            if (!first.TryGetProperty("id", out JsonElement idObj)
                || idObj.ValueKind != JsonValueKind.Object
                || !idObj.TryGetProperty("videoId", out JsonElement videoIdElement)
                || videoIdElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            string? rawId = videoIdElement.GetString();
            if (!YouTubeVideoIdParser.TryParseVideoId(rawId, out string parsed))
            {
                return false;
            }

            videoId = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Parses a YouTube Data API v3 <c>videos</c> JSON response into a <see cref="YouTubeVideoMetadata"/> record.
    /// </summary>
    /// <param name="json">The raw JSON response body.</param>
    /// <param name="metadata">When successful, receives the parsed video metadata.</param>
    /// <returns><see langword="true"/> if a valid video item was parsed; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseVideosPayload(string json, [NotNullWhen(true)] out YouTubeVideoMetadata? metadata)
    {
        metadata = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out JsonElement items)
                || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() == 0)
            {
                return false;
            }

            JsonElement item = items[0];
            string? rawId = item.TryGetProperty("id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : null;
            if (!YouTubeVideoIdParser.TryParseVideoId(rawId, out string videoId))
            {
                return false;
            }

            string title = $"YouTube ({videoId})";
            string channelId = string.Empty;
            string channelTitle = string.Empty;
            bool isLiveStream = false;

            if (item.TryGetProperty("snippet", out JsonElement snippet) && snippet.ValueKind == JsonValueKind.Object)
            {
                if (snippet.TryGetProperty("title", out JsonElement titleEl) && titleEl.ValueKind == JsonValueKind.String)
                {
                    string? rawTitle = titleEl.GetString();
                    if (!string.IsNullOrWhiteSpace(rawTitle))
                    {
                        title = rawTitle.Trim();
                    }
                }

                if (snippet.TryGetProperty("channelId", out JsonElement chIdEl) && chIdEl.ValueKind == JsonValueKind.String)
                {
                    channelId = chIdEl.GetString()?.Trim() ?? string.Empty;
                }

                if (snippet.TryGetProperty("channelTitle", out JsonElement chTitleEl) && chTitleEl.ValueKind == JsonValueKind.String)
                {
                    channelTitle = chTitleEl.GetString()?.Trim() ?? string.Empty;
                }

                if (snippet.TryGetProperty("liveBroadcastContent", out JsonElement liveEl) && liveEl.ValueKind == JsonValueKind.String)
                {
                    string? liveValue = liveEl.GetString();
                    isLiveStream = string.Equals(liveValue, "live", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(liveValue, "upcoming", StringComparison.OrdinalIgnoreCase);
                }
            }

            int durationSeconds = 0;
            bool isAgeRestricted = false;
            if (item.TryGetProperty("contentDetails", out JsonElement contentDetails) && contentDetails.ValueKind == JsonValueKind.Object)
            {
                if (contentDetails.TryGetProperty("duration", out JsonElement durationEl) && durationEl.ValueKind == JsonValueKind.String)
                {
                    _ = YouTubeVideoIdParser.TryParseIso8601DurationSeconds(durationEl.GetString(), out durationSeconds);
                }

                if (contentDetails.TryGetProperty("contentRating", out JsonElement ratingObj)
                    && ratingObj.ValueKind == JsonValueKind.Object
                    && ratingObj.TryGetProperty("ytRating", out JsonElement ytRatingEl)
                    && ytRatingEl.ValueKind == JsonValueKind.String)
                {
                    isAgeRestricted = string.Equals(ytRatingEl.GetString(), "ytAgeRestricted", StringComparison.OrdinalIgnoreCase);
                }
            }

            long viewCount = 0;
            long likeCount = 0;
            if (item.TryGetProperty("statistics", out JsonElement statistics) && statistics.ValueKind == JsonValueKind.Object)
            {
                viewCount = ReadJsonInt64(statistics, "viewCount");
                likeCount = ReadJsonInt64(statistics, "likeCount");
            }

            bool isEmbeddable = true;
            if (item.TryGetProperty("status", out JsonElement status)
                && status.ValueKind == JsonValueKind.Object
                && status.TryGetProperty("embeddable", out JsonElement embeddableEl)
                && embeddableEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                isEmbeddable = embeddableEl.GetBoolean();
            }

            metadata = new YouTubeVideoMetadata(
                VideoId: videoId,
                Title: title,
                ChannelId: channelId,
                ChannelTitle: channelTitle,
                DurationSeconds: durationSeconds,
                ViewCount: viewCount,
                LikeCount: likeCount,
                IsEmbeddable: isEmbeddable,
                IsLiveStream: isLiveStream,
                IsAgeRestricted: isAgeRestricted);

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads an integer metric that YouTube Data API v3 may return as either a JSON string or JSON number.
    /// </summary>
    /// <param name="parent">The parent JSON object.</param>
    /// <param name="propertyName">The property name to read.</param>
    /// <returns>The parsed non-negative 64-bit integer, or <c>0</c> if missing or unparseable.</returns>
    private static long ReadJsonInt64(JsonElement parent, string propertyName) =>
        !parent.TryGetProperty(propertyName, out JsonElement element)
            ? 0L
            : element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out long numericValue)
            ? Math.Max(0L, numericValue)
            : element.ValueKind == JsonValueKind.String
            && long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long stringValue)
            ? Math.Max(0L, stringValue)
            : 0L;

    /// <summary>
    /// Logs an outbound YouTube metadata lookup failure.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception thrown during lookup.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube metadata lookup failed.")]
    private static partial void LogMetadataLookupFailed(ILogger logger, Exception exception);
}
