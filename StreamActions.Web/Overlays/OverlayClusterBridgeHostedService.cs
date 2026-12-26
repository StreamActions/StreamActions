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

using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Overlays;
using StreamActions.Web.Hubs;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace StreamActions.Web.Overlays;

/// <summary>
/// Hosted service coordinating cross-node overlay alert dispatches (<see cref="ClusterOverlayAlertDispatchEvent"/>)
/// to local <see cref="OverlayHub"/> clients and announcement queue drain checks (<see cref="ClusterAnnouncementQueueChangedEvent"/>)
/// on owning processing sink nodes.
/// </summary>
public sealed partial class OverlayClusterBridgeHostedService : IHostedService, IDisposable
{
    /// <summary>
    /// Bounded capacity for the decoupled remote announcement queue change notifications.
    /// </summary>
    private const int _announcementQueueCapacity = 1024;

    /// <summary>
    /// Event bus delivering cluster overlay and announcement queue events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Hub context targeting locally connected <see cref="OverlayHub"/> browser-source renderers.
    /// </summary>
    private readonly IHubContext<OverlayHub, IOverlayClient> _overlayHubContext;

    /// <summary>
    /// Active node topology used to filter self-origin events and gate sink queue drain triggers.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Optional announcement queue service drained when remote mutations occur.
    /// </summary>
    private readonly IAnnouncementQueueService? _announcementQueueService;

    /// <summary>
    /// Optional shard router ensuring only the owning sink shard triggers announcement queue drains.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// CSS sanitizer validating any inline CSS carried on remote alert dispatches.
    /// </summary>
    private readonly OverlayCssSanitizer _cssSanitizer;

    /// <summary>
    /// Logger for cluster overlay bridge diagnostics.
    /// </summary>
    private readonly ILogger<OverlayClusterBridgeHostedService> _logger;

    /// <summary>
    /// Subscription token for <see cref="ClusterOverlayAlertDispatchEvent"/>.
    /// </summary>
    private IDisposable? _alertDispatchSubscription;

    /// <summary>
    /// Subscription token for <see cref="ClusterAnnouncementQueueChangedEvent"/>.
    /// </summary>
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed atomically via Interlocked.Exchange in StopAsync and Dispose.")]
    private IDisposable? _queueChangedSubscription;

    /// <summary>
    /// Bounded channel decoupling <see cref="IEventBus"/> delivery from announcement queue drain checks.
    /// </summary>
    private Channel<ClusterAnnouncementQueueChangedEvent>? _queueChangedChannel;

    /// <summary>
    /// Cancellation source governing the background announcement queue drain worker loop.
    /// </summary>
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed atomically via Interlocked.Exchange in StopAsync and Dispose.")]
    private CancellationTokenSource? _queueWorkerCts;

    /// <summary>
    /// Running background task draining <see cref="_queueChangedChannel"/> via <see cref="IAnnouncementQueueService"/>.
    /// </summary>
    private Task? _queueWorkerTask;

    /// <summary>
    /// Disposal state flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayClusterBridgeHostedService"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus delivering cluster events.</param>
    /// <param name="overlayHubContext">The SignalR hub context for <see cref="OverlayHub"/>.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="announcementQueueService">Optional announcement queue service.</param>
    /// <param name="shardRouter">Optional workspace shard router.</param>
    /// <param name="cssSanitizer">Optional CSS sanitizer.</param>
    /// <param name="logger">Optional logger instance.</param>
    public OverlayClusterBridgeHostedService(
        IEventBus eventBus,
        IHubContext<OverlayHub, IOverlayClient> overlayHubContext,
        INodeTopology nodeTopology,
        IAnnouncementQueueService? announcementQueueService = null,
        IWorkspaceShardRouter? shardRouter = null,
        OverlayCssSanitizer? cssSanitizer = null,
        ILogger<OverlayClusterBridgeHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(overlayHubContext);
        ArgumentNullException.ThrowIfNull(nodeTopology);

        this._eventBus = eventBus;
        this._overlayHubContext = overlayHubContext;
        this._nodeTopology = nodeTopology;
        this._announcementQueueService = announcementQueueService;
        this._shardRouter = shardRouter;
        this._cssSanitizer = cssSanitizer ?? new OverlayCssSanitizer();
        this._logger = logger ?? NullLogger<OverlayClusterBridgeHostedService>.Instance;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        this._alertDispatchSubscription ??= this._eventBus.Subscribe<ClusterOverlayAlertDispatchEvent>(
            this.OnRemoteAlertDispatchAsync);

        if (this._announcementQueueService is not null
            && this._nodeTopology.RunsProcessingSinks
            && this._queueChangedSubscription is null)
        {
            Channel<ClusterAnnouncementQueueChangedEvent> channel = Channel.CreateBounded<ClusterAnnouncementQueueChangedEvent>(
                new BoundedChannelOptions(_announcementQueueCapacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                });
            CancellationTokenSource workerCts = new();

            this._queueChangedChannel = channel;
            this._queueWorkerCts = workerCts;
            this._queueWorkerTask = Task.Run(
                () => this.ProcessAnnouncementQueueChangesAsync(channel.Reader, workerCts.Token),
                CancellationToken.None);
            this._queueChangedSubscription = this._eventBus.Subscribe<ClusterAnnouncementQueueChangedEvent>(
                this.OnRemoteAnnouncementQueueChangedAsync);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        this.UnsubscribeAll();
        _ = Interlocked.Exchange(ref this._queueChangedChannel, null)?.Writer.TryComplete();

        CancellationTokenSource? workerCts = Interlocked.Exchange(ref this._queueWorkerCts, null);
        Task? workerTask = Interlocked.Exchange(ref this._queueWorkerTask, null);

        if (workerCts is not null)
        {
            try
            {
                await workerCts.CancelAsync().ConfigureAwait(false);
                if (workerTask is not null)
                {
                    try
                    {
                        await workerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during graceful host shutdown.
                    }
                }
            }
            finally
            {
                workerCts.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.UnsubscribeAll();
        _ = Interlocked.Exchange(ref this._queueChangedChannel, null)?.Writer.TryComplete();
        _ = Interlocked.Exchange(ref this._queueWorkerTask, null);

        CancellationTokenSource? cts = Interlocked.Exchange(ref this._queueWorkerCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already stopped and disposed by StopAsync.
            }
            finally
            {
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// Unsubscribes all active cluster event handlers.
    /// </summary>
    private void UnsubscribeAll()
    {
        Interlocked.Exchange(ref this._alertDispatchSubscription, null)?.Dispose();
        Interlocked.Exchange(ref this._queueChangedSubscription, null)?.Dispose();
    }

    /// <summary>
    /// Delivers remote <see cref="ClusterOverlayAlertDispatchEvent"/> payloads to local <see cref="OverlayHub"/> clients,
    /// ignoring self-originated dispatches to prevent duplicate delivery.
    /// </summary>
    /// <param name="evt">The remote overlay alert dispatch event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous SignalR delivery.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remote overlay delivery failures are isolated and logged so they do not interrupt the event bus loop.")]
    private async ValueTask OnRemoteAlertDispatchAsync(
        ClusterOverlayAlertDispatchEvent evt,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || evt is null
            || evt.WorkspaceId == Guid.Empty
            || string.Equals(evt.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            string groupName = OverlayHub.WorkspaceGroupName(evt.WorkspaceId);
            string? sanitizedCss = string.IsNullOrWhiteSpace(evt.Css)
                ? null
                : this._cssSanitizer.SanitizeCanvasCss(evt.Css, allowExternalFonts: false).SanitizedCss;
            sanitizedCss = string.IsNullOrWhiteSpace(sanitizedCss) ? null : sanitizedCss;

            if (string.Equals(evt.Kind, "alert", StringComparison.OrdinalIgnoreCase))
            {
                OverlayAlertDispatchDto payload = new(
                    AlertId: Guid.CreateVersion7(),
                    WorkspaceId: evt.WorkspaceId,
                    File: evt.File,
                    DurationSeconds: Math.Max(0.1d, evt.DurationSeconds),
                    Volume: Math.Clamp(evt.Volume, 0d, 1d),
                    Css: sanitizedCss,
                    Message: evt.Message,
                    IsTest: false);

                await this._overlayHubContext.Clients
                    .Group(groupName)
                    .OnOverlayAlertAsync(payload)
                    .ConfigureAwait(false);
            }
            else if (string.Equals(evt.Kind, "alert_text", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(evt.Message))
            {
                OverlayAlertTextDispatchDto payload = new(
                    AlertId: Guid.CreateVersion7(),
                    WorkspaceId: evt.WorkspaceId,
                    Message: evt.Message,
                    DurationSeconds: Math.Max(0.1d, evt.DurationSeconds),
                    Css: sanitizedCss,
                    IsTest: false);

                await this._overlayHubContext.Clients
                    .Group(groupName)
                    .OnOverlayAlertTextAsync(payload)
                    .ConfigureAwait(false);
            }
            else if (string.Equals(evt.Kind, "sound", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(evt.Hook))
            {
                OverlaySoundDispatchDto payload = new(
                    SoundId: Guid.CreateVersion7(),
                    WorkspaceId: evt.WorkspaceId,
                    Hook: evt.Hook,
                    Volume: Math.Clamp(evt.Volume, 0d, 1d),
                    IsTest: false);

                await this._overlayHubContext.Clients
                    .Group(groupName)
                    .OnOverlaySoundAsync(payload)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogRemoteAlertDispatchFailed(this._logger, evt.WorkspaceId, evt.OriginInstanceId, ex);
        }
    }

    /// <summary>
    /// Validates shard ownership and enqueues remote <see cref="ClusterAnnouncementQueueChangedEvent"/>
    /// notifications onto the background drain queue without blocking the <see cref="IEventBus"/> dispatch loop.
    /// </summary>
    /// <param name="evt">The remote announcement queue change event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> completing once the event is queued.</returns>
    private ValueTask OnRemoteAnnouncementQueueChangedAsync(
        ClusterAnnouncementQueueChangedEvent evt,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || evt is null
            || evt.WorkspaceId == Guid.Empty
            || string.Equals(evt.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal))
        {
            return ValueTask.CompletedTask;
        }

        if (this._announcementQueueService is null
            || !this._nodeTopology.RunsProcessingSinks
            || (this._shardRouter is not null && !this._shardRouter.IsWorkspaceOwnedByCurrentNode(evt.WorkspaceId)))
        {
            return ValueTask.CompletedTask;
        }

        Channel<ClusterAnnouncementQueueChangedEvent>? channel = Volatile.Read(ref this._queueChangedChannel);
        return channel is null || channel.Writer.TryWrite(evt)
            ? ValueTask.CompletedTask
            : WriteQueuedAnnouncementChangeAsync(channel.Writer, evt, cancellationToken);
    }

    /// <summary>
    /// Writes <paramref name="evt"/> to <paramref name="writer"/> asynchronously when the bounded queue is full,
    /// ignoring <see cref="ChannelClosedException"/> during host shutdown.
    /// </summary>
    /// <param name="writer">The target channel writer.</param>
    /// <param name="evt">The event to enqueue.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write.</returns>
    private static async ValueTask WriteQueuedAnnouncementChangeAsync(
        ChannelWriter<ClusterAnnouncementQueueChangedEvent> writer,
        ClusterAnnouncementQueueChangedEvent evt,
        CancellationToken cancellationToken)
    {
        try
        {
            await writer.WriteAsync(evt, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            // Normal shutdown while draining.
        }
    }

    /// <summary>
    /// Continuously reads queued <see cref="ClusterAnnouncementQueueChangedEvent"/> notifications and triggers
    /// due-item drain checks via <see cref="IAnnouncementQueueService.ProcessDueItemsAsync"/> on owning sink nodes.
    /// </summary>
    /// <param name="reader">The queued announcement change reader.</param>
    /// <param name="stoppingToken">A token canceled when the hosted service stops.</param>
    /// <returns>A <see cref="Task"/> representing the background processing loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remote queue drain check failures are isolated and logged without terminating the background worker loop.")]
    private async Task ProcessAnnouncementQueueChangesAsync(
        ChannelReader<ClusterAnnouncementQueueChangedEvent> reader,
        CancellationToken stoppingToken)
    {
        if (this._announcementQueueService is null)
        {
            return;
        }

        try
        {
            await foreach (ClusterAnnouncementQueueChangedEvent evt in reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                if (Volatile.Read(ref this._disposed) != 0)
                {
                    break;
                }

                try
                {
                    _ = await this._announcementQueueService
                        .ProcessDueItemsAsync(evt.WorkspaceId, stoppingToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogRemoteQueueDrainFailed(this._logger, evt.WorkspaceId, evt.OriginInstanceId, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful host shutdown.
        }
    }

    /// <summary>
    /// Logs a failure delivering a remote overlay alert dispatch to local <see cref="OverlayHub"/> clients.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="originInstanceId">The originating peer node instance identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to deliver remote overlay alert for workspace {WorkspaceId} from {OriginInstanceId}.")]
    private static partial void LogRemoteAlertDispatchFailed(ILogger logger, Guid workspaceId, string originInstanceId, Exception exception);

    /// <summary>
    /// Logs a failure running an announcement queue drain check after a remote queue change notification.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="originInstanceId">The originating peer node instance identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to process due announcement queue items for workspace {WorkspaceId} after change from {OriginInstanceId}.")]
    private static partial void LogRemoteQueueDrainFailed(ILogger logger, Guid workspaceId, string originInstanceId, Exception exception);
}
