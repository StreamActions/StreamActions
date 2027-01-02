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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StreamActions.Discord.RateLimiting;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace StreamActions.Discord.Tests.Infrastructure;

/// <summary>
/// Represents a recorded HTTP request received by <see cref="DiscordKestrelServerFixture"/>.
/// </summary>
public sealed record RecordedDiscordHttpRequest
{
    /// <summary>
    /// Gets the HTTP method.
    /// </summary>
    public string Method { get; init; } = string.Empty;

    /// <summary>
    /// Gets the normalized request path.
    /// </summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>
    /// Gets the raw query string.
    /// </summary>
    public string QueryString { get; init; } = string.Empty;

    /// <summary>
    /// Gets the parsed query parameters captured from the request.
    /// </summary>
    public IReadOnlyDictionary<string, string> Query { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the HTTP headers captured from the request.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the UTF-8 request body.
    /// </summary>
    public string Body { get; init; } = string.Empty;
}

/// <summary>
/// Hosts an offline Kestrel HTTP/1.1 + WebSocket loopback server on <c>127.0.0.1:0</c> for testing <see cref="StreamActions.Discord"/>.
/// </summary>
public sealed class DiscordKestrelServerFixture : IAsyncLifetime, IDisposable, IAsyncDisposable
{
    #region Private Fields

    /// <summary>
    /// The Kestrel web application.
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// Registered HTTP route handlers keyed by uppercase method and normalized path.
    /// </summary>
    private readonly ConcurrentDictionary<(string Method, string Path), Func<HttpContext, Task>> _httpHandlers = new();

    /// <summary>
    /// Queued scripted WebSocket server handlers executed in FIFO order.
    /// </summary>
    private readonly ConcurrentQueue<Func<WebSocket, HttpContext, Task>> _webSocketHandlers = new();

    /// <summary>
    /// Recorded HTTP requests received by the server.
    /// </summary>
    private readonly ConcurrentQueue<RecordedDiscordHttpRequest> _recordedRequests = new();

    #endregion Private Fields

    #region Public Properties

    /// <summary>
    /// Gets the base HTTP URI.
    /// </summary>
    public Uri BaseUri { get; private set; } = new("http://127.0.0.1:5000");

    /// <summary>
    /// Gets the Discord REST API v10 base URI (<c>{BaseUri}/api/v10/</c>).
    /// </summary>
    public Uri ApiBaseUri => new(this.BaseUri, "/api/v10/");

    /// <summary>
    /// Gets the Discord OAuth2 authorization endpoint URI (<c>{BaseUri}/oauth2/authorize</c>).
    /// </summary>
    public Uri OAuthAuthorizeUri => new(this.BaseUri, "/oauth2/authorize");

    /// <summary>
    /// Gets the Discord OAuth2 token endpoint URI (<c>{BaseUri}/api/oauth2/token</c>).
    /// </summary>
    public Uri OAuthTokenUri => new(this.BaseUri, "/api/oauth2/token");

    /// <summary>
    /// Gets the Discord OAuth2 revoke endpoint URI (<c>{BaseUri}/api/oauth2/token/revoke</c>).
    /// </summary>
    public Uri OAuthRevokeUri => new(this.BaseUri, "/api/oauth2/token/revoke");

    /// <summary>
    /// Gets the Discord Gateway WebSocket URI (<c>ws://127.0.0.1:port/gateway</c>).
    /// </summary>
    public Uri GatewayWsUri => new($"ws://{this.BaseUri.Host}:{this.BaseUri.Port}/gateway");

    /// <summary>
    /// Gets the Discord Gateway resume WebSocket URI (<c>ws://127.0.0.1:port/gateway-resume</c>).
    /// </summary>
    public Uri GatewayResumeWsUri => new($"ws://{this.BaseUri.Host}:{this.BaseUri.Port}/gateway-resume");

    /// <summary>
    /// Gets all recorded HTTP requests since the last <see cref="Reset"/>.
    /// </summary>
    public IReadOnlyList<RecordedDiscordHttpRequest> RecordedRequests => [.. this._recordedRequests];

    /// <summary>
    /// Gets the most recent HTTP request, or <see langword="null"/> if none.
    /// </summary>
    public RecordedDiscordHttpRequest? LastRequest => this._recordedRequests.LastOrDefault();

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Starts the ephemeral Kestrel loopback server.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing startup completion.</returns>
    public async ValueTask InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.Logging.ClearProviders();
        _ = builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listenOptions => listenOptions.Protocols = HttpProtocols.Http1));

        this._app = builder.Build();
        _ = this._app.UseWebSockets();
        this._app.Run(this.HandleRequestAsync);
        await this._app.StartAsync().ConfigureAwait(false);

        IServerAddressesFeature? addresses = this._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        this.BaseUri = new((addresses?.Addresses.FirstOrDefault() ?? "http://127.0.0.1:5000").TrimEnd('/'));
    }

    /// <summary>
    /// Stops and disposes the Kestrel server.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing shutdown completion.</returns>
    public async ValueTask DisposeAsync()
    {
        if (this._app is not null)
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
            this._app = null;
        }
    }

    /// <summary>
    /// Synchronously disposes the fixture.
    /// </summary>
    public void Dispose() => this.DisposeAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();

    /// <summary>
    /// Clears all registered handlers and recorded requests.
    /// </summary>
    public void Reset()
    {
        this._httpHandlers.Clear();
        this._webSocketHandlers.Clear();
        this._recordedRequests.Clear();
    }

    /// <summary>
    /// Registers an HTTP route handler.
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Normalized route path (for example, <c>/api/v10/users/@me</c>).</param>
    /// <param name="handler">Request handler delegate.</param>
    public void MapRoute(string method, string path, Func<HttpContext, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(handler);
        this._httpHandlers[(method.ToUpperInvariant(), NormalizePath(path))] = handler;
    }

    /// <summary>
    /// Registers a JSON response handler for an HTTP route.
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Normalized route path.</param>
    /// <param name="statusCode">HTTP status code.</param>
    /// <param name="payload">JSON-serializable payload, or <see langword="null"/> for an empty body.</param>
    /// <param name="headers">Optional extra HTTP response headers.</param>
    public void MapJson(
        string method,
        string path,
        int statusCode,
        object? payload = null,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        this.MapRoute(method, path, async context =>
        {
            if (headers is not null)
            {
                foreach (KeyValuePair<string, string> pair in headers)
                {
                    context.Response.Headers[pair.Key] = pair.Value;
                }
            }

            context.Response.StatusCode = statusCode;
            if (payload is not null)
            {
                context.Response.ContentType = "application/json; charset=utf-8";
                string json = payload as string ?? JsonSerializer.Serialize(payload, DiscordApiConstants.SerializerOptions);
                await context.Response.WriteAsync(json).ConfigureAwait(false);
            }
        });
    }

    /// <summary>
    /// Enqueues a scripted WebSocket server handler executed when the Gateway client connects.
    /// </summary>
    /// <param name="handler">WebSocket server handler.</param>
    public void EnqueueWebSocketHandler(Func<WebSocket, HttpContext, Task> handler) =>
        this._webSocketHandlers.Enqueue(handler);

    /// <summary>
    /// Creates a <see cref="DiscordRestClient"/> pointed at this fixture's REST base URI.
    /// </summary>
    /// <param name="token">Bot or bearer token.</param>
    /// <param name="authType">Authorization type.</param>
    /// <param name="rateLimiter">Optional rate limiter.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <returns>A configured <see cref="DiscordRestClient"/>.</returns>
    public DiscordRestClient CreateRestClient(
        string token = "test-bot-token",
        DiscordAuthTypes authType = DiscordAuthTypes.Bot,
        DiscordRateLimiter? rateLimiter = null,
        TimeProvider? timeProvider = null) =>
        new(new DiscordRestClientOptions
        {
            BaseUri = this.ApiBaseUri,
            Token = token,
            AuthType = authType,
            RateLimiter = rateLimiter,
            TimeProvider = timeProvider
        });

    /// <summary>
    /// Creates a <see cref="DiscordOAuthClient"/> pointed at this fixture's OAuth and API endpoints.
    /// </summary>
    /// <returns>A configured <see cref="DiscordOAuthClient"/>.</returns>
    public DiscordOAuthClient CreateOAuthClient() =>
        new(new DiscordOAuthClientOptions
        {
            ApiBaseUri = this.ApiBaseUri,
            AuthorizeEndpoint = this.OAuthAuthorizeUri,
            TokenEndpoint = this.OAuthTokenUri,
            RevokeEndpoint = this.OAuthRevokeUri
        });

    /// <summary>
    /// Sends a JSON string as a single or fragmented UTF-8 text WebSocket message.
    /// </summary>
    /// <param name="socket">Target WebSocket.</param>
    /// <param name="json">JSON payload string.</param>
    /// <param name="chunkSize">Optional frame chunk size to test multi-frame assembly.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing completion.</returns>
    public static async Task SendTextAsync(
        WebSocket socket,
        string json,
        int? chunkSize = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(socket);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        if (!chunkSize.HasValue || chunkSize.Value >= bytes.Length)
        {
            await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
            return;
        }

        int offset = 0;
        while (offset < bytes.Length)
        {
            int count = Math.Min(chunkSize.Value, bytes.Length - offset);
            bool endOfMessage = offset + count >= bytes.Length;
            await socket.SendAsync(bytes.AsMemory(offset, count), WebSocketMessageType.Text, endOfMessage, cancellationToken).ConfigureAwait(false);
            offset += count;
        }
    }

    /// <summary>
    /// Reads the next complete UTF-8 text message from a WebSocket.
    /// </summary>
    /// <param name="socket">Source WebSocket.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The received text message, or <see langword="null"/> if closed.</returns>
    public static async Task<string?> ReceiveTextAsync(WebSocket socket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(socket);
        byte[] buffer = new byte[16 * 1024];
        using MemoryStream stream = new();
        while (true)
        {
            ValueWebSocketReceiveResult result = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            await stream.WriteAsync(buffer.AsMemory(0, result.Count), cancellationToken).ConfigureAwait(false);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Dispatches incoming HTTP or WebSocket requests to registered handlers.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>A <see cref="Task"/> representing request processing.</returns>
    private async Task HandleRequestAsync(HttpContext context)
    {
        if (context.WebSockets.IsWebSocketRequest)
        {
            if (this._webSocketHandlers.TryDequeue(out Func<WebSocket, HttpContext, Task>? wsHandler))
            {
                using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
                await wsHandler(socket, context).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 404;
            return;
        }

        string body = string.Empty;
        if (context.Request.ContentLength is > 0 || context.Request.Headers.TransferEncoding.Count > 0)
        {
            using StreamReader reader = new(context.Request.Body, Encoding.UTF8, leaveOpen: true);
            body = await reader.ReadToEndAsync().ConfigureAwait(false);
        }

        Dictionary<string, string> capturedHeaders = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues> header in context.Request.Headers)
        {
            capturedHeaders[header.Key] = header.Value.ToString();
        }

        Dictionary<string, string> capturedQuery = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues> param in context.Request.Query)
        {
            capturedQuery[param.Key] = param.Value.ToString();
        }

        string normalizedPath = NormalizePath(context.Request.Path.Value ?? "/");
        this._recordedRequests.Enqueue(new RecordedDiscordHttpRequest
        {
            Method = context.Request.Method.ToUpperInvariant(),
            Path = normalizedPath,
            QueryString = context.Request.QueryString.Value ?? string.Empty,
            Query = capturedQuery,
            Headers = capturedHeaders,
            Body = body
        });

        if (this._httpHandlers.TryGetValue((context.Request.Method.ToUpperInvariant(), normalizedPath), out Func<HttpContext, Task>? handler))
        {
            await handler(context).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = 404;
        await context.Response.WriteAsync($"{{\"message\":\"No handler for {context.Request.Method} {normalizedPath}\"}}").ConfigureAwait(false);
    }

    /// <summary>
    /// Normalizes a request path with a leading slash and no trailing slash.
    /// </summary>
    /// <param name="path">Raw path string.</param>
    /// <returns>Normalized path string.</returns>
    private static string NormalizePath(string path)
    {
        string trimmed = path.Trim();
        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : trimmed;
    }

    #endregion Private Methods
}
