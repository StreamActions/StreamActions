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
using StreamActions.Common.Net;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.OAuth;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StreamActions.YouTube.Api;

/// <summary>
/// Handles OAuth credential configuration, HTTP transport pooling, automatic token refresh, and quota tracking for YouTube API calls.
/// </summary>
[DocParser("YouTube Live Streaming API", 279, "https://developers.google.com/youtube/data/live/reference/rest", "youtube/YouTubeReferenceParser")]
[DocParser("YouTube Data API v3", 279, "https://developers.google.com/youtube/data/reference/rest", "youtube/YouTubeReferenceParser")]
[DocParser("YouTube API Quota Costs", 279, "https://developers.google.com/youtube/data/determine_quota_cost", "youtube/YouTubeQuotaParser")]
public static partial class YouTubeApi
{
    #region Public Constants

    /// <summary>
    /// The default YouTube Data API v3 REST base URI.
    /// </summary>
    public const string DefaultBaseAddress = "https://www.googleapis.com/youtube/v3/";

    /// <summary>
    /// The default YouTube Data API v3 gRPC endpoint URI.
    /// </summary>
    public const string DefaultGrpcEndpoint = "https://youtube.googleapis.com:443";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// The pooled <see cref="HttpClient"/> used for requests when <see cref="YouTubeSession.CustomHttpClient"/> is not specified.
    /// </summary>
    private static HttpClient _httpClient = CreateHttpClient(DefaultBaseAddress);

    #endregion Private Fields

    #region Public Properties

    /// <summary>
    /// The currently configured Google OAuth 2.0 client ID.
    /// </summary>
    public static string? ClientId { get; private set; }

    /// <summary>
    /// The cached <see cref="JsonSerializerOptions"/> used for all YouTube REST serialization and deserialization.
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters =
        {
            new JsonEmptyStringToNullUriConverter(),
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };

    #endregion Public Properties

    #region Internal Properties

    /// <summary>
    /// The currently configured Google OAuth 2.0 client secret.
    /// </summary>
    internal static string? ClientSecret { get; private set; }

    #endregion Internal Properties

    #region Public Methods

    /// <summary>
    /// Initializes the global YouTube API client credentials and HTTP connection pool.
    /// </summary>
    /// <param name="clientId">Optional Google OAuth 2.0 client ID.</param>
    /// <param name="clientSecret">Optional Google OAuth 2.0 client secret.</param>
    /// <param name="baseAddress">The base URI for YouTube Data API v3 REST requests.</param>
    /// <exception cref="ArgumentException"><paramref name="baseAddress"/> is <see langword="null"/> or whitespace.</exception>
    public static void Init(string? clientId = null, string? clientSecret = null, string baseAddress = DefaultBaseAddress)
    {
        if (string.IsNullOrWhiteSpace(baseAddress))
        {
            throw new ArgumentException("Base address cannot be null or whitespace.", nameof(baseAddress));
        }

        ClientId = string.IsNullOrWhiteSpace(clientId) ? null : clientId;
        ClientSecret = string.IsNullOrWhiteSpace(clientSecret) ? null : clientSecret;

        HttpClient newClient = CreateHttpClient(baseAddress);
        HttpClient oldClient = Interlocked.Exchange(ref _httpClient, newClient);
        oldClient.Dispose();
    }

    #endregion Public Methods

    #region Internal Methods

    /// <summary>
    /// Submits an HTTP request to a YouTube or Google endpoint with rate limiting, authentication, automatic 401 refresh-and-retry, and quota reporting.
    /// </summary>
    /// <param name="method">The <see cref="HttpMethod"/> for the request.</param>
    /// <param name="uri">The request URI (relative URIs resolve against <see cref="YouTubeSession.CustomBaseUri"/> or the initialized base address).</param>
    /// <param name="session">The <see cref="YouTubeSession"/> providing credentials, rate limits, and overrides.</param>
    /// <param name="content">Optional HTTP request body.</param>
    /// <param name="dontRefresh"><see langword="true"/> to skip automatic token refresh on <c>401 Unauthorized</c>.</param>
    /// <param name="quotaOperation">Optional quota operation name reported to <see cref="YouTubeSession.OnQuotaConsumed"/>.</param>
    /// <param name="quotaCost">Quota unit cost associated with <paramref name="quotaOperation"/>.</param>
    /// <param name="useApiKeyWhenNoToken"><see langword="true"/> to append <see cref="YouTubeSession.ApiKey"/> as the <c>key</c> query parameter when no access token is present.</param>
    /// <returns>The resulting <see cref="HttpResponseMessage"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="method"/>, <paramref name="uri"/>, or <paramref name="session"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The session contains a malformed non-empty token without an access token.</exception>
    internal static async Task<HttpResponseMessage> PerformHttpRequest(
        HttpMethod method,
        Uri uri,
        YouTubeSession session,
        HttpContent? content = null,
        bool dontRefresh = false,
        string? quotaOperation = null,
        int quotaCost = 0,
        bool useApiKeyWhenNoToken = false)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(session);

        if (session.Token is not null && session.Token != YouTubeToken.Empty && string.IsNullOrWhiteSpace(session.Token.AccessToken))
        {
            throw new InvalidOperationException("Invalid OAuth token in session.");
        }

        byte[]? bufferedContentBytes = null;
        KeyValuePair<string, IEnumerable<string>>[]? bufferedContentHeaders = null;
        if (content is not null)
        {
            bufferedContentBytes = await content.ReadAsByteArrayAsync(session.CancellationToken).ConfigureAwait(false);
            bufferedContentHeaders = [.. content.Headers];
        }

        bool retry = false;
    performhttprequest_start:
        try
        {
            await session.RateLimiter.WaitForRateLimit(TimeSpan.FromSeconds(30), session.CancellationToken).ConfigureAwait(false);

            HttpClient pooledClient = Volatile.Read(ref _httpClient);
            Uri targetUri = ResolveRequestUri(uri, session, pooledClient.BaseAddress);

            bool hasBearerToken = session.Token is not null && session.Token != YouTubeToken.Empty && !string.IsNullOrWhiteSpace(session.Token.AccessToken);
            if (!hasBearerToken && useApiKeyWhenNoToken && !string.IsNullOrWhiteSpace(session.ApiKey))
            {
                NameValueCollection keyParams = new() { { "key", session.ApiKey } };
                targetUri = Util.BuildUri(targetUri, keyParams);
            }

            using HttpRequestMessage request = new(method, targetUri);
            if (session.CustomHttpClient is null)
            {
                request.Version = pooledClient.DefaultRequestVersion;
                request.VersionPolicy = pooledClient.DefaultVersionPolicy;
            }

            if (bufferedContentBytes is not null)
            {
                ByteArrayContent attemptContent = new(bufferedContentBytes);
                if (bufferedContentHeaders is not null)
                {
                    foreach (KeyValuePair<string, IEnumerable<string>> header in bufferedContentHeaders)
                    {
                        if (!string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                        {
                            _ = attemptContent.Headers.TryAddWithoutValidation(header.Key, header.Value);
                        }
                    }
                }

                request.Content = attemptContent;
            }

            if (hasBearerToken)
            {
                request.Headers.Add("Authorization", "Bearer " + session.Token!.AccessToken);
            }

            HttpMessageInvoker httpClient = session.CustomHttpClient ?? pooledClient;
            HttpResponseMessage response = await httpClient.SendAsync(request, session.CancellationToken).ConfigureAwait(false);

            if (!retry && !dontRefresh && response.StatusCode == HttpStatusCode.Unauthorized && hasBearerToken)
            {
                bool refreshedToken = await TryRefreshSessionTokenAsync(session).ConfigureAwait(false);
                if (refreshedToken)
                {
                    retry = true;
                    response.Dispose();
                    goto performhttprequest_start;
                }
            }

            if (!string.IsNullOrWhiteSpace(quotaOperation) && quotaCost > 0)
            {
                session.OnQuotaConsumed?.Invoke(quotaOperation, quotaCost);
            }

            await NormalizeErrorResponseAsync(response, session.CancellationToken).ConfigureAwait(false);

            return response;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException)
        {
            return new(0)
            {
                ReasonPhrase = ex.GetType().Name,
                Content = new StringContent(JsonSerializer.Serialize(new JsonApiResponse { Message = ex.Message }, SerializerOptions))
            };
        }
    }

    /// <summary>
    /// Resolves the effective OAuth client secret for a session, preventing fallback to <see cref="ClientSecret"/> when <see cref="YouTubeSession.CustomClientId"/> is overridden.
    /// </summary>
    /// <param name="session">The optional <see cref="YouTubeSession"/>.</param>
    /// <returns>The resolved client secret, or <see langword="null"/> if none applies.</returns>
    internal static string? ResolveClientSecret(YouTubeSession? session) =>
        session is not null && !string.IsNullOrWhiteSpace(session.CustomClientId)
            ? session.CustomClientSecret
            : session?.CustomClientSecret ?? ClientSecret;

    /// <summary>
    /// Resolves an OAuth/OIDC endpoint URI against <see cref="YouTubeSession.CustomOAuthBaseUri"/> when configured, or returns the default absolute URI.
    /// </summary>
    /// <param name="session">The optional <see cref="YouTubeSession"/>.</param>
    /// <param name="defaultAbsoluteUri">The default absolute Google OAuth/OIDC endpoint URI.</param>
    /// <param name="relativeEndpointPath">The relative path appended to <see cref="YouTubeSession.CustomOAuthBaseUri"/> when set.</param>
    /// <returns>The resolved endpoint <see cref="Uri"/>.</returns>
    internal static Uri ResolveOAuthUri(YouTubeSession? session, string defaultAbsoluteUri, string relativeEndpointPath)
    {
        if (session?.CustomOAuthBaseUri is null)
        {
            return new(defaultAbsoluteUri);
        }

        string baseText = session.CustomOAuthBaseUri.AbsoluteUri.TrimEnd('/') + "/";
        return new(new Uri(baseText), relativeEndpointPath.TrimStart('/'));
    }

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Deserializes a standalone JSON resource response that does not inherit <see cref="JsonApiResponse"/>, avoiding <c>status</c> property collisions on normalized error payloads.
    /// </summary>
    /// <typeparam name="T">The target resource type.</typeparam>
    /// <param name="response">The HTTP response message.</param>
    /// <param name="cancellationToken">A cancellation token for reading the response stream.</param>
    /// <returns>The deserialized resource, or a new <typeparamref name="T"/> instance if the body is empty.</returns>
    internal static async Task<T?> ReadSingleResourceAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken) where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.Content is null || response.Content.Headers.ContentLength == 0)
        {
            return new T();
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(body)
            ? new T()
            : !response.IsSuccessStatusCode
            ? DeserializeErrorSingleResource<T>(body)
            : JsonSerializer.Deserialize<T>(body, SerializerOptions) ?? new T();
    }

    /// <summary>
    /// Deserializes a non-2xx error body into a standalone resource <typeparamref name="T"/> without colliding with object-typed <c>status</c> properties.
    /// </summary>
    /// <typeparam name="T">The target resource type.</typeparam>
    /// <param name="body">The raw or normalized HTTP response body.</param>
    /// <returns>A <typeparamref name="T"/> instance with error details populated when available.</returns>
    private static T DeserializeErrorSingleResource<T>(string body) where T : class, new()
    {
        try
        {
            JsonNode? node = JsonNode.Parse(body);
            if (node is null)
            {
                return new T();
            }

            if (node is JsonObject obj)
            {
                if (obj["error"] is JsonObject errorObj && obj["api_error"] is null)
                {
                    string? message = errorObj["message"] is JsonValue msgValue && msgValue.TryGetValue(out string? parsedMessage)
                        ? parsedMessage
                        : errorObj["message"]?.ToString();

                    obj = new JsonObject
                    {
                        ["message"] = message ?? string.Empty,
                        ["api_error"] = errorObj.DeepClone()
                    };
                }
                else if (obj["status"] is not JsonObject)
                {
                    _ = obj.Remove("status");
                }

                return obj.Deserialize<T>(SerializerOptions) ?? new T();
            }
        }
        catch (JsonException)
        {
            // Fall through to wrap non-JSON error text in a message object.
        }

        JsonObject fallbackPayload = new() { ["message"] = body };
        return fallbackPayload.Deserialize<T>(SerializerOptions) ?? new T();
    }

    /// <summary>
    /// Creates a new <see cref="HttpClient"/> configured with HTTP/2-capable socket connection pooling.
    /// </summary>
    /// <param name="baseAddress">The base URI for requests.</param>
    /// <returns>A configured <see cref="HttpClient"/> instance.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "HttpClient takes ownership of and disposes the SocketsHttpHandler.")]
    private static HttpClient CreateHttpClient(string baseAddress)
    {
        SocketsHttpHandler handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            EnableMultipleHttp2Connections = true
        };

        HttpClient client = new(handler, disposeHandler: true)
        {
            BaseAddress = new(baseAddress),
            Timeout = TimeSpan.FromSeconds(30)
        };

        _ = client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "StreamActions/YouTubeAPI/" + (typeof(YouTubeApi).Assembly.GetName()?.Version?.ToString() ?? "0.0.0.0"));

        return client;
    }

    /// <summary>
    /// Resolves a target request URI against <see cref="YouTubeSession.CustomBaseUri"/> or the default pooled base address.
    /// </summary>
    /// <param name="uri">The input URI.</param>
    /// <param name="session">The active <see cref="YouTubeSession"/>.</param>
    /// <param name="defaultBaseAddress">The pooled client's default base address.</param>
    /// <returns>The resolved <see cref="Uri"/>.</returns>
    private static Uri ResolveRequestUri(Uri uri, YouTubeSession session, Uri? defaultBaseAddress)
    {
        if (uri.IsAbsoluteUri && uri.Scheme != Uri.UriSchemeFile)
        {
            return uri;
        }

        string relative = uri.IsAbsoluteUri
            ? (uri.PathAndQuery + uri.Fragment).TrimStart('/')
            : uri.OriginalString.TrimStart('/');

        Uri? effectiveBase = session.CustomBaseUri ?? defaultBaseAddress;
        if (effectiveBase is not null)
        {
            string baseText = effectiveBase.AbsoluteUri.TrimEnd('/') + "/";
            return new(new Uri(baseText), relative);
        }

        return new(relative, UriKind.Relative);
    }

    /// <summary>
    /// Attempts to refresh the session's access token under <see cref="YouTubeSession._refreshLock"/>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> to refresh.</param>
    /// <returns><see langword="true"/> if the token was refreshed or already rotated by a concurrent caller; otherwise, <see langword="false"/>.</returns>
    private static async Task<bool> TryRefreshSessionTokenAsync(YouTubeSession session)
    {
        if (session.Token is null)
        {
            return false;
        }

        if (session.RefreshTokenCallback is not null)
        {
            string? oldAccessToken = session.Token.AccessToken;
            if (await session._refreshLock.WaitAsync(TimeSpan.FromSeconds(30), session.CancellationToken).ConfigureAwait(false))
            {
                try
                {
                    if (session.Token.AccessToken == oldAccessToken)
                    {
                        YouTubeToken? refreshed = await session.RefreshTokenCallback(session, session.CancellationToken).ConfigureAwait(false);
                        if (refreshed is not null)
                        {
                            session.Token = refreshed;
                            return true;
                        }

                        return false;
                    }

                    return true;
                }
                finally
                {
                    _ = session._refreshLock.Release();
                }
            }

            return false;
        }

        if (!string.IsNullOrWhiteSpace(session.Token.RefreshToken))
        {
            string oldRefreshToken = session.Token.RefreshToken;
            if (await session._refreshLock.WaitAsync(TimeSpan.FromSeconds(30), session.CancellationToken).ConfigureAwait(false))
            {
                try
                {
                    if (session.Token.RefreshToken == oldRefreshToken)
                    {
                        GoogleOAuthToken? refresh = await GoogleOAuthToken.RefreshAsync(session).ConfigureAwait(false);
                        if (refresh is not null && refresh.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(refresh.AccessToken))
                        {
                            session.Token = YouTubeToken.FromApiResponse(refresh, session.Token);
                            return true;
                        }

                        return false;
                    }

                    return true;
                }
                finally
                {
                    _ = session._refreshLock.Release();
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Normalizes non-JSON responses and Google object-shaped <c>error</c> payloads so <see cref="JsonApiResponse"/> deserializes consistently.
    /// </summary>
    /// <param name="response">The HTTP response message to inspect and normalize.</param>
    /// <param name="cancellationToken">A cancellation token for reading response content.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    private static async Task NormalizeErrorResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content is null)
        {
            return;
        }

        string? mediaType = response.Content.Headers?.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            string rawContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!JsonRegex().IsMatch(rawContent))
            {
                response.Content = new StringContent(
                    JsonSerializer.Serialize(new JsonApiResponse { Status = response.StatusCode, Message = rawContent }, SerializerOptions),
                    System.Text.Encoding.UTF8,
                    "application/json");
            }

            return;
        }

        if (!response.IsSuccessStatusCode)
        {
            string jsonContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(jsonContent))
            {
                return;
            }

            try
            {
                JsonNode? node = JsonNode.Parse(jsonContent);
                if (node is JsonObject obj && obj["error"] is JsonObject errorObj)
                {
                    string? message = errorObj["message"]?.GetValue<string>();
                    string? reason = errorObj["errors"] is JsonArray errorsArray && errorsArray.Count > 0
                        ? errorsArray[0]?["reason"]?.GetValue<string>()
                        : null;

                    JsonObject normalized = new()
                    {
                        ["status"] = (int)response.StatusCode,
                        ["error"] = reason ?? Enum.GetName(response.StatusCode) ?? "Unknown",
                        ["message"] = message ?? string.Empty,
                        ["api_error"] = errorObj.DeepClone()
                    };

                    response.Content = new StringContent(
                        normalized.ToJsonString(SerializerOptions),
                        System.Text.Encoding.UTF8,
                        "application/json");
                    return;
                }
            }
            catch (JsonException)
            {
                // Preserve original body if malformed JSON.
            }

            response.Content = new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json");
        }
    }

    /// <summary>
    /// Matches JSON object or array strings.
    /// </summary>
    /// <returns>A compiled <see cref="Regex"/>.</returns>
    [GeneratedRegex(@"^\s*[\{\[].*[\}\]]\s*$", RegexOptions.Singleline)]
    private static partial Regex JsonRegex();

    #endregion Private Methods
}
