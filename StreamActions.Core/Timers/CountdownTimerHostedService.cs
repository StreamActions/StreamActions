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
/// Background hosted service periodically evaluating due countdown timer zero-crossings and smart session window transitions
/// via a <see cref="PeriodicTimer"/> powered by <see cref="TimeProvider"/>.
/// </summary>
public sealed partial class CountdownTimerHostedService : BackgroundService
{
    /// <summary>
    /// Default polling interval between due countdown timer transition checks.
    /// </summary>
    public static TimeSpan DefaultPollInterval { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Countdown timer service evaluated on each tick.
    /// </summary>
    private readonly ICountdownTimerService _countdownTimerService;

    /// <summary>
    /// Time provider driving the <see cref="PeriodicTimer"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured polling interval.
    /// </summary>
    private readonly TimeSpan _pollInterval;

    /// <summary>
    /// Logger for background tick diagnostics.
    /// </summary>
    private readonly ILogger<CountdownTimerHostedService> _logger;

    /// <summary>
    /// Optional node topology used to skip timer execution when this node does not run processing sinks.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Initializes a new instance of the <see cref="CountdownTimerHostedService"/> class.
    /// </summary>
    /// <param name="countdownTimerService">The countdown timer service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="pollInterval">Optional polling interval; defaults to <see cref="DefaultPollInterval"/>.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    [ActivatorUtilitiesConstructor]
    public CountdownTimerHostedService(
        ICountdownTimerService countdownTimerService,
        TimeProvider? timeProvider = null,
        ILogger<CountdownTimerHostedService>? logger = null,
        TimeSpan? pollInterval = null,
        INodeTopology? nodeTopology = null)
    {
        ArgumentNullException.ThrowIfNull(countdownTimerService);

        TimeSpan effectiveInterval = pollInterval ?? DefaultPollInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveInterval, TimeSpan.Zero);

        this._countdownTimerService = countdownTimerService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<CountdownTimerHostedService>.Instance;
        this._pollInterval = effectiveInterval;
        this._nodeTopology = nodeTopology;
    }

    /// <inheritdoc />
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
                _ = await this._countdownTimerService.ProcessDueTransitionsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogTickFailed(this._logger, ex);
            }
        }
    }

    /// <summary>
    /// Logs an unexpected failure during a countdown timer transition tick.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Error processing due countdown timer transitions.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);
}
