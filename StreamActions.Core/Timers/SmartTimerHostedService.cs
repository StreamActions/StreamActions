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

namespace StreamActions.Core.Timers;

/// <summary>
/// Background hosted service periodically evaluating smart scheduled chat timer pools via <see cref="PeriodicTimer"/>.
/// </summary>
public sealed partial class SmartTimerHostedService : BackgroundService
{
    /// <summary>
    /// Default polling interval between smart timer evaluations.
    /// </summary>
    public static TimeSpan DefaultPollInterval { get; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Smart timer service evaluated on each timer tick.
    /// </summary>
    private readonly ISmartTimerService _smartTimerService;

    /// <summary>
    /// Time provider used to construct the <see cref="PeriodicTimer"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured polling interval.
    /// </summary>
    private readonly TimeSpan _pollInterval;

    /// <summary>
    /// Logger used for background loop error diagnostics.
    /// </summary>
    private readonly ILogger<SmartTimerHostedService> _logger;

    /// <summary>
    /// Optional node topology used to skip timer execution when this node does not run processing sinks.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Initializes a new instance of the <see cref="SmartTimerHostedService"/> class.
    /// </summary>
    /// <param name="smartTimerService">The smart timer service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="pollInterval">Optional polling interval; defaults to <see cref="DefaultPollInterval"/>.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    [ActivatorUtilitiesConstructor]
    public SmartTimerHostedService(
        ISmartTimerService smartTimerService,
        TimeProvider? timeProvider = null,
        ILogger<SmartTimerHostedService>? logger = null,
        TimeSpan? pollInterval = null,
        INodeTopology? nodeTopology = null)
    {
        ArgumentNullException.ThrowIfNull(smartTimerService);

        TimeSpan effectiveInterval = pollInterval ?? DefaultPollInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveInterval, TimeSpan.Zero);

        this._smartTimerService = smartTimerService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<SmartTimerHostedService>.Instance;
        this._pollInterval = effectiveInterval;
        this._nodeTopology = nodeTopology;
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hosted timer loop must log and survive transient failures across ticks.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (this._nodeTopology is { RunsProcessingSinks: false })
        {
            return;
        }

        using PeriodicTimer timer = new(this._pollInterval, this._timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                _ = await this._smartTimerService.EvaluateDueTimersAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogTimerTickFailed(this._logger, ex);
            }
        }
    }

    /// <summary>
    /// Logs an unexpected failure during a scheduled timer evaluation tick.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error evaluating smart scheduled chat timers.")]
    private static partial void LogTimerTickFailed(ILogger logger, Exception exception);
}
