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

using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StreamActions.YouTube.LiveChat.Proto;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.Json;

namespace StreamActions.YouTube.Tests.Infrastructure;

/// <summary>
/// Represents a recorded REST or OAuth HTTP request received by <see cref="YouTubeKestrelServerFixture"/>.
/// </summary>
public sealed record RecordedHttpRequest
{
    /// <summary>
    /// The HTTP method of the request.
    /// </summary>
    public string Method { get; init; } = string.Empty;

    /// <summary>
    /// The path component of the request URI.
    /// </summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>
    /// The raw query string of the request.
    /// </summary>
    public string QueryString { get; init; } = string.Empty;

    /// <summary>
    /// The parsed query parameters of the request.
    /// </summary>
    public IQueryCollection Query { get; init; } = default!;

    /// <summary>
    /// The headers of the request.
    /// </summary>
    public IHeaderDictionary Headers { get; init; } = default!;

    /// <summary>
    /// The UTF-8 request body content.
    /// </summary>
    public string Body { get; init; } = string.Empty;
}

/// <summary>
/// Represents a recorded gRPC <c>StreamList</c> invocation received by <see cref="YouTubeKestrelServerFixture"/>.
/// </summary>
internal sealed record RecordedGrpcCall
{
    /// <summary>
    /// The protobuf request payload sent by the client.
    /// </summary>
    public LiveChatMessageListRequest Request { get; init; } = default!;

    /// <summary>
    /// The request metadata headers sent by the client.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Hosts offline Kestrel HTTP/1.1 (REST + OAuth) and HTTP/2 cleartext (gRPC) loopback servers for testing <see cref="StreamActions.YouTube"/>.
/// </summary>
public sealed class YouTubeKestrelServerFixture : IAsyncLifetime, IDisposable, IAsyncDisposable
{
    #region Private Fields

    /// <summary>
    /// The HTTP/1.1 Kestrel web application for REST and OAuth endpoints.
    /// </summary>
    private WebApplication? _restApp;

    /// <summary>
    /// The HTTP/2 Kestrel web application for gRPC <c>V3DataLiveChatMessageService</c>.
    /// </summary>
    private WebApplication? _grpcApp;

    /// <summary>
    /// Map of registered REST/OAuth handlers keyed by uppercase HTTP method and normalized path.
    /// </summary>
    private readonly ConcurrentDictionary<(string Method, string Path), Func<HttpContext, Task>> _handlers = new();

    /// <summary>
    /// Queue of scripted gRPC <c>StreamList</c> server actions executed in FIFO order.
    /// </summary>
    private readonly ConcurrentQueue<Func<LiveChatMessageListRequest, IServerStreamWriter<LiveChatMessageListResponse>, ServerCallContext, Task>> _grpcHandlers = new();

    /// <summary>
    /// Recorded REST and OAuth HTTP requests.
    /// </summary>
    private readonly ConcurrentQueue<RecordedHttpRequest> _recordedRequests = new();

    /// <summary>
    /// Recorded gRPC <c>StreamList</c> calls.
    /// </summary>
    private readonly ConcurrentQueue<RecordedGrpcCall> _recordedGrpcCalls = new();

    #endregion Private Fields

    #region Public Properties

    /// <summary>
    /// The base URL of the HTTP/1.1 REST and OAuth loopback server without trailing slash.
    /// </summary>
    [SuppressMessage("Design", "CA1056:Uri properties should not be strings", Justification = "Matches YouTubeApi.Init baseAddress string signature.")]
    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>
    /// The base URI of the HTTP/2 cleartext gRPC loopback server.
    /// </summary>
    public Uri GrpcBaseUri { get; private set; } = default!;

    /// <summary>
    /// The base URI for mocked Google OAuth 2.0 and OIDC endpoints (<c>{BaseUrl}/oauth2</c>).
    /// </summary>
    public Uri OAuthBaseUri => new($"{this.BaseUrl}/oauth2");

    /// <summary>
    /// The base URI for mocked YouTube Data API v3 REST endpoints (<c>{BaseUrl}/youtube/v3/</c>).
    /// </summary>
    public Uri RestBaseUri => new($"{this.BaseUrl}/youtube/v3/");

    /// <summary>
    /// The test OAuth client ID generated for this fixture.
    /// </summary>
    public string ClientId { get; } = "yt-test-client-id";

    /// <summary>
    /// The test OAuth client secret generated for this fixture.
    /// </summary>
    public string ClientSecret { get; } = "yt-test-client-secret";

    /// <summary>
    /// All recorded HTTP requests since the last reset.
    /// </summary>
    public IReadOnlyList<RecordedHttpRequest> RecordedRequests => [.. this._recordedRequests];

    /// <summary>
    /// All recorded gRPC <c>StreamList</c> calls since the last reset.
    /// </summary>
    internal IReadOnlyList<RecordedGrpcCall> RecordedGrpcCalls => [.. this._recordedGrpcCalls];

    /// <summary>
    /// The most recently recorded HTTP request, or <see langword="null"/> if none.
    /// </summary>
    public RecordedHttpRequest? LastRequest => this._recordedRequests.LastOrDefault();

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Starts both the HTTP/1.1 REST/OAuth Kestrel server and the HTTP/2 cleartext gRPC Kestrel server.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous startup operation.</returns>
    public async ValueTask InitializeAsync()
    {
        WebApplicationBuilder restBuilder = WebApplication.CreateBuilder();
        _ = restBuilder.Logging.ClearProviders();
        _ = restBuilder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listenOptions => listenOptions.Protocols = HttpProtocols.Http1));

        this._restApp = restBuilder.Build();
        this._restApp.Run(this.ProcessHttpRequestAsync);
        await this._restApp.StartAsync().ConfigureAwait(false);

        IServerAddressesFeature? restAddresses = this._restApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        this.BaseUrl = (restAddresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:5000").TrimEnd('/');

        WebApplicationBuilder grpcBuilder = WebApplication.CreateBuilder();
        _ = grpcBuilder.Logging.ClearProviders();
        _ = grpcBuilder.Services.AddSingleton(this);
        _ = grpcBuilder.Services.AddGrpc();
        _ = grpcBuilder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listenOptions => listenOptions.Protocols = HttpProtocols.Http2));

        this._grpcApp = grpcBuilder.Build();
        _ = this._grpcApp.MapGrpcService<FakeLiveChatGrpcService>();
        await this._grpcApp.StartAsync().ConfigureAwait(false);

        IServerAddressesFeature? grpcAddresses = this._grpcApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        string grpcUrl = (grpcAddresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:5001").TrimEnd('/');
        this.GrpcBaseUri = new Uri(grpcUrl);

        YouTubeApi.Init(this.ClientId, this.ClientSecret, $"{this.BaseUrl}/youtube/v3/");
    }

    /// <summary>
    /// Stops and disposes both Kestrel loopback servers.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous shutdown.</returns>
    public async ValueTask DisposeAsync()
    {
        if (this._grpcApp is not null)
        {
            await this._grpcApp.StopAsync().ConfigureAwait(false);
            await this._grpcApp.DisposeAsync().ConfigureAwait(false);
            this._grpcApp = null;
        }

        if (this._restApp is not null)
        {
            await this._restApp.StopAsync().ConfigureAwait(false);
            await this._restApp.DisposeAsync().ConfigureAwait(false);
            this._restApp = null;
        }
    }

    /// <summary>
    /// Synchronously disposes the fixture.
    /// </summary>
    public void Dispose() => this.DisposeAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();

    /// <summary>
    /// Clears all handlers and recorded requests/gRPC calls and reinitializes <see cref="YouTubeApi"/>.
    /// </summary>
    public void Reset()
    {
        this._handlers.Clear();
        this._grpcHandlers.Clear();
        this._recordedRequests.Clear();
        this._recordedGrpcCalls.Clear();
        YouTubeApi.Init(this.ClientId, this.ClientSecret, $"{this.BaseUrl}/youtube/v3/");
    }

    /// <summary>
    /// Clears all recorded REST and OAuth HTTP requests.
    /// </summary>
    public void ClearRequests() => this._recordedRequests.Clear();

    /// <summary>
    /// Creates a <see cref="YouTubeSession"/> pointing at the fixture's REST, OAuth, and gRPC endpoints.
    /// </summary>
    /// <param name="accessToken">Optional OAuth access token.</param>
    /// <param name="refreshToken">Optional OAuth refresh token.</param>
    /// <param name="apiKey">Optional API key.</param>
    /// <param name="scopes">Optional granted scopes.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/>.</param>
    /// <param name="onQuotaConsumed">Optional quota callback.</param>
    /// <returns>A configured <see cref="YouTubeSession"/>.</returns>
    public YouTubeSession CreateSession(
        string? accessToken = "test-access-token",
        string? refreshToken = "test-refresh-token",
        string? apiKey = null,
        IReadOnlyList<YouTubeScope>? scopes = null,
        TimeProvider? timeProvider = null,
        Action<string, int>? onQuotaConsumed = null)
    {
        YouTubeToken token = !string.IsNullOrWhiteSpace(accessToken)
            ? new YouTubeToken
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                Scopes = scopes,
                TokenType = "Bearer",
                Expires = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime.AddHours(1)
            }
            : YouTubeToken.Empty;

        return new YouTubeSession
        {
            Token = token,
            ApiKey = apiKey,
            CustomBaseUri = this.RestBaseUri,
            CustomOAuthBaseUri = this.OAuthBaseUri,
            CustomGrpcEndpoint = this.GrpcBaseUri,
            TimeProvider = timeProvider ?? TimeProvider.System,
            OnQuotaConsumed = onQuotaConsumed
        };
    }

    /// <summary>
    /// Registers an asynchronous HTTP handler for a method and normalized path.
    /// </summary>
    /// <param name="method">The HTTP method (or <c>*</c> for any method).</param>
    /// <param name="path">The path (relative to <c>/youtube/v3/</c> or absolute like <c>/oauth2/token</c>).</param>
    /// <param name="handler">The delegate handling incoming requests.</param>
    public void RegisterHandler(string method, string path, Func<HttpContext, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(handler);

        (string Method, string Path) key = (method.ToUpperInvariant(), NormalizePath(path));
        this._handlers[key] = handler;
    }

    /// <summary>
    /// Registers a JSON response for a specific HTTP method and path.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The request path.</param>
    /// <param name="responseBody">The object serialized with <see cref="YouTubeApi.SerializerOptions"/>.</param>
    /// <param name="statusCode">The HTTP status code to return.</param>
    public void RegisterJsonResponse(string method, string path, object responseBody, int statusCode = StatusCodes.Status200OK)
    {
        ArgumentNullException.ThrowIfNull(responseBody);
        string json = JsonSerializer.Serialize(responseBody, YouTubeApi.SerializerOptions);
        this.RegisterRawResponse(method, path, json, "application/json", statusCode);
    }

    /// <summary>
    /// Registers a raw string response for a specific HTTP method and path.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The request path.</param>
    /// <param name="content">The raw body content.</param>
    /// <param name="contentType">The Content-Type header value.</param>
    /// <param name="statusCode">The HTTP status code to return.</param>
    public void RegisterRawResponse(string method, string path, string content, string contentType = "application/json", int statusCode = StatusCodes.Status200OK)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(contentType);

        this.RegisterHandler(method, path, async context =>
        {
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = contentType;
            await context.Response.WriteAsync(content, Encoding.UTF8).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Registers an empty status-code-only response (for example, <c>204 No Content</c>).
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The request path.</param>
    /// <param name="statusCode">The HTTP status code to return.</param>
    public void RegisterStatusCode(string method, string path, int statusCode) =>
        this.RegisterHandler(method, path, context =>
        {
            context.Response.StatusCode = statusCode;
            return Task.CompletedTask;
        });

    /// <summary>
    /// Queues a scripted gRPC <c>StreamList</c> response handler.
    /// </summary>
    /// <param name="handler">The handler invoked when a client opens a <c>StreamList</c> stream.</param>
    internal void QueueGrpcHandler(Func<LiveChatMessageListRequest, IServerStreamWriter<LiveChatMessageListResponse>, ServerCallContext, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        this._grpcHandlers.Enqueue(handler);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Normalizes a route path, stripping a leading <c>/youtube/v3</c> prefix when present.
    /// </summary>
    /// <param name="path">The input path.</param>
    /// <returns>The normalized path beginning with <c>/</c>.</returns>
    private static string NormalizePath(string path)
    {
        string trimmed = path.Trim();
        string withSlash = trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
        return withSlash.StartsWith("/youtube/v3/", StringComparison.OrdinalIgnoreCase)
            ? withSlash["/youtube/v3".Length..]
            : withSlash;
    }

    /// <summary>
    /// Handles incoming HTTP/1.1 requests and records them for test assertions.
    /// </summary>
    /// <param name="context">The incoming <see cref="HttpContext"/>.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    private async Task ProcessHttpRequestAsync(HttpContext context)
    {
        context.Request.EnableBuffering();
        string body;
        using (StreamReader reader = new(context.Request.Body, Encoding.UTF8, leaveOpen: true))
        {
            body = await reader.ReadToEndAsync().ConfigureAwait(false);
            context.Request.Body.Position = 0;
        }

        HeaderDictionary headersCopy = [.. context.Request.Headers.ToDictionary(static kvp => kvp.Key, static kvp => kvp.Value, StringComparer.OrdinalIgnoreCase)];
        QueryCollection queryCopy = new(context.Request.Query.ToDictionary(static kvp => kvp.Key, static kvp => kvp.Value, StringComparer.OrdinalIgnoreCase));

        this._recordedRequests.Enqueue(new RecordedHttpRequest
        {
            Method = context.Request.Method,
            Path = context.Request.Path.Value ?? string.Empty,
            QueryString = context.Request.QueryString.Value ?? string.Empty,
            Query = queryCopy,
            Headers = headersCopy,
            Body = body
        });

        string normalizedPath = NormalizePath(context.Request.Path.Value ?? string.Empty);
        (string Method, string Path) key = (context.Request.Method.ToUpperInvariant(), normalizedPath);

        if (this._handlers.TryGetValue(key, out Func<HttpContext, Task>? handler) ||
            this._handlers.TryGetValue(("*", normalizedPath), out handler))
        {
            await handler(context).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync("{\"error\":{\"code\":404,\"message\":\"Not Found\"}}").ConfigureAwait(false);
    }

    /// <summary>
    /// Records an incoming gRPC call and dispatches it to the next queued handler.
    /// </summary>
    /// <param name="request">The protobuf request.</param>
    /// <param name="responseStream">The server stream writer.</param>
    /// <param name="context">The gRPC server call context.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous RPC execution.</returns>
    private async Task ExecuteGrpcStreamAsync(
        LiveChatMessageListRequest request,
        IServerStreamWriter<LiveChatMessageListResponse> responseStream,
        ServerCallContext context)
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (Metadata.Entry entry in context.RequestHeaders)
        {
            if (!entry.IsBinary)
            {
                headers[entry.Key] = entry.Value;
            }
        }

        this._recordedGrpcCalls.Enqueue(new RecordedGrpcCall
        {
            Request = request.Clone(),
            Headers = headers
        });

        if (this._grpcHandlers.TryDequeue(out Func<LiveChatMessageListRequest, IServerStreamWriter<LiveChatMessageListResponse>, ServerCallContext, Task>? handler))
        {
            await handler(request, responseStream, context).ConfigureAwait(false);
            return;
        }

        throw new RpcException(new Status(StatusCode.Unavailable, "No gRPC handler queued."));
    }

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// In-process gRPC server implementation of <see cref="V3DataLiveChatMessageService.V3DataLiveChatMessageServiceBase"/>.
    /// </summary>
    /// <param name="fixture">The owning <see cref="YouTubeKestrelServerFixture"/>.</param>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated via ASP.NET Core gRPC DI container.")]
    private sealed class FakeLiveChatGrpcService(YouTubeKestrelServerFixture fixture) : V3DataLiveChatMessageService.V3DataLiveChatMessageServiceBase
    {
        /// <inheritdoc/>
        public override Task StreamList(
            LiveChatMessageListRequest request,
            IServerStreamWriter<LiveChatMessageListResponse> responseStream,
            ServerCallContext context) =>
            fixture.ExecuteGrpcStreamAsync(request, responseStream, context);
    }

    #endregion Private Nested Types
}

/// <summary>
/// xUnit collection definition sharing a single <see cref="YouTubeKestrelServerFixture"/> instance across test classes.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "xUnit CollectionDefinition convention.")]
[CollectionDefinition("YouTubeKestrelCollection")]
public class YouTubeKestrelCollection : ICollectionFixture<YouTubeKestrelServerFixture>
{
}
