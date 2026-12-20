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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Obs;

/// <summary>
/// Manages per-workspace OBS WebSocket v5 client lifecycles, <see cref="TimeProvider"/>-driven reconnect backoff,
/// outbound requests, and inbound <c>obs.scene_changed</c> / <c>obs.source_visibility_changed</c> trigger dispatch.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ObsWebSocketConnectionManager"/> class.
/// </remarks>
/// <param name="connectionStore">Optional OBS connection store.</param>
/// <param name="triggerDispatcher">Optional Action Block trigger dispatcher.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class ObsWebSocketConnectionManager(
    IObsConnectionStore? connectionStore = null,
    IActionBlockTriggerDispatcher? triggerDispatcher = null,
    TimeProvider? timeProvider = null,
    ILogger<ObsWebSocketConnectionManager>? logger = null) : BackgroundService, IObsWebSocketService
{
    /// <summary>
    /// Initial reconnect delay after an unexpected disconnect.
    /// </summary>
    private static readonly TimeSpan _initialReconnectDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Maximum exponential reconnect backoff delay.
    /// </summary>
    private static readonly TimeSpan _maxReconnectDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Optional OBS connection persistence store.
    /// </summary>
    private readonly IObsConnectionStore? _connectionStore = connectionStore;

    /// <summary>
    /// Optional Action Block trigger dispatcher for inbound OBS events.
    /// </summary>
    private readonly IActionBlockTriggerDispatcher? _triggerDispatcher = triggerDispatcher;

    /// <summary>
    /// Time provider driving reconnect backoff and status timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger instance for OBS connection lifecycle and event dispatch diagnostics.
    /// </summary>
    private readonly ILogger<ObsWebSocketConnectionManager> _logger = logger ?? NullLogger<ObsWebSocketConnectionManager>.Instance;

    /// <summary>
    /// Per-workspace active client state, status snapshot, and reconnect control.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceConnectionSlot> _slots = new();

    /// <summary>
    /// Cancellation token source canceled when the hosted service stops or is disposed.
    /// </summary>
    private CancellationTokenSource _shutdownCts = new();

    /// <summary>
    /// Non-zero once <see cref="Dispose"/> has begun executing.
    /// </summary>
    private int _disposed;

    /// <inheritdoc/>
    public ObsConnectionStatus GetStatus(Guid workspaceId) =>
        this._slots.TryGetValue(workspaceId, out WorkspaceConnectionSlot? slot)
            ? slot.Status
            : new ObsConnectionStatus(
                workspaceId,
                ObsConnectionState.Disconnected,
                "127.0.0.1",
                4455,
                UseTls: false,
                UpdatedAtUtc: this._timeProvider.GetUtcNow());

    /// <inheritdoc/>
    public async Task ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (this._connectionStore is null)
        {
            throw new InvalidOperationException("OBS connection store is not available.");
        }

        WorkspaceObsConnection config = await this._connectionStore
            .GetByWorkspaceAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No OBS WebSocket connection is configured for workspace '{workspaceId}'.");

        string? password = await this._connectionStore
            .GetDecryptedPasswordAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        await this.ConnectWithConfigAsync(config, password, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Connects a workspace directly using explicit <paramref name="config"/> and optional <paramref name="plaintextPassword"/>.
    /// </summary>
    /// <param name="config">The OBS connection configuration.</param>
    /// <param name="plaintextPassword">Optional plaintext password for obs-websocket v5 authentication.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous connection operation.</returns>
    public async Task ConnectWithConfigAsync(
        WorkspaceObsConnection config,
        string? plaintextPassword = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        WorkspaceConnectionSlot slot = this._slots.GetOrAdd(
            config.WorkspaceId,
            id => new WorkspaceConnectionSlot(id, this._timeProvider.GetUtcNow()));

        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await slot.CancelReconnectAndCloseClientAsync().ConfigureAwait(false);
            slot.Config = config;
            slot.PlaintextPassword = plaintextPassword;
            slot.ExplicitlyDisconnected = false;

            await this.EstablishClientLockedAsync(slot, config, plaintextPassword, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = slot.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (!this._slots.TryGetValue(workspaceId, out WorkspaceConnectionSlot? slot))
        {
            return;
        }

        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            slot.ExplicitlyDisconnected = true;
            await slot.CancelReconnectAndCloseClientAsync().ConfigureAwait(false);
            slot.Status = slot.Status with
            {
                State = ObsConnectionState.Disconnected,
                LastError = null,
                ConnectedAtUtc = null,
                UpdatedAtUtc = this._timeProvider.GetUtcNow(),
            };
        }
        finally
        {
            _ = slot.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public Task SwitchSceneAsync(Guid workspaceId, string sceneName, CancellationToken cancellationToken = default)
    {
        ObsWebSocketClient client = this.GetConnectedClient(workspaceId);
        return client.SwitchSceneAsync(sceneName, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> SetSourceVisibilityAsync(
        Guid workspaceId,
        string sceneName,
        string sourceName,
        bool? enabled,
        CancellationToken cancellationToken = default)
    {
        ObsWebSocketClient client = this.GetConnectedClient(workspaceId);
        return client.SetSourceVisibilityAsync(sceneName, sourceName, enabled, cancellationToken);
    }

    /// <inheritdoc/>
    public Task TriggerHotkeyAsync(Guid workspaceId, string hotkeyName, CancellationToken cancellationToken = default)
    {
        ObsWebSocketClient client = this.GetConnectedClient(workspaceId);
        return client.TriggerHotkeyAsync(hotkeyName, cancellationToken);
    }

    /// <inheritdoc/>
    public Task SetTextGdiAsync(Guid workspaceId, string inputName, string text, CancellationToken cancellationToken = default)
    {
        ObsWebSocketClient client = this.GetConnectedClient(workspaceId);
        return client.SetTextGdiAsync(inputName, text, cancellationToken);
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hosted startup must isolate individual workspace OBS connection failures.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (this._shutdownCts.IsCancellationRequested)
        {
            this._shutdownCts.Dispose();
            this._shutdownCts = new CancellationTokenSource();
        }

        using CancellationTokenRegistration registration = stoppingToken.Register(
            static state => ((CancellationTokenSource)state!).Cancel(),
            this._shutdownCts);

        if (this._connectionStore is not null)
        {
            IReadOnlyList<WorkspaceObsConnection> enabledConnections = await this._connectionStore
                .GetAllEnabledAsync(stoppingToken)
                .ConfigureAwait(false);

            foreach (WorkspaceObsConnection connection in enabledConnections)
            {
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    string? password = await this._connectionStore
                        .GetDecryptedPasswordAsync(connection.WorkspaceId, stoppingToken)
                        .ConfigureAwait(false);
                    await this.ConnectWithConfigAsync(connection, password, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogConnectFailed(this._logger, connection.WorkspaceId, ex);
                    if (connection.AutoReconnect && this._slots.TryGetValue(connection.WorkspaceId, out WorkspaceConnectionSlot? slot))
                    {
                        this.ScheduleReconnect(slot);
                    }
                }
            }
        }

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref this._disposed) == 0)
        {
            try
            {
                await this._shutdownCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        foreach (WorkspaceConnectionSlot slot in this._slots.Values)
        {
            await slot.CancelReconnectAndCloseClientAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        try
        {
            this._shutdownCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        foreach (WorkspaceConnectionSlot slot in this._slots.Values)
        {
            slot.DisposeSync();
        }

        this._shutdownCts.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Logs a warning when connecting to OBS WebSocket fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "OBS WebSocket connection failed for workspace {WorkspaceId}.")]
    private static partial void LogConnectFailed(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Logs an error when dispatching an inbound OBS trigger event fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch OBS trigger event {TriggerId} for workspace {WorkspaceId}.")]
    private static partial void LogTriggerDispatchFailed(ILogger logger, Guid workspaceId, string triggerId, Exception exception);

    /// <summary>
    /// Returns the active connected <see cref="ObsWebSocketClient"/> for <paramref name="workspaceId"/> or throws <see cref="InvalidOperationException"/>.
    /// </summary>
    private ObsWebSocketClient GetConnectedClient(Guid workspaceId) => !this._slots.TryGetValue(workspaceId, out WorkspaceConnectionSlot? slot)
            || slot.Client is not { IsConnected: true } client
            ? throw new InvalidOperationException($"OBS WebSocket is not connected for workspace '{workspaceId}'.")
            : client;

    /// <summary>
    /// Creates and identifies an <see cref="ObsWebSocketClient"/> while holding <paramref name="slot"/>'s gate.
    /// </summary>
    private async Task EstablishClientLockedAsync(
        WorkspaceConnectionSlot slot,
        WorkspaceObsConnection config,
        string? plaintextPassword,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        slot.Status = new ObsConnectionStatus(
            config.WorkspaceId,
            ObsConnectionState.Connecting,
            config.Host,
            config.Port,
            config.UseTls,
            slot.CurrentSceneName,
            LastError: null,
            ConnectedAtUtc: null,
            UpdatedAtUtc: now);

        ObsWebSocketClient client = new();
        client.SceneChanged += (_, evt) => this.OnClientSceneChanged(slot, evt);
        client.SourceVisibilityChanged += (_, evt) => this.OnClientSourceVisibilityChanged(slot, client, evt);
        client.Disconnected += (_, args) => this.OnClientDisconnected(slot, client, args.Error);

        Uri endpointUri = ObsWebSocketClient.BuildWebSocketUri(config.Host, config.Port, config.UseTls);
        try
        {
            await client.ConnectAsync(endpointUri, plaintextPassword, cancellationToken).ConfigureAwait(false);
            slot.Client = client;
            DateTimeOffset connectedAt = this._timeProvider.GetUtcNow();
            slot.Status = new ObsConnectionStatus(
                config.WorkspaceId,
                ObsConnectionState.Connected,
                config.Host,
                config.Port,
                config.UseTls,
                slot.CurrentSceneName,
                LastError: null,
                ConnectedAtUtc: connectedAt,
                UpdatedAtUtc: connectedAt);
        }
        catch (Exception ex)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            slot.Status = new ObsConnectionStatus(
                config.WorkspaceId,
                ObsConnectionState.Failed,
                config.Host,
                config.Port,
                config.UseTls,
                slot.CurrentSceneName,
                LastError: ex.Message,
                ConnectedAtUtc: null,
                UpdatedAtUtc: this._timeProvider.GetUtcNow());
            throw;
        }
    }

    /// <summary>
    /// Handles <c>CurrentProgramSceneChanged</c> by tracking previous scene and dispatching <see cref="BuiltInTriggerIds.ObsSceneChanged"/>.
    /// </summary>
    private void OnClientSceneChanged(WorkspaceConnectionSlot slot, ObsSceneChangedEventArgs evt)
    {
        string previousScene = slot.CurrentSceneName ?? string.Empty;
        slot.CurrentSceneName = evt.SceneName;
        slot.Status = slot.Status with
        {
            CurrentSceneName = evt.SceneName,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };

        if (this._triggerDispatcher is null)
        {
            return;
        }

        Dictionary<string, string> payload = new(StringComparer.OrdinalIgnoreCase)
        {
            ["scene_name"] = evt.SceneName,
            ["previous_scene_name"] = previousScene,
        };

        this.DispatchTriggerInBackground(
            slot.WorkspaceId,
            BuiltInTriggerIds.ObsSceneChanged,
            payload);
    }

    /// <summary>
    /// Handles <c>SceneItemEnableStateChanged</c> by resolving the source name if needed and dispatching <see cref="BuiltInTriggerIds.ObsSourceVisibilityChanged"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background source-name enrichment and trigger dispatch must not crash the WebSocket receive thread.")]
    private void OnClientSourceVisibilityChanged(
        WorkspaceConnectionSlot slot,
        ObsWebSocketClient client,
        ObsSourceVisibilityChangedEventArgs evt)
    {
        if (this._triggerDispatcher is null)
        {
            return;
        }

        CancellationToken shutdownToken = this._shutdownCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                string resolvedSourceName = evt.SourceName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(resolvedSourceName)
                    && !string.IsNullOrWhiteSpace(evt.SceneName)
                    && evt.SceneItemId > 0)
                {
                    try
                    {
                        using CancellationTokenSource resolveCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
                        resolveCts.CancelAfter(TimeSpan.FromSeconds(2));
                        resolvedSourceName = await client
                            .TryResolveSceneItemSourceNameAsync(evt.SceneName, evt.SceneItemId, resolveCts.Token)
                            .ConfigureAwait(false) ?? string.Empty;
                    }
                    catch (Exception)
                    {
                        resolvedSourceName = string.Empty;
                    }
                }

                Dictionary<string, string> payload = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["scene_name"] = evt.SceneName,
                    ["scene_item_id"] = evt.SceneItemId.ToString(CultureInfo.InvariantCulture),
                    ["source_name"] = resolvedSourceName,
                    ["is_enabled"] = evt.IsEnabled ? "true" : "false",
                };

                _ = await this._triggerDispatcher.DispatchEventTriggerAsync(
                    new ActionBlockTriggerEvent(
                        slot.WorkspaceId,
                        BuiltInTriggerIds.ObsSourceVisibilityChanged,
                        PlatformId: "obs",
                        ChannelId: string.Empty,
                        ChannelName: string.Empty,
                        ActorIdentity: null,
                        Message: null,
                        Payload: payload),
                    shutdownToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                LogTriggerDispatchFailed(this._logger, slot.WorkspaceId, BuiltInTriggerIds.ObsSourceVisibilityChanged, ex);
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Dispatches an Action Block trigger event off the WebSocket receive thread so action handlers can safely send OBS requests.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background trigger dispatch must log failures without faulting the WebSocket receive loop.")]
    private void DispatchTriggerInBackground(
        Guid workspaceId,
        string triggerId,
        IReadOnlyDictionary<string, string> payload)
    {
        if (this._triggerDispatcher is null)
        {
            return;
        }

        CancellationToken shutdownToken = this._shutdownCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                _ = await this._triggerDispatcher.DispatchEventTriggerAsync(
                    new ActionBlockTriggerEvent(
                        workspaceId,
                        triggerId,
                        PlatformId: "obs",
                        ChannelId: string.Empty,
                        ChannelName: string.Empty,
                        ActorIdentity: null,
                        Message: null,
                        Payload: payload),
                    shutdownToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                LogTriggerDispatchFailed(this._logger, workspaceId, triggerId, ex);
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Handles unexpected disconnection of an active <see cref="ObsWebSocketClient"/> and initiates <see cref="TimeProvider"/>-driven reconnect backoff if enabled.
    /// </summary>
    private void OnClientDisconnected(WorkspaceConnectionSlot slot, ObsWebSocketClient client, Exception? error)
    {
        if (!ReferenceEquals(slot.Client, client) || slot.ExplicitlyDisconnected || this._shutdownCts.IsCancellationRequested)
        {
            return;
        }

        slot.Status = slot.Status with
        {
            State = slot.Config?.AutoReconnect == true ? ObsConnectionState.Reconnecting : ObsConnectionState.Disconnected,
            LastError = error?.Message,
            ConnectedAtUtc = null,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };

        if (slot.Config?.AutoReconnect == true)
        {
            this.ScheduleReconnect(slot);
        }
    }

    /// <summary>
    /// Starts an exponential backoff reconnect loop for <paramref name="slot"/> driven by <see cref="_timeProvider"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Reconnect loop retries across transient network and OBS restart failures.")]
    private void ScheduleReconnect(WorkspaceConnectionSlot slot)
    {
        CancellationTokenSource reconnectCts = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token);
        CancellationTokenSource? prior = Interlocked.Exchange(ref slot.ReconnectCts, reconnectCts);
        prior?.Cancel();
        prior?.Dispose();

        CancellationToken token = reconnectCts.Token;
        _ = Task.Run(async () =>
        {
            TimeSpan delay = _initialReconnectDelay;
            while (!token.IsCancellationRequested && !slot.ExplicitlyDisconnected)
            {
                try
                {
                    await Task.Delay(delay, this._timeProvider, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                await slot.Gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (slot.ExplicitlyDisconnected || slot.Config is null || token.IsCancellationRequested)
                    {
                        break;
                    }

                    if (slot.Client is { IsConnected: true })
                    {
                        break;
                    }

                    if (slot.Client is not null)
                    {
                        await slot.Client.DisposeAsync().ConfigureAwait(false);
                        slot.Client = null;
                    }

                    await this.EstablishClientLockedAsync(slot, slot.Config, slot.PlaintextPassword, token).ConfigureAwait(false);
                    break;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogConnectFailed(this._logger, slot.WorkspaceId, ex);
                    slot.Status = slot.Status with
                    {
                        State = ObsConnectionState.Reconnecting,
                        LastError = ex.Message,
                        ConnectedAtUtc = null,
                        UpdatedAtUtc = this._timeProvider.GetUtcNow(),
                    };
                }
                finally
                {
                    _ = slot.Gate.Release();
                }

                long nextSeconds = Math.Min((long)_maxReconnectDelay.TotalSeconds, (long)delay.TotalSeconds * 2);
                delay = TimeSpan.FromSeconds(nextSeconds);
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Mutable per-workspace OBS WebSocket connection slot.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="createdAtUtc">Initial status timestamp.</param>
    private sealed class WorkspaceConnectionSlot(Guid workspaceId, DateTimeOffset createdAtUtc)
    {
        /// <summary>Gets the workspace identifier.</summary>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <summary>Gets the gate serializing connect, disconnect, and reconnect transitions.</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>Gets or sets the active client instance.</summary>
        public ObsWebSocketClient? Client { get; set; }

        /// <summary>Gets or sets the latest connection configuration.</summary>
        public WorkspaceObsConnection? Config { get; set; }

        /// <summary>Gets or sets the decrypted password held in memory for reconnect attempts.</summary>
        public string? PlaintextPassword { get; set; }

        /// <summary>Gets or sets the last known program scene name.</summary>
        public string? CurrentSceneName { get; set; }

        /// <summary>Gets or sets a value indicating whether the user explicitly requested disconnection.</summary>
        public bool ExplicitlyDisconnected { get; set; }

        /// <summary>Gets or sets the current status snapshot.</summary>
        public ObsConnectionStatus Status { get; set; } = new(
            workspaceId,
            ObsConnectionState.Disconnected,
            "127.0.0.1",
            4455,
            UseTls: false,
            UpdatedAtUtc: createdAtUtc);

        /// <summary>Holds the cancellation source for any active reconnect loop.</summary>
        public CancellationTokenSource? ReconnectCts;

        /// <summary>Cancels any pending reconnect loop and closes the active client asynchronously.</summary>
        public async Task CancelReconnectAndCloseClientAsync()
        {
            CancellationTokenSource? reconnect = Interlocked.Exchange(ref this.ReconnectCts, null);
            if (reconnect is not null)
            {
                await reconnect.CancelAsync().ConfigureAwait(false);
                reconnect.Dispose();
            }

            ObsWebSocketClient? client = this.Client;
            this.Client = null;
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }

        /// <summary>Synchronously cancels reconnect loops and releases synchronization primitives during disposal.</summary>
        public void DisposeSync()
        {
            CancellationTokenSource? reconnect = Interlocked.Exchange(ref this.ReconnectCts, null);
            if (reconnect is not null)
            {
                reconnect.Cancel();
                reconnect.Dispose();
            }

            ObsWebSocketClient? client = this.Client;
            this.Client = null;
            client?.DisposeAsync().AsTask().GetAwaiter().GetResult();

            this.Gate.Dispose();
        }
    }
}
