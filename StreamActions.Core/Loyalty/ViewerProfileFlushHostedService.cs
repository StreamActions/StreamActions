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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Hosted background service that periodically flushes dirty viewer profile identity and telemetry batches
/// and performs a final flush during graceful shutdown.
/// </summary>
public sealed partial class ViewerProfileFlushHostedService : BackgroundService
{
    /// <summary>
    /// Default interval between periodic write-behind viewer profile flushes.
    /// </summary>
    public static TimeSpan DefaultFlushInterval { get; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Viewer profile service owning the write-behind cache.
    /// </summary>
    private readonly IViewerProfileService _viewerProfileService;

    /// <summary>
    /// Time provider driving the <see cref="PeriodicTimer"/> flush loop.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured flush interval.
    /// </summary>
    private readonly TimeSpan _flushInterval;

    /// <summary>
    /// Logger used for flush diagnostics.
    /// </summary>
    private readonly ILogger<ViewerProfileFlushHostedService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerProfileFlushHostedService"/> class.
    /// </summary>
    /// <param name="viewerProfileService">The viewer profile service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="flushInterval">Optional flush interval; defaults to <see cref="DefaultFlushInterval"/>.</param>
    [ActivatorUtilitiesConstructor]
    public ViewerProfileFlushHostedService(
        IViewerProfileService viewerProfileService,
        TimeProvider? timeProvider = null,
        ILogger<ViewerProfileFlushHostedService>? logger = null,
        TimeSpan? flushInterval = null)
    {
        ArgumentNullException.ThrowIfNull(viewerProfileService);

        TimeSpan effectiveInterval = flushInterval ?? DefaultFlushInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveInterval, TimeSpan.Zero);

        this._viewerProfileService = viewerProfileService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<ViewerProfileFlushHostedService>.Instance;
        this._flushInterval = effectiveInterval;
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shutdown flush must log errors without masking graceful shutdown.")]
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _ = await this._viewerProfileService.FlushDirtyEntriesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown cancellation requested before final flush completed.
        }
        catch (Exception ex)
        {
            LogShutdownFlushFailed(this._logger, ex);
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hosted periodic flush loop must log and survive transient failures across ticks.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(this._flushInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    _ = await this._viewerProfileService.FlushDirtyEntriesAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogPeriodicFlushFailed(this._logger, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Clean shutdown.
        }
    }

    /// <summary>
    /// Logs an unexpected failure during a periodic write-behind flush tick.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error flushing dirty viewer profile entries during periodic tick.")]
    private static partial void LogPeriodicFlushFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs an unexpected failure during the final shutdown flush.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error flushing dirty viewer profile entries during shutdown.")]
    private static partial void LogShutdownFlushFailed(ILogger logger, Exception exception);
}
