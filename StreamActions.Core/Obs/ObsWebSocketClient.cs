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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Core.Obs;

/// <summary>
/// Event arguments raised when obs-websocket v5 emits <c>CurrentProgramSceneChanged</c>.
/// </summary>
/// <param name="sceneName">The newly active program scene name.</param>
public sealed class ObsSceneChangedEventArgs(string sceneName) : EventArgs
{
    /// <summary>
    /// Gets the newly active program scene name.
    /// </summary>
    public string SceneName { get; } = sceneName;
}

/// <summary>
/// Event arguments raised when obs-websocket v5 emits <c>SceneItemEnableStateChanged</c>.
/// </summary>
/// <param name="sceneName">The scene containing the item.</param>
/// <param name="sceneItemId">The numeric OBS scene item identifier.</param>
/// <param name="sourceName">The resolved source name if present in event data or cache.</param>
/// <param name="isEnabled">Whether the scene item is now visible.</param>
public sealed class ObsSourceVisibilityChangedEventArgs(
    string sceneName,
    long sceneItemId,
    string? sourceName,
    bool isEnabled) : EventArgs
{
    /// <summary>
    /// Gets the scene containing the item.
    /// </summary>
    public string SceneName { get; } = sceneName;

    /// <summary>
    /// Gets the numeric OBS scene item identifier.
    /// </summary>
    public long SceneItemId { get; } = sceneItemId;

    /// <summary>
    /// Gets the resolved source name if present in event data or cache.
    /// </summary>
    public string? SourceName { get; } = sourceName;

    /// <summary>
    /// Gets a value indicating whether the scene item is now visible.
    /// </summary>
    public bool IsEnabled { get; } = isEnabled;
}

/// <summary>
/// Event arguments raised when the underlying OBS WebSocket receive loop terminates unexpectedly.
/// </summary>
/// <param name="error">The terminal exception, if any.</param>
public sealed class ObsDisconnectedEventArgs(Exception? error) : EventArgs
{
    /// <summary>
    /// Gets the terminal exception, if any.
    /// </summary>
    public Exception? Error { get; } = error;
}

/// <summary>
/// Pure .NET 10 <see cref="ClientWebSocket"/> + <see cref="SHA256"/> client implementing the obs-websocket v5 protocol.
/// </summary>
public sealed class ObsWebSocketClient : IAsyncDisposable
{
    /// <summary>
    /// obs-websocket v5 opcode for server <c>Hello</c>.
    /// </summary>
    private const int _opHello = 0;

    /// <summary>
    /// obs-websocket v5 opcode for client <c>Identify</c>.
    /// </summary>
    private const int _opIdentify = 1;

    /// <summary>
    /// obs-websocket v5 opcode for server <c>Identified</c>.
    /// </summary>
    private const int _opIdentified = 2;

    /// <summary>
    /// obs-websocket v5 opcode for server <c>Event</c>.
    /// </summary>
    private const int _opEvent = 5;

    /// <summary>
    /// obs-websocket v5 opcode for client <c>Request</c>.
    /// </summary>
    private const int _opRequest = 6;

    /// <summary>
    /// obs-websocket v5 opcode for server <c>RequestResponse</c>.
    /// </summary>
    private const int _opRequestResponse = 7;

    /// <summary>
    /// obs-websocket v5 event subscription bitmask for <c>Scenes</c> (<c>1 &lt;&lt; 2</c>) | <c>SceneItems</c> (<c>1 &lt;&lt; 7</c>).
    /// </summary>
    private const int _scenesAndSceneItemsSubscription = (1 << 2) | (1 << 7);

    /// <summary>
    /// Default request timeout when waiting for an obs-websocket <c>Op 7 RequestResponse</c>.
    /// </summary>
    private static readonly TimeSpan _defaultRequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// JSON serializer options matching obs-websocket v5 camelCase payload conventions.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Guards concurrent <see cref="ClientWebSocket.SendAsync(ReadOnlyMemory{byte}, WebSocketMessageType, bool, CancellationToken)"/> invocations.
    /// </summary>
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// In-flight <c>Op 6 Request</c> waiters keyed by <c>requestId</c>.
    /// </summary>
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ObsRequestResponsePayload>> _pendingRequests =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Cache mapping <c>(sceneName, sceneItemId)</c> to resolved source names for <c>SceneItemEnableStateChanged</c> enrichment.
    /// </summary>
    private readonly ConcurrentDictionary<(string SceneName, long SceneItemId), string> _sceneItemSourceCache = new();

    /// <summary>
    /// Underlying .NET WebSocket transport instance.
    /// </summary>
    private readonly ClientWebSocket _webSocket = new();

    /// <summary>
    /// Cancellation source governing the background receive loop.
    /// </summary>
    private CancellationTokenSource? _receiveCts;

    /// <summary>
    /// Background receive loop task.
    /// </summary>
    private Task? _receiveTask;

    /// <summary>
    /// Handshake waiter resolved upon receiving <c>Op 2 Identified</c>.
    /// </summary>
    private TaskCompletionSource<bool>? _identifiedTcs;

    /// <summary>
    /// Tracks whether this client instance has been disposed.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Occurs when OBS emits <c>CurrentProgramSceneChanged</c>.
    /// </summary>
    public event EventHandler<ObsSceneChangedEventArgs>? SceneChanged;

    /// <summary>
    /// Occurs when OBS emits <c>SceneItemEnableStateChanged</c>.
    /// </summary>
    public event EventHandler<ObsSourceVisibilityChangedEventArgs>? SourceVisibilityChanged;

    /// <summary>
    /// Occurs when the underlying WebSocket receive loop terminates unexpectedly.
    /// </summary>
    public event EventHandler<ObsDisconnectedEventArgs>? Disconnected;

    /// <summary>
    /// Gets a value indicating whether the WebSocket is currently open and identified.
    /// </summary>
    public bool IsConnected =>
        Volatile.Read(ref this._disposed) == 0
        && this._webSocket.State == WebSocketState.Open
        && this._identifiedTcs?.Task.IsCompletedSuccessfully == true;

    /// <summary>
    /// Computes the obs-websocket v5 authentication response string from <paramref name="password"/>, <paramref name="salt"/>, and <paramref name="challenge"/>.
    /// </summary>
    /// <param name="password">The configured OBS WebSocket password.</param>
    /// <param name="salt">The server-supplied authentication salt from <c>Op 0 Hello</c>.</param>
    /// <param name="challenge">The server-supplied authentication challenge from <c>Op 0 Hello</c>.</param>
    /// <returns>The Base64-encoded SHA-256 authentication token sent in <c>Op 1 Identify</c>.</returns>
    public static string ComputeAuthenticationSecret(string password, string salt, string challenge)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentException.ThrowIfNullOrEmpty(salt);
        ArgumentException.ThrowIfNullOrEmpty(challenge);

        byte[] secretHash = SHA256.HashData(Encoding.UTF8.GetBytes(password + salt));
        string base64Secret = Convert.ToBase64String(secretHash);
        byte[] authHash = SHA256.HashData(Encoding.UTF8.GetBytes(base64Secret + challenge));
        return Convert.ToBase64String(authHash);
    }

    /// <summary>
    /// Builds the WebSocket endpoint <see cref="Uri"/> for the specified host, port, and TLS flag.
    /// </summary>
    /// <param name="host">The OBS WebSocket host or IP address.</param>
    /// <param name="port">The OBS WebSocket TCP port.</param>
    /// <param name="useTls">Whether <c>wss://</c> TLS transport is enabled.</param>
    /// <returns>The constructed WebSocket <see cref="Uri"/>.</returns>
    public static Uri BuildWebSocketUri(string host, int port, bool useTls)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        UriBuilder builder = new()
        {
            Scheme = useTls ? "wss" : "ws",
            Host = host.Trim(),
            Port = port,
        };
        return builder.Uri;
    }

    /// <summary>
    /// Connects to an obs-websocket v5 server and completes the <c>Hello</c>/<c>Identify</c>/<c>Identified</c> handshake.
    /// </summary>
    /// <param name="uri">The WebSocket endpoint URI.</param>
    /// <param name="password">Optional OBS WebSocket password when authentication is enabled.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> that completes once <c>Op 2 Identified</c> is received.</returns>
    public async Task ConnectAsync(
        Uri uri,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        this._identifiedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        this._receiveCts = new CancellationTokenSource();

        await this._webSocket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
        this._receiveTask = Task.Run(() => this.ReceiveLoopAsync(password, this._receiveCts.Token), CancellationToken.None);

        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_defaultRequestTimeout);
        _ = await this._identifiedTcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Switches the active OBS Studio program scene via <c>SetCurrentProgramScene</c>.
    /// </summary>
    /// <param name="sceneName">The target scene name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous request.</returns>
    public async Task SwitchSceneAsync(string sceneName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sceneName);

        _ = await this.SendRequestAsync(
            "SetCurrentProgramScene",
            new { sceneName = sceneName.Trim() },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets or toggles visibility of a source within a scene.
    /// </summary>
    /// <param name="sceneName">The scene containing the source.</param>
    /// <param name="sourceName">The source name.</param>
    /// <param name="enabled">Desired visibility state, or <see langword="null"/> to query and toggle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resulting scene item visibility state.</returns>
    public async Task<bool> SetSourceVisibilityAsync(
        string sceneName,
        string sourceName,
        bool? enabled,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sceneName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);

        string trimmedScene = sceneName.Trim();
        string trimmedSource = sourceName.Trim();

        ObsRequestResponsePayload idResponse = await this.SendRequestAsync(
            "GetSceneItemId",
            new { sceneName = trimmedScene, sourceName = trimmedSource },
            cancellationToken).ConfigureAwait(false);

        long sceneItemId = ExtractRequiredInt64(idResponse.ResponseData, "sceneItemId", "GetSceneItemId");
        this._sceneItemSourceCache[(trimmedScene, sceneItemId)] = trimmedSource;

        bool targetEnabled;
        if (enabled.HasValue)
        {
            targetEnabled = enabled.Value;
        }
        else
        {
            ObsRequestResponsePayload enabledResponse = await this.SendRequestAsync(
                "GetSceneItemEnabled",
                new { sceneName = trimmedScene, sceneItemId },
                cancellationToken).ConfigureAwait(false);
            bool currentlyEnabled = ExtractRequiredBoolean(enabledResponse.ResponseData, "sceneItemEnabled", "GetSceneItemEnabled");
            targetEnabled = !currentlyEnabled;
        }

        _ = await this.SendRequestAsync(
            "SetSceneItemEnabled",
            new { sceneName = trimmedScene, sceneItemId, sceneItemEnabled = targetEnabled },
            cancellationToken).ConfigureAwait(false);

        return targetEnabled;
    }

    /// <summary>
    /// Triggers a named OBS Studio hotkey via <c>TriggerHotkeyByName</c>.
    /// </summary>
    /// <param name="hotkeyName">The OBS hotkey identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous request.</returns>
    public async Task TriggerHotkeyAsync(string hotkeyName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hotkeyName);

        _ = await this.SendRequestAsync(
            "TriggerHotkeyByName",
            new { hotkeyName = hotkeyName.Trim() },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates the <c>text</c> property on an OBS text input via <c>SetInputSettings</c> with <c>overlay: true</c>.
    /// </summary>
    /// <param name="inputName">The OBS input name.</param>
    /// <param name="text">The text value to set.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous request.</returns>
    public async Task SetTextGdiAsync(string inputName, string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputName);
        ArgumentNullException.ThrowIfNull(text);

        _ = await this.SendRequestAsync(
            "SetInputSettings",
            new
            {
                inputName = inputName.Trim(),
                inputSettings = new { text },
                overlay = true,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Queries <c>GetSceneItemList</c> for <paramref name="sceneName"/> and populates the local scene-item source name cache.
    /// </summary>
    /// <param name="sceneName">The scene name.</param>
    /// <param name="sceneItemId">The numeric OBS scene item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved source name for <paramref name="sceneItemId"/> if found; otherwise, <see langword="null"/>.</returns>
    internal async Task<string?> TryResolveSceneItemSourceNameAsync(
        string sceneName,
        long sceneItemId,
        CancellationToken cancellationToken = default)
    {
        if (this._sceneItemSourceCache.TryGetValue((sceneName, sceneItemId), out string? cached))
        {
            return cached;
        }

        if (!this.IsConnected || string.IsNullOrWhiteSpace(sceneName))
        {
            return null;
        }

        ObsRequestResponsePayload response = await this.SendRequestAsync(
            "GetSceneItemList",
            new { sceneName },
            cancellationToken).ConfigureAwait(false);

        if (response.ResponseData is not JsonElement data
            || data.ValueKind != JsonValueKind.Object
            || !TryGetPropertyIgnoreCase(data, "sceneItems", out JsonElement itemsElement)
            || itemsElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? matched = null;
        foreach (JsonElement item in itemsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (TryGetPropertyIgnoreCase(item, "sceneItemId", out JsonElement idElem)
                && idElem.TryGetInt64(out long itemId)
                && TryGetPropertyIgnoreCase(item, "sourceName", out JsonElement nameElem)
                && nameElem.ValueKind == JsonValueKind.String)
            {
                string? sourceName = nameElem.GetString();
                if (!string.IsNullOrWhiteSpace(sourceName))
                {
                    this._sceneItemSourceCache[(sceneName, itemId)] = sourceName;
                    if (itemId == sceneItemId)
                    {
                        matched = sourceName;
                    }
                }
            }
        }

        return matched;
    }

    /// <summary>
    /// Gracefully closes the WebSocket connection if currently open.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous close operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Close handshake failures during teardown must not prevent resource disposal.")]
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (this._receiveCts is not null)
        {
            await this._receiveCts.CancelAsync().ConfigureAwait(false);
        }

        if (this._webSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await this._webSocket
                    .CloseAsync(WebSocketCloseStatus.NormalClosure, "Client disconnecting", cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        if (this._receiveTask is not null)
        {
            try
            {
                await this._receiveTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        this.FailPendingWaiters(new ObjectDisposedException(nameof(ObsWebSocketClient)));
        this._receiveCts?.Dispose();
        this._webSocket.Dispose();
        this._sendLock.Dispose();
    }

    /// <summary>
    /// Sends an obs-websocket <c>Op 6 Request</c> and awaits the correlated <c>Op 7 RequestResponse</c>.
    /// </summary>
    private async Task<ObsRequestResponsePayload> SendRequestAsync(
        string requestType,
        object requestData,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        if (!this.IsConnected)
        {
            throw new InvalidOperationException("OBS WebSocket client is not connected and identified.");
        }

        string requestId = Guid.NewGuid().ToString("N");
        TaskCompletionSource<ObsRequestResponsePayload> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._pendingRequests[requestId] = tcs;

        try
        {
            object envelope = new
            {
                op = _opRequest,
                d = new
                {
                    requestType,
                    requestId,
                    requestData,
                },
            };

            await this.SendJsonAsync(envelope, cancellationToken).ConfigureAwait(false);

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_defaultRequestTimeout);
            ObsRequestResponsePayload response = await tcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);

            return !response.Succeeded ? throw new ObsWebSocketRequestException(requestType, response.StatusCode, response.Comment) : response;
        }
        finally
        {
            _ = this._pendingRequests.TryRemove(requestId, out _);
        }
    }

    /// <summary>
    /// Serializes <paramref name="payload"/> as UTF-8 JSON and sends it as a single WebSocket text message.
    /// </summary>
    private async Task SendJsonAsync(object payload, CancellationToken cancellationToken)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, _jsonOptions);
        await this._sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this._webSocket
                .SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _ = this._sendLock.Release();
        }
    }

    /// <summary>
    /// Background receive loop reading complete obs-websocket v5 JSON frames until closed or canceled.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Receive loop captures all terminal transport/protocol errors to transition connection state and trigger reconnect.")]
    private async Task ReceiveLoopAsync(string? password, CancellationToken cancellationToken)
    {
        Exception? terminalError = null;
        byte[] buffer = new byte[8192];

        try
        {
            using MemoryStream frameStream = new();
            while (!cancellationToken.IsCancellationRequested && this._webSocket.State == WebSocketState.Open)
            {
                frameStream.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await this._webSocket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        string closeReason = string.IsNullOrWhiteSpace(this._webSocket.CloseStatusDescription)
                            ? $"OBS WebSocket closed ({this._webSocket.CloseStatus})."
                            : $"OBS WebSocket closed ({this._webSocket.CloseStatus}): {this._webSocket.CloseStatusDescription}";
                        throw new WebSocketException(closeReason);
                    }

                    if (result.Count > 0)
                    {
                        await frameStream.WriteAsync(buffer.AsMemory(0, result.Count), cancellationToken).ConfigureAwait(false);
                    }
                }
                while (!result.EndOfMessage);

                if (frameStream.Length == 0 || result.MessageType != WebSocketMessageType.Text)
                {
                    continue;
                }

                await this.HandleMessageAsync(frameStream.GetBuffer().AsMemory(0, (int)frameStream.Length), password, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            terminalError = ex;
        }
        finally
        {
            this.FailPendingWaiters(terminalError ?? new WebSocketException("OBS WebSocket connection closed."));
            if (!cancellationToken.IsCancellationRequested)
            {
                this.Disconnected?.Invoke(this, new ObsDisconnectedEventArgs(terminalError));
            }
        }
    }

    /// <summary>
    /// Parses and dispatches a single obs-websocket v5 JSON envelope.
    /// </summary>
    private async Task HandleMessageAsync(
        ReadOnlyMemory<byte> utf8Json,
        string? password,
        CancellationToken cancellationToken)
    {
        using JsonDocument doc = JsonDocument.Parse(utf8Json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !TryGetPropertyIgnoreCase(root, "op", out JsonElement opElement)
            || !opElement.TryGetInt32(out int opCode))
        {
            return;
        }

        _ = TryGetPropertyIgnoreCase(root, "d", out JsonElement dataElement);

        switch (opCode)
        {
            case _opHello:
                await this.HandleHelloAsync(dataElement, password, cancellationToken).ConfigureAwait(false);
                break;

            case _opIdentified:
                _ = this._identifiedTcs?.TrySetResult(true);
                break;

            case _opEvent:
                this.HandleEvent(dataElement);
                break;

            case _opRequestResponse:
                this.HandleRequestResponse(dataElement);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Responds to <c>Op 0 Hello</c> with <c>Op 1 Identify</c>, including SHA-256 authentication when challenged.
    /// </summary>
    private async Task HandleHelloAsync(
        JsonElement helloData,
        string? password,
        CancellationToken cancellationToken)
    {
        int rpcVersion = 1;
        if (helloData.ValueKind == JsonValueKind.Object
            && TryGetPropertyIgnoreCase(helloData, "rpcVersion", out JsonElement rpcElem)
            && rpcElem.TryGetInt32(out int parsedRpcVersion)
            && parsedRpcVersion > 0)
        {
            rpcVersion = parsedRpcVersion;
        }

        string? authenticationToken = null;
        if (helloData.ValueKind == JsonValueKind.Object
            && TryGetPropertyIgnoreCase(helloData, "authentication", out JsonElement authElem)
            && authElem.ValueKind == JsonValueKind.Object
            && TryGetPropertyIgnoreCase(authElem, "challenge", out JsonElement challengeElem)
            && TryGetPropertyIgnoreCase(authElem, "salt", out JsonElement saltElem))
        {
            string? challenge = challengeElem.GetString();
            string? salt = saltElem.GetString();
            if (!string.IsNullOrEmpty(challenge) && !string.IsNullOrEmpty(salt))
            {
                authenticationToken = ComputeAuthenticationSecret(password ?? string.Empty, salt, challenge);
            }
        }

        object identifyPayload = authenticationToken is null
            ? new
            {
                op = _opIdentify,
                d = new
                {
                    rpcVersion,
                    eventSubscriptions = _scenesAndSceneItemsSubscription,
                },
            }
            : new
            {
                op = _opIdentify,
                d = new
                {
                    rpcVersion,
                    authentication = authenticationToken,
                    eventSubscriptions = _scenesAndSceneItemsSubscription,
                },
            };

        await this.SendJsonAsync(identifyPayload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Dispatches <c>Op 5 Event</c> payloads for <c>CurrentProgramSceneChanged</c> and <c>SceneItemEnableStateChanged</c>.
    /// </summary>
    private void HandleEvent(JsonElement eventDataEnvelope)
    {
        if (eventDataEnvelope.ValueKind != JsonValueKind.Object
            || !TryGetPropertyIgnoreCase(eventDataEnvelope, "eventType", out JsonElement typeElement)
            || typeElement.ValueKind != JsonValueKind.String)
        {
            return;
        }

        string? eventType = typeElement.GetString();
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return;
        }

        _ = TryGetPropertyIgnoreCase(eventDataEnvelope, "eventData", out JsonElement eventData);
        if (eventData.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (string.Equals(eventType, "CurrentProgramSceneChanged", StringComparison.Ordinal))
        {
            if (TryGetPropertyIgnoreCase(eventData, "sceneName", out JsonElement sceneElem)
                && sceneElem.ValueKind == JsonValueKind.String)
            {
                string? sceneName = sceneElem.GetString();
                if (!string.IsNullOrWhiteSpace(sceneName))
                {
                    this.SceneChanged?.Invoke(this, new ObsSceneChangedEventArgs(sceneName));
                }
            }
        }
        else if (string.Equals(eventType, "SceneItemEnableStateChanged", StringComparison.Ordinal))
        {
            string sceneName = TryGetPropertyIgnoreCase(eventData, "sceneName", out JsonElement sceneElem)
                && sceneElem.ValueKind == JsonValueKind.String
                ? sceneElem.GetString() ?? string.Empty
                : string.Empty;

            long sceneItemId = TryGetPropertyIgnoreCase(eventData, "sceneItemId", out JsonElement idElem)
                && idElem.TryGetInt64(out long parsedId)
                ? parsedId
                : 0L;

            bool isEnabled = TryGetPropertyIgnoreCase(eventData, "sceneItemEnabled", out JsonElement enabledElem)
                && enabledElem.ValueKind is JsonValueKind.True or JsonValueKind.False
                && enabledElem.GetBoolean();

            string? sourceName = TryGetPropertyIgnoreCase(eventData, "sourceName", out JsonElement sourceElem)
                && sourceElem.ValueKind == JsonValueKind.String
                ? sourceElem.GetString()
                : null;

            if (!string.IsNullOrWhiteSpace(sourceName) && !string.IsNullOrWhiteSpace(sceneName) && sceneItemId > 0)
            {
                this._sceneItemSourceCache[(sceneName, sceneItemId)] = sourceName;
            }
            else if (string.IsNullOrWhiteSpace(sourceName)
                && !string.IsNullOrWhiteSpace(sceneName)
                && sceneItemId > 0
                && this._sceneItemSourceCache.TryGetValue((sceneName, sceneItemId), out string? cachedSource))
            {
                sourceName = cachedSource;
            }

            this.SourceVisibilityChanged?.Invoke(this, new ObsSourceVisibilityChangedEventArgs(
                sceneName,
                sceneItemId,
                sourceName,
                isEnabled));
        }
    }

    /// <summary>
    /// Resolves the awaiting <c>Op 6 Request</c> completion source when <c>Op 7 RequestResponse</c> arrives.
    /// </summary>
    private void HandleRequestResponse(JsonElement responseEnvelope)
    {
        if (responseEnvelope.ValueKind != JsonValueKind.Object
            || !TryGetPropertyIgnoreCase(responseEnvelope, "requestId", out JsonElement idElement)
            || idElement.ValueKind != JsonValueKind.String)
        {
            return;
        }

        string? requestId = idElement.GetString();
        if (string.IsNullOrWhiteSpace(requestId)
            || !this._pendingRequests.TryRemove(requestId, out TaskCompletionSource<ObsRequestResponsePayload>? tcs))
        {
            return;
        }

        bool succeeded = true;
        int statusCode = 100;
        string? comment = null;

        if (TryGetPropertyIgnoreCase(responseEnvelope, "requestStatus", out JsonElement statusElement)
            && statusElement.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(statusElement, "result", out JsonElement resultElement)
                && resultElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                succeeded = resultElement.GetBoolean();
            }

            if (TryGetPropertyIgnoreCase(statusElement, "code", out JsonElement codeElement)
                && codeElement.TryGetInt32(out int parsedCode))
            {
                statusCode = parsedCode;
            }

            if (TryGetPropertyIgnoreCase(statusElement, "comment", out JsonElement commentElement)
                && commentElement.ValueKind == JsonValueKind.String)
            {
                comment = commentElement.GetString();
            }
        }

        JsonElement? clonedData = TryGetPropertyIgnoreCase(responseEnvelope, "responseData", out JsonElement dataElement)
            ? dataElement.Clone()
            : null;

        _ = tcs.TrySetResult(new ObsRequestResponsePayload(succeeded, statusCode, comment, clonedData));
    }

    /// <summary>
    /// Completes any pending handshake or request completion sources with <paramref name="error"/>.
    /// </summary>
    private void FailPendingWaiters(Exception error)
    {
        _ = this._identifiedTcs?.TrySetException(error);

        foreach (KeyValuePair<string, TaskCompletionSource<ObsRequestResponsePayload>> entry in this._pendingRequests)
        {
            if (this._pendingRequests.TryRemove(entry.Key, out TaskCompletionSource<ObsRequestResponsePayload>? tcs))
            {
                _ = tcs.TrySetException(error);
            }
        }
    }

    /// <summary>
    /// Attempts to read a JSON object property case-insensitively.
    /// </summary>
    private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(propertyName, out value))
            {
                return true;
            }

            foreach (JsonProperty prop in element.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Extracts a required 64-bit integer property from a JSON response object.
    /// </summary>
    private static long ExtractRequiredInt64(JsonElement? data, string propertyName, string requestType) => data is JsonElement element
            && TryGetPropertyIgnoreCase(element, propertyName, out JsonElement value)
            && value.TryGetInt64(out long parsed)
            ? parsed
            : throw new ObsWebSocketRequestException(requestType, 0, $"Missing numeric '{propertyName}' in OBS response.");

    /// <summary>
    /// Extracts a required boolean property from a JSON response object.
    /// </summary>
    private static bool ExtractRequiredBoolean(JsonElement? data, string propertyName, string requestType) => data is JsonElement element
            && TryGetPropertyIgnoreCase(element, propertyName, out JsonElement value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw new ObsWebSocketRequestException(requestType, 0, $"Missing boolean '{propertyName}' in OBS response.");

    /// <summary>
    /// Represents a parsed <c>Op 7 RequestResponse</c> payload.
    /// </summary>
    /// <param name="Succeeded">Whether OBS reported <c>requestStatus.result == true</c>.</param>
    /// <param name="StatusCode">The obs-websocket v5 status code.</param>
    /// <param name="Comment">Optional diagnostic comment.</param>
    /// <param name="ResponseData">Cloned response JSON object, if present.</param>
    private sealed record ObsRequestResponsePayload(
        bool Succeeded,
        int StatusCode,
        string? Comment,
        JsonElement? ResponseData);
}
