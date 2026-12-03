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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Events;

/// <summary>
/// Summary of work performed during a single <see cref="StreamLifecycleCoordinatorHostedService.SweepOnceAsync"/> pass.
/// </summary>
/// <param name="FlushedGiftSubWindows">The number of gift subscription debounce windows flushed.</param>
/// <param name="ProcessedAnnouncementItems">The number of announcement queue items that expired, auto-approved, or dispatched.</param>
/// <param name="DrainedShoutouts">The number of queued native shoutouts successfully dispatched.</param>
public sealed record StreamLifecycleSweepResult(
    int FlushedGiftSubWindows,
    int ProcessedAnnouncementItems,
    int DrainedShoutouts);

/// <summary>
/// Hosted coordinator subscribing to <see cref="ChannelPointRedemptionRequestedEvent"/> on <see cref="IEventBus"/>
/// and running a <see cref="PeriodicTimer"/> sweep to flush due gift-sub debounce windows,
/// advance due announcement queue items, and drain queued native raid/manual shoutouts.
/// </summary>
public sealed partial class StreamLifecycleCoordinatorHostedService : BackgroundService
{
    /// <summary>
    /// Default interval between background lifecycle sweeps.
    /// </summary>
    public static TimeSpan DefaultSweepInterval { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Event bus providing <see cref="ChannelPointRedemptionRequestedEvent"/> notifications.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Lifecycle service processing channel point redemptions and updating platform status.
    /// </summary>
    private readonly IChannelPointRedemptionLifecycleService _redemptionLifecycleService;

    /// <summary>
    /// Gift subscription debounce aggregator flushed on each sweep.
    /// </summary>
    private readonly IGiftSubDebounceAggregator _giftSubAggregator;

    /// <summary>
    /// Announcement queue service advanced on each sweep.
    /// </summary>
    private readonly IAnnouncementQueueService _announcementQueueService;

    /// <summary>
    /// Raid and manual shoutout queue service drained on each sweep.
    /// </summary>
    private readonly IRaidShoutoutService _raidShoutoutService;

    /// <summary>
    /// Time provider driving the <see cref="PeriodicTimer"/> sweep loop.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured interval between periodic sweeps.
    /// </summary>
    private readonly TimeSpan _sweepInterval;

    /// <summary>
    /// Logger for background sweep and event handler diagnostics.
    /// </summary>
    private readonly ILogger<StreamLifecycleCoordinatorHostedService> _logger;

    /// <summary>
    /// Synchronization lock protecting the event bus subscription token.
    /// </summary>
    private readonly Lock _subscriptionLock = new();

    /// <summary>
    /// Active subscription token for <see cref="ChannelPointRedemptionRequestedEvent"/>.
    /// </summary>
    private IDisposable? _redemptionSubscription;

    /// <summary>
    /// Tracks whether this service has been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamLifecycleCoordinatorHostedService"/> class.
    /// </summary>
    /// <param name="eventBus">The in-memory event bus.</param>
    /// <param name="redemptionLifecycleService">The channel point redemption lifecycle service.</param>
    /// <param name="giftSubAggregator">The gift subscription debounce aggregator.</param>
    /// <param name="announcementQueueService">The announcement queue service.</param>
    /// <param name="raidShoutoutService">The raid shoutout service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="sweepInterval">Optional periodic sweep interval; defaults to <see cref="DefaultSweepInterval"/>.</param>
    [ActivatorUtilitiesConstructor]
    public StreamLifecycleCoordinatorHostedService(
        IEventBus eventBus,
        IChannelPointRedemptionLifecycleService redemptionLifecycleService,
        IGiftSubDebounceAggregator giftSubAggregator,
        IAnnouncementQueueService announcementQueueService,
        IRaidShoutoutService raidShoutoutService,
        TimeProvider? timeProvider = null,
        ILogger<StreamLifecycleCoordinatorHostedService>? logger = null,
        TimeSpan? sweepInterval = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(redemptionLifecycleService);
        ArgumentNullException.ThrowIfNull(giftSubAggregator);
        ArgumentNullException.ThrowIfNull(announcementQueueService);
        ArgumentNullException.ThrowIfNull(raidShoutoutService);

        TimeSpan effectiveInterval = sweepInterval ?? DefaultSweepInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveInterval, TimeSpan.Zero);

        this._eventBus = eventBus;
        this._redemptionLifecycleService = redemptionLifecycleService;
        this._giftSubAggregator = giftSubAggregator;
        this._announcementQueueService = announcementQueueService;
        this._raidShoutoutService = raidShoutoutService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<StreamLifecycleCoordinatorHostedService>.Instance;
        this._sweepInterval = effectiveInterval;
    }

    /// <inheritdoc />
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._subscriptionLock)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            this._redemptionSubscription ??= this._eventBus.Subscribe<ChannelPointRedemptionRequestedEvent>(
                    this.HandleChannelPointRedemptionAsync);
        }

        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        this.Unsubscribe();
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes a single deterministic sweep flushing due gift-sub windows, processing due announcement queue items,
    /// and draining queued native shoutouts.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="StreamLifecycleSweepResult"/> summarizing processed items.</returns>
    public async ValueTask<StreamLifecycleSweepResult> SweepOnceAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<GiftSubAnnouncementPayload> flushedGiftSubs = await this._giftSubAggregator
            .FlushDueWindowsAsync(cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        int processedAnnouncements = await this._announcementQueueService
            .ProcessDueItemsAsync(workspaceId: null, cancellationToken)
            .ConfigureAwait(false);

        int drainedShoutouts = await this._raidShoutoutService
            .ProcessQueuedShoutoutsAsync(cancellationToken)
            .ConfigureAwait(false);

        return new StreamLifecycleSweepResult(
            flushedGiftSubs.Count,
            processedAnnouncements,
            drainedShoutouts);
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        lock (this._subscriptionLock)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            this._redemptionSubscription?.Dispose();
            this._redemptionSubscription = null;
        }

        base.Dispose();
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hosted periodic sweep loop must log and continue across transient tick failures.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(this._sweepInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    _ = await this.SweepOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogSweepFailed(this._logger, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Clean shutdown.
        }
    }

    /// <summary>
    /// Handles an inbound <see cref="ChannelPointRedemptionRequestedEvent"/> by delegating to <see cref="IChannelPointRedemptionLifecycleService"/>.
    /// </summary>
    /// <param name="evt">The channel point redemption event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Event bus handlers must isolate errors without crashing the dispatcher.")]
    private async ValueTask HandleChannelPointRedemptionAsync(
        ChannelPointRedemptionRequestedEvent evt,
        CancellationToken cancellationToken)
    {
        try
        {
            _ = await this._redemptionLifecycleService
                .ProcessRedemptionAsync(evt, options: null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogRedemptionEventFailed(this._logger, evt.WorkspaceId, evt.RedemptionId, ex);
        }
    }

    /// <summary>
    /// Disposes the active event bus subscription when stopping.
    /// </summary>
    private void Unsubscribe()
    {
        lock (this._subscriptionLock)
        {
            this._redemptionSubscription?.Dispose();
            this._redemptionSubscription = null;
        }
    }

    /// <summary>
    /// Logs an unexpected failure during a periodic lifecycle sweep tick.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error during stream lifecycle coordinator periodic sweep.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs an unexpected failure handling a channel point redemption event.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to handle ChannelPointRedemptionRequestedEvent for workspace {WorkspaceId}, redemption {RedemptionId}.")]
    private static partial void LogRedemptionEventFailed(ILogger logger, Guid workspaceId, string redemptionId, Exception exception);
}
